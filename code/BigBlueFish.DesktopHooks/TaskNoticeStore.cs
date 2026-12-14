using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BigBlueFish.DesktopHooks;

[JsonConverter(typeof(JsonStringEnumConverter<TaskNoticeSourceKind>))]
public enum TaskNoticeSourceKind { OfficialHook, McpNotifyTask }

public sealed record TaskNoticeSessionKey(string SessionId, string? TurnId = null)
{
    [JsonIgnore]
    public string ShortLabel => TurnId == null ? Short(SessionId) : $"{Short(SessionId)} / {Short(TurnId)}";

    private static string Short(string value) => value.Length <= 10 ? value : value[..8] + "…";
}

public sealed record TaskNotice(
    string Id,
    string Tool,
    string? ProjectName,
    string Status,
    DateTimeOffset CreatedAt,
    TaskNoticeSourceKind SourceKind,
    TaskNoticeSessionKey? SessionKey,
    bool Read = false,
    bool DismissedFromOverlay = false,
    string? Source = null, string? TaskId = null, string? Summary = null, string? TaskTitle = null, bool Ambiguous = false)
{
    public static string LocalTime(DateTimeOffset time)
    {
        var local = time.ToLocalTime();
        return local.ToString(local.Date == DateTime.Today ? "'今天' HH:mm" : "M'月'd'日' HH:mm", CultureInfo.InvariantCulture);
    }
}

// All mutations are serialized by the Windows companion dispatcher.
public sealed class TaskNoticeStore
{
    public const int HistoryLimit = 500;
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions FileOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public const string McpTool = "任务";
    private readonly string path;
    private readonly Func<DateTimeOffset> clock;
    private NoticeFile data;

    private sealed record NoticeFile(
        TaskNotice[] Items,
        Dictionary<string, DateTimeOffset> LastReceived,
        Dictionary<string, string> HookConfigs);

    public TaskNoticeStore(string path, Func<DateTimeOffset>? clock = null)
    {
        this.path = path;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        data = Load();
    }

    public string DirectoryPath => Path.GetDirectoryName(Path.GetFullPath(path))!;
    public IReadOnlyList<TaskNotice> Items => data.Items;
    public DateTimeOffset? LastReceived(string tool) => data.LastReceived.TryGetValue(tool, out var time) ? time : null;
    public string HookConfig(string tool) => data.HookConfigs.GetValueOrDefault(tool, "尚未写入");
    public string EventStatus(string tool) =>
        LastReceived(tool) is { } time ? "最近一次：" + TaskNotice.LocalTime(time) : "尚未收到过事件";

    public bool Enqueue(string tool, string? project, string status, TaskNoticeSourceKind sourceKind, TaskNoticeSessionKey? sessionKey = null,
        string? source = null, string? taskId = null, string? summary = null, string? title = null, bool silent = false, bool allowCrossChannel = true)
    {
        var now = clock().ToUniversalTime();
        bool official = sourceKind == TaskNoticeSourceKind.OfficialHook;
        source = official ? tool : source;
        if (string.IsNullOrWhiteSpace(sessionKey?.SessionId) || !official && string.IsNullOrWhiteSpace(source))
            sessionKey = null;
        foreach (var item in data.Items)
        {
            var origin = item.Source ?? (item.SourceKind == TaskNoticeSourceKind.OfficialHook ? item.Tool : null);
            if (source == null || !string.Equals(source, origin, StringComparison.OrdinalIgnoreCase)) continue;
            if (official && item.SourceKind == sourceKind && sessionKey != null && item.SessionKey == sessionKey &&
                item.Status == status && item.CreatedAt <= now && now - item.CreatedAt <= DuplicateWindow) return false;
            if (!official && item.SourceKind == sourceKind && taskId != null && item.TaskId == taskId && status == item.Status && status != "等待确认") return false;
            if (!allowCrossChannel || item.Ambiguous || item.SourceKind == sourceKind || sessionKey?.TurnId == null || item.SessionKey != sessionKey ||
                status == "等待确认" || item.Status == "等待确认") continue;
            if (item.TaskId != null && taskId != null && item.TaskId != taskId) continue;
            if (!official)
            {
                var merged = item with { Source = source, TaskId = taskId ?? item.TaskId, Summary = summary ?? item.Summary,
                    TaskTitle = title ?? project, Status = item.Status == "结束了" ? status : item.Status };
                Commit(data with { Items = data.Items.Select(x => x.Id == item.Id ? merged : x).ToArray() });
            }
            return false;
        }

        var notice = new TaskNotice(Guid.NewGuid().ToString("N"), tool,
            string.IsNullOrWhiteSpace(project) ? null : project.Trim(), status, now, sourceKind, sessionKey, Read: silent, DismissedFromOverlay: silent, Source: source, TaskId: taskId, Summary: summary, TaskTitle: title, Ambiguous: !allowCrossChannel);
        var received = new Dictionary<string, DateTimeOffset>(data.LastReceived) { [tool] = now };
        Commit(data with { Items = NewestFirst(data.Items.Prepend(notice)), LastReceived = received });
        return true;
    }

