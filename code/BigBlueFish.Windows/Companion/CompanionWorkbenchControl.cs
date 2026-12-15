using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private CodexControlStore? controlStore;
    private CompanionCodexConnector? codexControl;
    private CodexControlRecord? controlRecord;
    private string? controlTurnId;
    private bool controlTurnActive;
    private readonly Dictionary<string, StringBuilder> controlDeltas = new();
    private readonly List<CodexServerAsk> controlAsks = new();
    private Action? refreshControlUi;

    private CodexControlStore Controls()
    {
        if (controlStore != null) return controlStore;
        var notices = OpenTaskNoticeStore();
        controlStore = new CodexControlStore(Path.Combine(notices.DirectoryPath, "agent-control.json"));
        return controlStore;
    }

    private static string ControlLabel(string status) => status switch
    {
        "running" => "运行中",
        "waiting_user" => "等待确认",
        "completed" => "已完成",
        "failed" => "未能完成",
        "cancelled" => "已取消",
        "interrupted" => "被停下了",
        _ => "状态未知"
    };

    private void SaveControl()
    {
        if (controlRecord == null) return;
        controlRecord.Updated = DateTimeOffset.UtcNow;
        try { Controls().Upsert(controlRecord); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppendControl("保存控制任务失败：" + error.Message); }
        refreshControlUi?.Invoke();
    }

    private void AppendControl(string text)
    {
        if (controlRecord == null || string.IsNullOrWhiteSpace(text)) return;
        if (controlRecord.Transcript.Length > 0 && !controlRecord.Transcript.EndsWith("\n")) controlRecord.Transcript += "\n";
        controlRecord.Transcript += text.TrimEnd() + "\n";
        if (controlRecord.Transcript.Length > 60000) controlRecord.Transcript = controlRecord.Transcript[^50000..];
    }

    private void SetControlStatus(string status, string? note = null)
    {
        if (controlRecord == null) return;
        controlRecord.Status = status;
        if (note != null) AppendControl(note);
        SaveControl();
    }

    private async Task EnsureCodexControl()
    {
        if (codexControl != null) return;
        var executable = CompanionCodexQuota.FindExecutable();
        if (executable == null) throw new IOException("未找到本机 Codex。请先安装并登录 Codex。");
        var connector = new CompanionCodexConnector(executable);
        connector.Notification += (method, parameters) => Dispatcher.BeginInvoke(() => OnCodexNotification(method, parameters));
        connector.ServerRequest += ask => Dispatcher.BeginInvoke(() => OnCodexServerRequest(ask));
        connector.Disconnected += reason => Dispatcher.BeginInvoke(() =>
        {
            if (controlRecord != null && controlRecord.Status is "running" or "waiting_user")
                SetControlStatus("unknown", reason + "。这次控制任务的状态未知，不会假装还在运行。");
            codexControl = null;
        });
        await connector.Initialize();
        codexControl = connector;
    }

    private async Task StartCodexControl(string directory, string task)
    {
        controlRecord = new CodexControlRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Directory = directory,
            Task = task,
            Status = "running",
            Transcript = "任务原文：\n" + task + "\n",
            Updated = DateTimeOffset.UtcNow
        };
        controlTurnId = null;
        controlTurnActive = false;
        controlDeltas.Clear();
        controlAsks.Clear();
        SaveControl();
        try
        {
            await EnsureCodexControl();
            var started = await codexControl!.Request("thread/start", new
            {
                cwd = directory,
                approvalPolicy = "on-request",
                sandbox = "read-only",
                ephemeral = false
            });
            var threadId = started.GetProperty("thread").GetProperty("id").GetString();
            if (string.IsNullOrWhiteSpace(threadId)) throw new IOException("Codex 没有返回 thread ID");
            controlRecord.ThreadId = threadId;
            SaveControl();
            var turn = await codexControl.Request("turn/start", new
            {
                threadId,
                cwd = directory,
                approvalPolicy = "on-request",
                sandboxPolicy = new { type = "readOnly", networkAccess = false },
                input = new[] { new { type = "text", text = task, text_elements = Array.Empty<object>() } }
            });
            RememberTurn(turn);
            if (controlRecord.Status == "running") SetControlStatus("running", "已发送任务原文，沙箱只读。");
        }
        catch (Exception error)
        {
            SetControlStatus("failed", "未能启动：" + error.Message);
        }
    }

    private void RememberTurn(JsonElement result)
    {
        if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("turn", out var turn) && turn.TryGetProperty("id", out var id))
        {
            controlTurnId = id.GetString();
            var status = turn.TryGetProperty("status", out var s) ? s.GetString() : "inProgress";
            controlTurnActive = status is null or "inProgress";
        }
    }

    private async Task AppendCodexControl(string text)
    {
        if (controlRecord == null) return;
        if (controlRecord.ThreadId == null || codexControl == null || controlRecord.Status == "unknown")
        {
            AppendControl("这一轮已经断开或在重启后变成状态未知，不会用 thread ID 恢复，也不能继续追加。可以新建任务。");
            SaveControl();
            return;
        }
        if (controlRecord.Status is not ("running" or "waiting_user" or "completed" or "interrupted" or "failed")) return;
        AppendControl("追加说明：\n" + text);
        try
        {
            if (controlTurnActive && controlTurnId != null)
            {
                await codexControl.Request("turn/steer", new
                {
                    threadId = controlRecord.ThreadId,
                    expectedTurnId = controlTurnId,
                    input = new[] { new { type = "text", text, text_elements = Array.Empty<object>() } }
                });
            }
            else
            {
                var turn = await codexControl.Request("turn/start", new
                {
                    threadId = controlRecord.ThreadId,
                    cwd = controlRecord.Directory,
                    approvalPolicy = "on-request",
                    sandboxPolicy = new { type = "readOnly", networkAccess = false },
                    input = new[] { new { type = "text", text, text_elements = Array.Empty<object>() } }
                });
                RememberTurn(turn);
            }
            SetControlStatus("running");
        }
        catch (Exception error)
        {
            AppendControl("追加说明没有送出：" + error.Message);
            SaveControl();
        }
    }

    private async Task StopCodexControl()
    {
        if (controlRecord == null) return;
        if (controlRecord.Status is not ("running" or "waiting_user")) return;
        try
        {
            if (codexControl != null && controlRecord.ThreadId != null && controlTurnId != null && controlTurnActive)
                await codexControl.Request("turn/interrupt", new { threadId = controlRecord.ThreadId, turnId = controlTurnId });
            controlTurnActive = false;
            await DeclinePendingAsks();
            SetControlStatus("interrupted", "已停止这一轮。");
        }
        catch (Exception error)
        {
            SetControlStatus("unknown", "停止请求没有完成：" + error.Message);
        }
    }

    private async Task DeclinePendingAsks()
    {
        var asks = controlAsks.ToArray();
        controlAsks.Clear();
        foreach (var ask in asks) await ReplyAsk(ask, allow: false, answer: null);
    }

    private void OnCodexNotification(string method, JsonElement parameters)
    {
        if (controlRecord == null) return;
        if (parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("threadId", out var thread) &&
            controlRecord.ThreadId != null && thread.GetString() != controlRecord.ThreadId) return;

        if (method == "turn/started" && parameters.TryGetProperty("turn", out var started))
        {
            if (started.TryGetProperty("id", out var id)) controlTurnId = id.GetString();
            controlTurnActive = true;
            if (controlRecord.Status != "waiting_user") SetControlStatus("running");
            return;
        }
        if (method == "item/agentMessage/delta" && parameters.TryGetProperty("delta", out var delta))
        {
            var item = parameters.TryGetProperty("itemId", out var itemId) ? itemId.GetString() ?? "" : "";
            if (!controlDeltas.TryGetValue(item, out var builder)) controlDeltas[item] = builder = new StringBuilder();
            builder.Append(delta.GetString());
            refreshControlUi?.Invoke();
            return;
        }
        if (method == "item/completed" && parameters.TryGetProperty("item", out var itemNode))
        {
            var type = itemNode.TryGetProperty("type", out var kind) ? kind.GetString() : "";
            if (type is "agentMessage" or "plan")
            {
                var text = itemNode.TryGetProperty("text", out var body) ? body.GetString() : "";
                var item = itemNode.TryGetProperty("id", out var itemId) ? itemId.GetString() ?? "" : "";
                controlDeltas.Remove(item);
                if (!string.IsNullOrWhiteSpace(text)) AppendControl((type == "plan" ? "计划：\n" : "") + text);
                SaveControl();
            }
            return;
        }
        if (method == "turn/completed" && parameters.TryGetProperty("turn", out var turn))
        {
            controlTurnActive = false;
            if (turn.TryGetProperty("id", out var id)) controlTurnId = id.GetString();
            FlushDeltas();
            var status = turn.TryGetProperty("status", out var s) ? s.GetString() : "";
            if (controlRecord.Status == "interrupted") { SaveControl(); return; }
            if (status == "completed") SetControlStatus("completed");
            else if (status == "interrupted") SetControlStatus("interrupted");
            else if (status == "failed")
            {
                var message = turn.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m)
                    ? m.GetString() : "这一轮未能完成。";
                SetControlStatus("failed", message);
            }
            else SetControlStatus("unknown");
            return;
        }
        if (method == "error" && parameters.TryGetProperty("error", out var turnError))
        {
            var message = turnError.ValueKind == JsonValueKind.Object && turnError.TryGetProperty("message", out var m) ? m.GetString() : "Codex 报告了错误。";
            bool retry = parameters.TryGetProperty("willRetry", out var will) && will.ValueKind == JsonValueKind.True;
            AppendControl((retry ? "Codex 出错，仍在重试：" : "Codex 出错：") + message);
            if (!retry) SetControlStatus("failed");
            else SaveControl();
        }
    }

    private void FlushDeltas()
    {
        foreach (var builder in controlDeltas.Values)
            if (builder.Length > 0) AppendControl(builder.ToString());
        controlDeltas.Clear();
    }

    private string LiveControlText()
    {
        var text = controlRecord?.Transcript ?? "";
        foreach (var builder in controlDeltas.Values)
            if (builder.Length > 0) text += (text.EndsWith("\n") || text.Length == 0 ? "" : "\n") + builder;
        return text;
    }

    private void OnCodexServerRequest(CodexServerAsk ask)
    {
        if (ask.Method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval" or "item/permissions/requestApproval"
            or "applyPatchApproval" or "execCommandApproval" or "item/tool/requestUserInput")
        {
            controlAsks.Add(ask);
            SetControlStatus("waiting_user", DescribeAsk(ask));
            return;
        }
        _ = codexControl?.ReplyError(ask.Id, "工作台不处理这类请求");
    }

    private static string DescribeAsk(CodexServerAsk ask)
    {
        var p = ask.Params;
        string? Get(string name) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (ask.Method == "item/tool/requestUserInput")
        {
            var lines = new List<string> { "Codex 在等你回答：" };
            if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("questions", out var questions) && questions.ValueKind == JsonValueKind.Array)
                foreach (var q in questions.EnumerateArray())
                    lines.Add((q.TryGetProperty("question", out var text) ? text.GetString() : "") ?? "");
            return string.Join("\n", lines);
        }
        var detail = Get("command") ?? Get("reason") ?? Get("grantRoot") ?? "";
        if (ask.Method is "execCommandApproval" && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.Array)
            detail = string.Join(" ", command.EnumerateArray().Select(x => x.GetString()));
        return "Codex 请求批准改文件或执行操作。1.4 默认不放行写入。\n" + detail;
    }

    private async Task ReplyAsk(CodexServerAsk ask, bool allow, string? answer)
    {
        if (codexControl == null) return;
        try
        {
            if (ask.Method == "item/tool/requestUserInput")
            {
                var answers = new Dictionary<string, object>();
                if (ask.Params.ValueKind == JsonValueKind.Object && ask.Params.TryGetProperty("questions", out var questions) && questions.ValueKind == JsonValueKind.Array)
                    foreach (var q in questions.EnumerateArray())
                    {
                        var id = q.TryGetProperty("id", out var qid) ? qid.GetString() : null;
                        if (id != null) answers[id] = new { answers = new[] { answer ?? "" } };
                    }
                await codexControl.Reply(ask.Id, new { answers });
                return;
            }
            if (ask.Method is "applyPatchApproval" or "execCommandApproval")
            {
                object decision = allow ? "approved" : new { denied = new { rejection = "1.4 只读，未放行" } };
                await codexControl.Reply(ask.Id, new { decision });
                return;
            }
            if (ask.Method == "item/permissions/requestApproval")
            {
                await codexControl.Reply(ask.Id, new { permissions = new { }, scope = "turn" });
                return;
            }
            await codexControl.Reply(ask.Id, new { decision = allow ? "accept" : "decline" });
        }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        {
            AppendControl("审批回复没有送出：" + error.Message);
            SaveControl();
        }
    }

    private async Task ResolveAsk(bool allow, string? answer)
    {
        if (controlAsks.Count == 0) return;
        var ask = controlAsks[0];
        controlAsks.RemoveAt(0);
        await ReplyAsk(ask, allow, answer);
        if (controlAsks.Count == 0 && controlRecord?.Status == "waiting_user")
            SetControlStatus(controlTurnActive ? "running" : controlRecord.Status, allow ? "已按你的选择回复。" : "已拒绝这次请求，没有放行写入。");
        else refreshControlUi?.Invoke();
    }
}