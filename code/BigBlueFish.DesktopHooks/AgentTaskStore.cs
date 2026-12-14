using System.Text.Json;

namespace BigBlueFish.DesktopHooks;

public sealed record AgentTask(string Source, string Id, string Title, string? Project, string Status,
    DateTimeOffset Started, DateTimeOffset Updated, TaskNoticeSessionKey? Session, string? Message);

public sealed record AgentUpdate(bool Accepted, string Status, bool Notify, AgentTask? Task);

// Mutations are serialized on the WPF dispatcher. Ended tasks live in the existing notice history.
public sealed class AgentTaskStore
{
    public static readonly Dictionary<string,string> Labels = new()
    {
        ["running"]="运行中", ["waiting_user"]="等待确认", ["completed"]="已完成", ["failed"]="未能完成",
        ["cancelled"]="已取消", ["interrupted"]="被停下了", ["ended"]="结束了", ["unknown"]="状态未知"
    };
    private readonly string path;
    private readonly Func<DateTimeOffset> clock;
    private readonly TaskNoticeStore notices;
    private AgentTask[] active = [];
    public IReadOnlyList<AgentTask> Active => active;
    public static bool Terminal(string status) => status is "completed" or "failed" or "cancelled" or "interrupted" or "ended";
    public static string Code(string label) => Labels.FirstOrDefault(p => p.Value == label).Key ?? "unknown";
    private static bool Equal(string? a, string b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static bool Match(TaskNoticeSessionKey? a, TaskNoticeSessionKey? b) => a?.TurnId != null && a == b;

    public AgentTaskStore(string path, TaskNoticeStore notices, Func<DateTimeOffset>? clock = null)
    {
        this.path = path;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        this.notices = notices;
        foreach (var file in new[] { path, path + ".bak" })
        {
            if (!File.Exists(file)) continue;
            try
            {
                var tasks = JsonSerializer.Deserialize<AgentTask[]>(File.ReadAllBytes(file));
                if (tasks == null || tasks.Any(t => t == null || string.IsNullOrWhiteSpace(t.Id) ||
                    string.IsNullOrWhiteSpace(t.Source) || string.IsNullOrWhiteSpace(t.Title))) throw new JsonException();
                active = tasks.Where(t => Finished(t.Source,t.Id,t.Session) == null)
                    .Select(t => t with { Status = "unknown" }).ToArray();
                break;
            }
            catch (JsonException) { File.Move(file, file + ".invalid-" + Guid.NewGuid().ToString("N")); }
        }
    }

    private TaskNotice? Finished(string source, string id, TaskNoticeSessionKey? session) =>
        notices.Items.FirstOrDefault(n => Terminal(Code(n.Status)) && Equal(n.Source ?? n.Tool, source)
            && (n.TaskId == id || !n.Ambiguous && n.TaskId == null && n.SourceKind == TaskNoticeSourceKind.OfficialHook && Match(session,n.SessionKey)
                && !active.Any(t => Equal(t.Source,source) && t.Id != id && Match(t.Session,session))));

    private void Save(AgentTask[] next, bool retain = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(next.Select(t => retain ? t : t with { Message = null })));
        if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
        else File.Move(temp,path);
        active = next;
    }

    public bool Expire()
    {
        var cutoff = clock().AddMinutes(-30);
        if (!active.Any(t => t.Status == "running" && t.Updated < cutoff)) return false;
        Save(active.Select(t => t.Status == "running" && t.Updated < cutoff ? t with { Status = "unknown" } : t).ToArray());
        return true;
    }

    public AgentUpdate Report(string source, string id, string title, string status, string? project = null,
        string? message = null, TaskNoticeSessionKey? session = null, bool saveSummary = false, bool notify = true)
    {
        if (!Labels.ContainsKey(status)) throw new ArgumentException("未知任务状态。");
        var old = active.FirstOrDefault(t => Equal(t.Source,source) && t.Id == id);
        if (session == null || session.TurnId == null && session.SessionId == old?.Session?.SessionId) session = old?.Session;
        var finished = Finished(source,id,session);
        if (finished != null)
        {
            if (old != null)
            {
                notices.ResolveWaiting(source,id);
                Save(active.Where(t => t != old).ToArray());
            }
            if (Terminal(status) && finished.SourceKind == TaskNoticeSourceKind.OfficialHook && Match(session,finished.SessionKey))
                notices.Enqueue(TaskNoticeStore.McpTool,project ?? title,Labels[status],TaskNoticeSourceKind.McpNotifyTask,
                    session,source,id,saveSummary ? message : null,title);
            return new(false,Code(Finished(source,id,session)?.Status ?? finished.Status),false,null);
        }

        var now = clock();
        var task = new AgentTask(source,id,title,project ?? old?.Project,status,old?.Started ?? now,now,session,
            saveSummary ? message ?? old?.Message : null);
        var others = active.Where(t => t != old).ToArray();
        bool terminal = Terminal(status);
        bool show = false;
        if (terminal || status == "waiting_user" && old?.Status != status && notify)
            show = notices.Enqueue(TaskNoticeStore.McpTool,task.Project ?? title,Labels[status],TaskNoticeSourceKind.McpNotifyTask,
                session,source,id,task.Message,title,silent: !notify);
        if (status != "waiting_user") notices.ResolveWaiting(source,id);
        if (!terminal || old != null) Save(terminal ? others : others.Prepend(task).ToArray(), saveSummary);
        return new(true,status,show && notify,task);
    }

    public bool FinishHook(string source, string? project, string phrase, TaskNoticeSessionKey? session, string? summary)
    {
        var matches = active.Where(t => Equal(t.Source,source) && Match(session,t.Session)).ToArray();
        var task = matches.Length == 1 ? matches[0] : null;
        var added = notices.Enqueue(source, project ?? task?.Project, phrase, TaskNoticeSourceKind.OfficialHook,
            session,source,task?.Id,summary,task?.Title, allowCrossChannel: matches.Length <= 1);
        if (task != null)
        {
            notices.ResolveWaiting(source,task.Id);
            Save(active.Where(t => t != task).ToArray());
        }
        return added;
    }
}