    public void ResolveWaiting(string source, string taskId)
    {
        bool Pending(TaskNotice n) => n.TaskId == taskId && string.Equals(n.Source,source,StringComparison.OrdinalIgnoreCase)
            && n.Status == "等待确认" && !n.Read;
        if (data.Items.Any(Pending))
            Commit(data with { Items = data.Items.Select(n => Pending(n) ? n with { Read = true, DismissedFromOverlay = true } : n).ToArray() });
    }

    public void MarkRead(string id, bool dismiss)
    {
        if (data.Items.Any(item => item.Id == id && (!item.Read || dismiss && !item.DismissedFromOverlay)))
            Commit(data with { Items = data.Items.Select(item => item.Id == id
                ? item with { Read = true, DismissedFromOverlay = item.DismissedFromOverlay || dismiss } : item).ToArray() });
    }

    public void MarkAllRead(IEnumerable<string> visibleIds)
    {
        if (!data.Items.Any(item => !item.Read))
            return;
        var visible = visibleIds.ToHashSet();
        Commit(data with { Items = data.Items.Select(item => item with
        {
            Read = true,
            DismissedFromOverlay = item.DismissedFromOverlay || visible.Contains(item.Id)
        }).ToArray() });
    }

    public void SaveHookConfigs(Dictionary<string, string> configs)
    {
        if (configs.Count != data.HookConfigs.Count || configs.Any(pair => HookConfig(pair.Key) != pair.Value))
            Commit(data with { HookConfigs = new(configs) });
    }

    private static TaskNotice[] NewestFirst(IEnumerable<TaskNotice> items) =>
        items.OrderByDescending(item => item.CreatedAt).Take(HistoryLimit).ToArray();

    private NoticeFile Load()
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            try
            {
                var file = JsonSerializer.Deserialize<NoticeFile>(File.ReadAllText(candidate));
                if (file?.Items == null || file.Items.Any(item => item == null || string.IsNullOrWhiteSpace(item.Id) ||
                    string.IsNullOrWhiteSpace(item.Tool) || string.IsNullOrWhiteSpace(item.Status) || item.CreatedAt == default) ||
                    file.LastReceived == null || file.HookConfigs == null)
                    throw new JsonException("任务通知历史格式无效。");
                return file with { Items = NewestFirst(file.Items) };
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
            {
                // A failed move must prevent writes to the original path.
                File.Move(candidate, candidate + ".unreadable-" + $"{clock():yyyyMMddHHmmss}-{Guid.NewGuid():N}");
            }
        }
        return new NoticeFile([], new(), new());
    }

    private void Commit(NoticeFile next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(next, FileOptions));
        if (File.Exists(path))
            File.Replace(temp, path, path + ".bak");
        else
            File.Move(temp, path);
        data = next;
    }
}
