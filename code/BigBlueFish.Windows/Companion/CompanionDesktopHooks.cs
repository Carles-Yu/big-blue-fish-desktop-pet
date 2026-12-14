using BigBlueFish.DesktopHooks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private DesktopHookServer? desktopHookServer;
    private string? desktopHookEndpointPath;
    private string desktopHookStatus = "未启动";
    private readonly Dictionary<string, string> desktopHookConfigs = new();
    private readonly TaskNoticeQueue taskNoticeQueue = new();
    private TaskNoticeStore? taskNoticeStore;
    private CompanionTaskNoticeOverlay? taskNoticeOverlay;
    private string taskNoticeError = "";
    private event Action? TaskNoticesChanged;

    private void StartDesktopHookListener()
    {
        if (!OperatingSystem.IsWindows() || desktopHookServer != null || companionClosed)
            return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BigBlueFish", "desktop-hooks");
            Directory.CreateDirectory(dir);
            RestrictToCurrentUser(dir, true);

            var scriptSource = DesktopHookScriptSources().FirstOrDefault(File.Exists);
            var scriptDest = Path.Combine(dir, DesktopHookConfigInstaller.ScriptFileName);
            if (scriptSource != null)
            {
                File.Copy(scriptSource, scriptDest, true);
                RestrictToCurrentUser(scriptDest, false);
            }

            var server = DesktopHookServer.Start(reminder =>
            {
                try
                {
                    Dispatcher.BeginInvoke(() => ShowDesktopHookReminder(reminder));
                }
                catch
                {
                }
            });
            desktopHookServer = server;
            desktopHookEndpointPath = Path.Combine(dir, "endpoint.json");
            WriteRestrictedText(desktopHookEndpointPath, JsonSerializer.Serialize(new
            {
                url = server.Url,
                token = server.Token,
                pid = Environment.ProcessId
            }));

            desktopHookStatus = $"已在 127.0.0.1:{server.Port} 监听";
            InstallDesktopHookConfigs(scriptSource != null ? scriptDest : null);
        }
        catch
        {
            StopDesktopHookListener();
            desktopHookStatus = "接收口未能启动";
            UpdateTaskNoticeStore(_ => true);
        }
    }

    private void StopDesktopHookListener()
    {
        try { desktopHookServer?.Dispose(); } catch { }
        desktopHookServer = null;
        if (!string.IsNullOrEmpty(desktopHookEndpointPath))
        {
            try { File.Delete(desktopHookEndpointPath); } catch { }
            desktopHookEndpointPath = null;
        }
        if (desktopHookStatus != "接收口未能启动")
            desktopHookStatus = "已停止";
    }

    private void StartTaskNoticeOverlay()
    {
        if (taskNoticeOverlay != null || companionClosed)
            return;
        taskNoticeOverlay = new CompanionTaskNoticeOverlay(taskNoticeQueue, () => preferences.ShowTaskCardsOnFullscreen,
            DismissTaskNotice, OpenTaskNoticeInbox);
        RefreshTaskNotices();
    }

    private void StopTaskNoticeOverlay()
    {
        workbench?.Close();
        taskNoticeInbox?.Close();
        try { taskNoticeOverlay?.CloseOverlay(); } catch { }
        taskNoticeOverlay = null;
    }

    private void SyncTaskNoticeOverlay() => taskNoticeOverlay?.Sync();

    private TaskNoticeStore OpenTaskNoticeStore() => taskNoticeStore ??= new TaskNoticeStore(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BigBlueFish", "task-notices", "notices.json"));

    private bool UpdateTaskNoticeStore(Func<TaskNoticeStore, bool> change)
    {
        bool changed;
        try
        {
            changed = change(OpenTaskNoticeStore());
            taskNoticeError = "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            taskNoticeError = "无法读写任务通知历史，请检查本机目录权限。";
            changed = false;
        }
        RefreshTaskNotices();
        return changed;
    }

    private void RefreshTaskNotices()
    {
        if (agents != null)
            foreach (var key in liveMessages.Keys.Where(k => !agents.Active.Any(t =>
                t.Id == k.Item2 && string.Equals(t.Source,k.Item1,StringComparison.OrdinalIgnoreCase))).ToArray())
                liveMessages.Remove(key);
        taskNoticeQueue.Project(taskNoticeStore?.Items ?? [], preferences.TaskNoticeEnabled, TaskNoticesMuted);
        SyncTaskNoticeOverlay();
        TaskNoticesChanged?.Invoke();
    }

    private bool TaskNoticesMuted => preferences.TaskNoticesMuted(DateTimeOffset.UtcNow);

    private string TaskNoticeMuteLabel => TaskNoticesMuted
        ? $"恢复任务提醒（静音至 {preferences.TaskNoticeMuteUntilUtc!.Value.ToLocalTime():HH:mm}）"
        : "暂时静音任务提醒";

    private void ToggleTaskNoticeMute()
    {
        preferences.TaskNoticeMuteUntilUtc = TaskNoticesMuted ? null : DateTimeOffset.UtcNow.AddHours(1);
        SaveCompanion();
        RefreshTaskNotices();
    }

    private void ExpireTaskNoticeMute()
    {
        if (preferences.TaskNoticeMuteUntilUtc == null || TaskNoticesMuted)
            return;
        preferences.TaskNoticeMuteUntilUtc = null;
        SaveCompanion();
        RefreshTaskNotices();
    }

    private void DismissTaskNotice(string id) => ReadTaskNotice(id, dismiss: true);

    private void ReadTaskNotice(string id, bool dismiss) => UpdateTaskNoticeStore(store =>
    {
        store.MarkRead(id, dismiss);
        return true;
    });

    private void MarkAllTaskNoticesRead() => UpdateTaskNoticeStore(store =>
    {
        store.MarkAllRead(taskNoticeOverlay?.IsVisible == true ? taskNoticeQueue.Visible.Select(item => item.Id) : []);
        return true;
    });

    private bool EnqueueTaskNotice(string tool, string? projectName, string status, TaskNoticeSourceKind source,
        TaskNoticeSessionKey? sessionKey = null, string? origin = null, string? taskId = null,
        string? summary = null, string? title = null)
    {
        if (companionClosed || exitAnimation || !preferences.TaskNoticeEnabled(tool))
            return false;
        return UpdateTaskNoticeStore(store => store.Enqueue(tool, projectName, status, source, sessionKey, origin, taskId, preferences.SaveTaskSummaries ? summary : null, title));
    }

    private void ShowDesktopHookReminder(DesktopHookReminder reminder)
    {
        var source = DesktopHookParser.AppName(reminder.Source);
        if (companionClosed || exitAnimation || !preferences.TaskNoticeEnabled(source)) return;
        if (!UpdateTaskNoticeStore(store => Agents(store).FinishHook(source, reminder.ProjectName,
            DesktopHookParser.ResultPhrase(reminder.Outcome), reminder.SessionKey,
            preferences.SaveTaskSummaries ? reminder.Message : null)) || TaskNoticesMuted) return;
        notifyIcon?.ShowBalloonTip(
            10000,
            reminder.Title.Length > 63 ? reminder.Title[..63] : reminder.Title,
            reminder.Message.Length > 240 ? reminder.Message[..240] + "…" : reminder.Message,
            reminder.Outcome == DesktopHookOutcome.Failed ? System.Windows.Forms.ToolTipIcon.Warning : System.Windows.Forms.ToolTipIcon.Info);
        QueueAgentMotion(AgentTaskStore.Code(DesktopHookParser.ResultPhrase(reminder.Outcome)));
    }

    private void InstallDesktopHookConfigs(string? scriptPath)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        desktopHookConfigs["Cursor"] = MergeDesktopHookFile(
            Path.Combine(profile, ".cursor", "hooks.json"), scriptPath, DesktopHookConfigInstaller.TryMergeCursor);
        desktopHookConfigs["Codex"] = MergeDesktopHookFile(
            Path.Combine(profile, ".codex", "hooks.json"), scriptPath, DesktopHookConfigInstaller.TryMergeCodex);
        desktopHookConfigs["Gemini"] = MergeDesktopHookFile(
            Path.Combine(profile, ".gemini", "config", "hooks.json"), scriptPath, DesktopHookConfigInstaller.TryMergeGemini);
        UpdateTaskNoticeStore(store =>
        {
            store.SaveHookConfigs(desktopHookConfigs);
            return true;
        });
    }

    private static string MergeDesktopHookFile(
        string path,
        string? scriptPath,
        TryMergeDesktopHook merge)
    {
        if (scriptPath == null)
            return "写入失败（缺少钩子脚本）。";
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            if (!merge(existing, scriptPath, out var updated, out var status))
                return "写入失败（hooks.json 无法解析，已保留原文件）。";
            if (status == "unchanged")
                return "无需改动。";
            WriteTextAtomic(path, updated);
            return status == "created" ? "已创建。" : "已更新。";
        }
        catch
        {
            return "写入失败。";
        }
    }

    private void AddDesktopHookSettings(StackPanel panel)
    {
        panel.Children.Add(new TextBlock { Text = "图形界面任务完成提醒", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });
        panel.Children.Add(new TextBlock
        {
            Text = "官方钩子通过本机接收口送来任务结束事件。Gemini / Antigravity 只接收已确认的桌面空闲事件。Cursor 和 Codex 的命令行任务也可能触发提醒。任务通知会保存在收件箱。",
            Foreground = Brushes.SlateGray,
            TextWrapping = TextWrapping.Wrap
        });
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var inbox = new Button { Content = "打开收件箱", Margin = new Thickness(0, 0, 8, 6) };
        inbox.Click += (_, _) => OpenTaskNoticeInbox();
        var readAll = new Button { Content = "全部标为已读", Margin = new Thickness(0, 0, 8, 6) };
        readAll.Click += (_, _) => MarkAllTaskNoticesRead();
        var mute = new Button { ToolTip = "静音一小时，期间收到的任务仍会计入收件箱。", Margin = new Thickness(0, 0, 0, 6) };
        mute.Click += (_, _) => ToggleTaskNoticeMute();
        var board = new Button { Content = "打开工作台", IsEnabled = preferences.AgentWorkbenchEnabled, Margin = new Thickness(0,0,8,6) };
        board.Click += (_,_) => OpenWorkbench();
        actions.Children.Add(board);
        actions.Children.Add(inbox);
        actions.Children.Add(readAll);
        actions.Children.Add(mute);
        panel.Children.Add(actions);

        var tools = new WrapPanel();
        AddToolToggle("Cursor", preferences.CursorTaskNotices, value => preferences.CursorTaskNotices = value);
        AddToolToggle("Codex", preferences.CodexTaskNotices, value => preferences.CodexTaskNotices = value);
        AddToolToggle("Gemini", preferences.GeminiTaskNotices, value => preferences.GeminiTaskNotices = value);
        AddToolToggle("显示 Agent 工作台", preferences.AgentWorkbenchEnabled, value =>
        {
            preferences.AgentWorkbenchEnabled = board.IsEnabled = value;
            if (!value) workbench?.Close();
        });
        AddToolToggle("任务动画联动", preferences.AgentAnimations, value => preferences.AgentAnimations = value);
        AddToolToggle("本机保存后续任务摘要", preferences.SaveTaskSummaries, value => preferences.SaveTaskSummaries = value);
        var mcpToggle = AddToolToggle("MCP notify_task", preferences.McpTaskNotices, value => preferences.McpTaskNotices = value);
#if COMPANION_SAFE
        mcpToggle.IsEnabled = false;
        mcpToggle.Opacity = .55;
        ToolTipService.SetShowOnDisabled(mcpToggle, true);
        mcpToggle.ToolTip = "此版本不提供 MCP。";
#endif
        panel.Children.Add(tools);

        var fullscreenCards = new CheckBox
        {
            Content = "其他应用全屏时显示通知卡片",
            IsChecked = preferences.ShowTaskCardsOnFullscreen,
            Margin = new Thickness(0, 8, 0, 0)
        };
        fullscreenCards.Click += (_, _) =>
        {
            preferences.ShowTaskCardsOnFullscreen = fullscreenCards.IsChecked == true;
            SaveCompanion();
            SyncTaskNoticeOverlay();
        };
        panel.Children.Add(fullscreenCards);
        var connection = new TextBlock { Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(connection);
        connection.Loaded += (_, _) =>
        {
            TaskNoticesChanged += Refresh;
            Refresh();
        };
        connection.Unloaded += (_, _) => TaskNoticesChanged -= Refresh;

        CheckBox AddToolToggle(string label, bool enabled, Action<bool> set)
        {
            var toggle = new CheckBox { Content = label, IsChecked = enabled, Margin = new Thickness(0, 6, 14, 0) };
            toggle.Click += (_, _) =>
            {
                set(toggle.IsChecked == true);
                SaveCompanion();
                RefreshTaskNotices();
            };
            tools.Children.Add(toggle);
            return toggle;
        }

        void Refresh()
        {
            mute.Content = TaskNoticeMuteLabel;
            readAll.IsEnabled = taskNoticeStore?.Items.Any(item => !item.Read) == true;
            string[] officialTools = ["Cursor", "Codex", "Gemini"];
            var lines = new List<string> { "接收口 · " + desktopHookStatus, "配置" };
            foreach (var tool in officialTools)
                lines.Add($"  {tool} · {desktopHookConfigs.GetValueOrDefault(tool) ?? taskNoticeStore?.HookConfig(tool) ?? "尚未写入"}");
            lines.Add("  Codex 桌面需在 Settings → Hooks 中批准。");
            lines.Add("事件");
            foreach (var tool in officialTools)
                lines.Add($"  {tool} · {EventStatus(tool)}");
            lines.Add($"  MCP notify_task · {EventStatus(TaskNoticeStore.McpTool)}");
            if (!string.IsNullOrEmpty(taskNoticeError))
                lines.Add(taskNoticeError);
            connection.Text = string.Join(Environment.NewLine, lines);
        }

        string EventStatus(string tool) => taskNoticeStore?.EventStatus(tool) ?? "尚未收到过事件";
    }

    private delegate bool TryMergeDesktopHook(string? existingJson, string scriptPath, out string updatedJson, out string status);


    private static IEnumerable<string> DesktopHookScriptSources()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "hooks", DesktopHookConfigInstaller.ScriptFileName);
        yield return Path.Combine(AppContext.BaseDirectory, DesktopHookConfigInstaller.ScriptFileName);
    }


    private static void WriteRestrictedText(string path, string text)
    {
        WriteTextAtomic(path, text);
        RestrictToCurrentUser(path, false);
    }

    private static void WriteTextAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        if (File.Exists(path))
            File.Replace(temp, path, null);
        else
            File.Move(temp, path);
    }

    private static void RestrictToCurrentUser(string path, bool directory)
    {
        var user = WindowsIdentity.GetCurrent().User;
        if (user is null)
            return;
        if (directory)
        {
            var info = new DirectoryInfo(path);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(
                user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(security);
        }
        else
        {
            var info = new FileInfo(path);
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            info.SetAccessControl(security);
        }
    }
}
