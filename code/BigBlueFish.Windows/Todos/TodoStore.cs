using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BigBlueFish.Todos;

// Local todo sticky notes. Kept apart from the memory database and from task-end notice cards:
// turning memory off never touches this file, and notify_task never writes here.
public sealed class TodoSubtask
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Done { get; set; }
}

public sealed class TodoItem
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = TodoStore.DefaultKind;
    public string Title { get; set; } = "";
    public string? Body { get; set; }
    public string? Project { get; set; }
    public List<TodoSubtask> Subtasks { get; set; } = new();
    public string Priority { get; set; } = TodoStore.DefaultPriority;
    // Either a local date "yyyy-MM-dd" or an instant "yyyy-MM-ddTHH:mm:sszzz".
    public bool ReminderEnabled { get; set; }
    public int AdvanceMinutes { get; set; } = 30;
    public bool AdvanceSent { get; set; }
    public bool DueSent { get; set; }
    public DateTimeOffset? SnoozeUntil { get; set; }

    internal void Configure(string? due, bool enabled, int minutes)
    {
        if (minutes is not (0 or 10 or 30 or 60)) throw new ArgumentException("提前时间可选 0、10、30、60 分钟。");
        if (Due != due || enabled != ReminderEnabled)
        {
            DueSent = false;
            SnoozeUntil = null;
            AdvanceSent = false;
        }
        if (minutes != AdvanceMinutes) AdvanceSent = false;
        Due = due;
        AdvanceMinutes = minutes;
        ReminderEnabled = enabled && due != null && Kind == TodoStore.DefaultKind;
    }

    public string? Due { get; set; }
    public string? Source { get; set; }
    public bool Completed { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    // Desktop note state, owned by the user interface only. Not part of the MCP contract.
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool Collapsed { get; set; }
    public bool Pinned { get; set; }
    public bool DismissedFromDesktop { get; set; }
}

public enum ChatNoteIntent { None, Memo, TodoRedirect }

public readonly record struct ChatNoteCommand(ChatNoteIntent Intent, string Title, string? Body);

public sealed class TodoStore
{
    public const string DefaultKind = "todo";
    public const string MemoKind = "memo";
    public const string DefaultPriority = "medium";
    public const int TitleLimit = 200;
    public const int BodyLimit = 2000;
    public const int ProjectLimit = 120;
    public const int SourceLimit = 60;
    public const int SubtaskLimit = 50;
    public const int ItemLimit = 500;
    public static readonly string[] Kinds = [DefaultKind, MemoKind];
    public static readonly string[] Priorities = ["high", "medium", "low"];
    private static readonly JsonSerializerOptions FileOptions = new() { WriteIndented = true };
    private static readonly Regex Offset = new(@"(Z|[+-]\d{2}:?\d{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly string path;
    private readonly Func<DateTimeOffset> clock;
    private List<TodoItem> items = new();

    private readonly TimeZoneInfo? fixedZone;
    public TimeZoneInfo TimeZone => fixedZone ?? TimeZoneInfo.Local;
    public int DefaultAdvance { get; set; } = 30;
    internal DateTimeOffset Now => clock();
    internal void SaveAlerts(Action apply) => Commit(() => { apply(); return 0; }, false);
    public string FilePath => path;
    public IReadOnlyList<TodoItem> Items => items;
    public event Action? Changed;

    public TodoStore(string directory, TimeZoneInfo? timeZone = null, Func<DateTimeOffset>? clock = null)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "todos.json");
        fixedZone = timeZone;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        Load();
    }

    public static string DefaultDirectory()
    {
        var overridePath = Environment.GetEnvironmentVariable("BIGBLUEFISH_TODOS");
        if (!string.IsNullOrWhiteSpace(overridePath)) return overridePath;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BigBlueFish", "todos");
    }

    private sealed class TodoFile
    {
        public int Version { get; set; } = 1;
        public List<TodoItem> Items { get; set; } = new();
    }

    public string? RecoveryMessage { get; private set; }
    public bool Protected { get; private set; }
    private byte[]? snapshot;
    private string Backup(int i) => path + ".bak" + (i == 0 ? "" : "." + i);

    private static List<TodoItem> Decode(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1
            || !root.TryGetProperty("Items", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        var result = list.Deserialize<List<TodoItem>>()!;
        var ids = new HashSet<string>();
        foreach (var item in result)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)
                || string.IsNullOrWhiteSpace(item.Title) || !Kinds.Contains(item.Kind)
                || !Priorities.Contains(item.Priority) || item.Subtasks == null
                || item.Subtasks.Any(t => t == null || string.IsNullOrWhiteSpace(t.Id) || string.IsNullOrWhiteSpace(t.Title))
                || item.Subtasks.Select(t => t.Id).Distinct().Count() != item.Subtasks.Count)
                throw new JsonException();
        }
        return result;
    }

    private void Load()
    {
        foreach (var candidate in Enumerable.Range(0, 5).Select(Backup).Prepend(path))
        {
            try
            {
                var bytes = File.ReadAllBytes(candidate);
                items = Decode(bytes);
                snapshot = bytes;
                Protected = false;
                if (candidate != path) RecoveryMessage = "待办已从 " + Path.GetFileName(candidate) + " 恢复，请核对最近修改。";
                return;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Protected = true;
                if (candidate == path && e is JsonException)
                    try { File.Copy(path, path + ".unreadable-" + Guid.NewGuid().ToString("N")); }
                    catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            }
        }
        if (Protected) RecoveryMessage = "待办文件和备份无法读取，已禁止写入。请检查数据目录并恢复后重启。";
    }

    private static void AtomicWrite(string target, byte[] bytes)
    {
        var temp = target + ".tmp";
        File.WriteAllBytes(temp, bytes);
        if (File.Exists(target)) File.Replace(temp, target, null);
        else File.Move(temp, target);
    }

    private bool normalizedBackups;

    private void Save()
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new TodoFile { Items = items }, FileOptions);
        if (snapshot != null)
        {
            // Copy newest valid generations before replacing the primary. Never rotate a corrupt primary.
            if (normalizedBackups)
            {
                for (int i = 4; i > 0; i--)
                    if (File.Exists(Backup(i - 1))) File.Move(Backup(i - 1), Backup(i), true);
                AtomicWrite(Backup(0), snapshot);
            }
            else
            {
                var history = new List<byte[]> { snapshot };
                for (int i = 0; i < 5 && history.Count < 5; i++)
                {
                    if (!File.Exists(Backup(i))) continue;
                    var previous = File.ReadAllBytes(Backup(i));
                    if (history[^1].AsSpan().SequenceEqual(previous)) continue;
                    try { Decode(previous); history.Add(previous); }
                    catch (JsonException) { }
                }
                for (int i = history.Count - 1; i >= 0; i--) AtomicWrite(Backup(i), history[i]);
                normalizedBackups = true;
            }
        }
        AtomicWrite(path, bytes);
        snapshot = bytes;
    }

    private T Commit<T>(Func<T> change, bool notify = true)
    {
        if (Protected) throw new IOException(RecoveryMessage);
        T result;
        try { result = change(); Save(); }
        catch (Exception e)
        {
            items = snapshot == null ? new() : Decode(snapshot);
            if (e is IOException or UnauthorizedAccessException)
                throw new IOException("待办便签未能保存，已回滚，请检查本机目录权限和磁盘空间。", e);
            throw;
        }
        if (notify) Changed?.Invoke();
        return result;
    }

    public TodoItem Find(string id) => items.FirstOrDefault(i => i.Id == id) ?? throw new ArgumentException("找不到这条待办：" + id);

    // ---- MCP-shaped operations (argument validation lives here so it can be verified without a window) ----

    private void ConfigureReminder(TodoItem item, JsonElement args, string? due, bool added)
    {
        var enabled = added || item.ReminderEnabled || item.Due == null && due != null;
        if (args.TryGetProperty("reminder_enabled", out var flag))
            enabled = flag.ValueKind is JsonValueKind.True or JsonValueKind.False ? flag.GetBoolean() : throw new ArgumentException("reminder_enabled 必须为布尔值。");
        var minutes = added ? DefaultAdvance : item.AdvanceMinutes;
        if (args.TryGetProperty("advance_minutes", out var value) && (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out minutes)))
            throw new ArgumentException("advance_minutes 必须为整数。");
        item.Configure(due, enabled, minutes);
    }

    public TodoItem Add(JsonElement args, string? fallbackSource = null)
    {
        Only(args, "title", "project", "subtasks", "priority", "due", "reminder_enabled", "advance_minutes", "source");
        var title = Text(args, "title", TitleLimit, true)!;
        var project = Text(args, "project", ProjectLimit, false);
        var priority = args.TryGetProperty("priority", out var p) && p.ValueKind != JsonValueKind.Null ? Priority(p) : DefaultPriority;
        var due = args.TryGetProperty("due", out var d) && d.ValueKind != JsonValueKind.Null ? NormalizeDue(Str(d, "due")) : null;
        var source = Text(args, "source", SourceLimit, false) ?? Clean(fallbackSource, SourceLimit);
        var subtasks = args.TryGetProperty("subtasks", out var s) && s.ValueKind != JsonValueKind.Null ? Subtasks(s, null) : new();
        if (items.Count >= ItemLimit) throw new InvalidOperationException($"待办最多保存 {ItemLimit} 条，请先删除一些已完成的便签。");
        var now = clock();
        var item = new TodoItem
        {
            Id = NewId(), Title = title, Project = project, Priority = priority, Due = due, Source = source,
            Subtasks = subtasks, CreatedAt = now, UpdatedAt = now
        };
        ConfigureReminder(item, args, due, true);
        return Commit(() => { items.Add(item); return item; });
    }

    public TodoItem Update(JsonElement args)
    {
        Only(args, "id", "title", "project", "subtasks", "priority", "due", "reminder_enabled", "advance_minutes", "source", "completed");
        var item = Find(Text(args, "id", 64, true)!);
        string? title = null, project = null, priority = null, due = null, source = null;
        bool setProject = false, setDue = false, setSource = false;
        bool? completed = null;
        List<TodoSubtask>? subtasks = null;
        if (args.TryGetProperty("title", out _)) title = Text(args, "title", TitleLimit, true);
        if (args.TryGetProperty("project", out _)) { setProject = true; project = Text(args, "project", ProjectLimit, false); }
        if (args.TryGetProperty("source", out _)) { setSource = true; source = Text(args, "source", SourceLimit, false); }
        if (args.TryGetProperty("priority", out var p)) priority = p.ValueKind == JsonValueKind.Null ? DefaultPriority : Priority(p);
        if (args.TryGetProperty("due", out var d)) { setDue = true; due = d.ValueKind == JsonValueKind.Null ? null : NormalizeDue(Str(d, "due")); }
        if (args.TryGetProperty("subtasks", out var s)) subtasks = s.ValueKind == JsonValueKind.Null ? new() : Subtasks(s, item.Subtasks);
        if (args.TryGetProperty("completed", out var c)) completed = c.ValueKind is JsonValueKind.True or JsonValueKind.False ? c.GetBoolean() : throw new ArgumentException("completed 必须为 true 或 false。");
        return Commit(() =>
        {
            if (title != null) item.Title = title;
            if (setProject) item.Project = project;
            if (setSource) item.Source = source;
            if (priority != null) item.Priority = priority;
            ConfigureReminder(item, args, setDue ? due : item.Due, false);
            if (subtasks != null) item.Subtasks = subtasks;
            if (completed != null) MarkCompleted(item, completed.Value);
            item.UpdatedAt = clock();
            return item;
        });
    }

    public TodoItem Complete(JsonElement args)
    {
        Only(args, "id", "subtask_id", "completed");
        var item = Find(Text(args, "id", 64, true)!);
        var done = true;
        if (args.TryGetProperty("completed", out var c))
            done = c.ValueKind is JsonValueKind.True or JsonValueKind.False ? c.GetBoolean() : throw new ArgumentException("completed 必须为 true 或 false。");
        var subtaskId = Text(args, "subtask_id", 64, false);
        var subtask = subtaskId == null ? null : item.Subtasks.FirstOrDefault(t => t.Id == subtaskId) ?? throw new ArgumentException("找不到这个子任务：" + subtaskId);
        return Commit(() =>
        {
            if (subtask != null) subtask.Done = done; else MarkCompleted(item, done);
            item.UpdatedAt = clock();
            return item;
        });
    }

    public IReadOnlyList<TodoItem> List(JsonElement args)
    {
        Only(args, "status", "project");
        var status = Text(args, "status", 20, false) ?? "open";
        if (status is not ("open" or "completed" or "all" or "today" or "overdue" or "future"))
            throw new ArgumentException("不支持的待办筛选。");
        return Query(status, Text(args, "project", ProjectLimit, false)).ToList();
    }

    internal IEnumerable<TodoItem> Query(string status, string? project = null, string? search = null)
    {
        var local = TimeZoneInfo.ConvertTime(clock(), TimeZone).DateTime;
        DateTime Deadline(TodoItem item) => TodoReminderService.LocalDeadline(item.Due, TimeZone);
        bool Match(TodoItem item)
        {
            if (item.Kind == MemoKind || status == "memo") return status == "memo" && item.Kind == MemoKind;
            if (status == "all") return true;
            if (status == "completed" || item.Completed) return status == "completed" && item.Completed;
            if (status == "open") return true;
            if (item.Due == null) return false;
            var due = Deadline(item);
            return status switch
            {
                "today" => due.Date == local.Date,
                "overdue" => due < local,
                "future" => due.Date > local.Date,
                _ => false
            };
        }
        return items.Where(Match)
            .Where(i => project == null || string.Equals(i.Project, project, StringComparison.OrdinalIgnoreCase))
            .Where(i => string.IsNullOrWhiteSpace(search) || new[] { i.Title, i.Project, i.Body }.Concat(i.Subtasks.Select(t => t.Title))
                .Any(s => s?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true))
            .OrderBy(Deadline).ThenBy(i => Array.IndexOf(Priorities,i.Priority)).ThenBy(i => i.CreatedAt);
    }

    public object Describe(TodoItem item) => new
    {
        id = item.Id,
        title = item.Title,
        project = item.Project,
        priority = item.Priority,
        due = item.Due,
        due_display = DueDisplay(item.Due),
        reminder_enabled = item.ReminderEnabled,
        advance_minutes = item.AdvanceMinutes,
        snooze_until = item.SnoozeUntil,
        source = item.Source,
        completed = item.Completed,
        subtasks = item.Subtasks.Select(t => new { id = t.Id, title = t.Title, done = t.Done }).ToArray(),
        created_at = item.CreatedAt,
        updated_at = item.UpdatedAt,
        completed_at = item.CompletedAt
    };

    // Desktop visibility for a single note. The master "显示待办便签" switch is applied by the caller.
    // Pinned notes stay; unpinned completed todos and manually dismissed notes do not appear.
    // Memos are not auto-hidden when marked complete.
    public static bool ShouldShowOnDesktop(TodoItem item, bool notesVisible = true)
    {
        if (!notesVisible) return false;
        if (item.Pinned) return true;
        if (item.DismissedFromDesktop) return false;
        if (item.Kind != MemoKind && item.Completed) return false;
        return true;
    }


    public const string OtherInboxGroupName = "其他";

    public readonly record struct TodoInboxGroup(string Name, IReadOnlyList<TodoItem> Items, bool IsOther);

    // Membership for the glance inbox. Independent of the master desktop-notes switch,
    // of Collapsed, and of whether the item would currently be visible on screen.
    public static bool IsTuckedOpenTodo(TodoItem item) =>
        item.Kind == DefaultKind && !item.Completed && item.DismissedFromDesktop && !item.Pinned;

    public static int CountTuckedOpenTodos(IEnumerable<TodoItem> items) => items.Count(IsTuckedOpenTodo);

    public static IReadOnlyList<TodoInboxGroup> GroupTuckedOpenTodos(IEnumerable<TodoItem> items)
    {
        var named = new Dictionary<string, List<TodoItem>>(StringComparer.CurrentCulture);
        var other = new List<TodoItem>();
        foreach (var item in items)
        {
            if (!IsTuckedOpenTodo(item)) continue;
            var name = item.Project?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                other.Add(item);
                continue;
            }
            if (!named.TryGetValue(name, out var list))
            {
                list = new List<TodoItem>();
                named[name] = list;
            }
            list.Add(item);
        }

        var groups = named
            .OrderBy(entry => entry.Key, StringComparer.CurrentCulture)
            .Select(entry => new TodoInboxGroup(entry.Key, entry.Value, false))
            .ToList();
        if (other.Count > 0)
            groups.Add(new TodoInboxGroup(OtherInboxGroupName, other, true));
        return groups;
    }

    // ---- Desktop & chat operations ----

    private static readonly string[] MemoPrefixes = ["写进备忘录", "写进备忘", "加个备忘录", "加个备忘", "记进备忘录", "记个备忘", "帮我记一下", "记一下", "记下"];
    private static readonly string[] TodoRedirectPrefixes = ["加个待办", "记个待办", "新建待办", "添加待办", "写个待办"];

    public static ChatNoteCommand ParseChatNoteCommand(string input)
    {
        var text = input.Trim();
        if (text.Length == 0 || text.StartsWith("记住", StringComparison.Ordinal) || text.StartsWith("请记住", StringComparison.Ordinal))
            return new(ChatNoteIntent.None, "", null);
        foreach (var prefix in TodoRedirectPrefixes)
            if (text.StartsWith(prefix, StringComparison.Ordinal))
                return new(ChatNoteIntent.TodoRedirect, "", null);
        foreach (var prefix in MemoPrefixes)
        {
            if (!text.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var content = text[prefix.Length..].TrimStart('，', ',', '：', ':', ' ', '　').Trim();
            if (content.Length == 0) return new(ChatNoteIntent.Memo, "", null);
            var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
            var newline = normalized.IndexOf('\n');
            if (newline >= 0)
            {
                var lines = normalized.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                if (lines.Length == 0) return new(ChatNoteIntent.Memo, "", null);
                var title = lines[0].Length > TitleLimit ? lines[0][..TitleLimit] : lines[0];
                var body = lines.Length > 1 ? string.Join("\n", lines.Skip(1)) : null;
                if (body != null && body.Length > BodyLimit) body = body[..BodyLimit];
                return new(ChatNoteIntent.Memo, title, body);
            }
            if (content.Length > TitleLimit)
            {
                var body = content.Length > BodyLimit ? content[..BodyLimit] : content;
                return new(ChatNoteIntent.Memo, content[..TitleLimit], body);
            }
            return new(ChatNoteIntent.Memo, content, null);
        }
        return new(ChatNoteIntent.None, "", null);
    }

    public TodoItem AddMemo(string title, string? body = null, string source = "聊天", bool showOnDesktop = true)
    {
        var cleanTitle = RequireTextValue(title, "标题", TitleLimit);
        var cleanBody = Clean(body, BodyLimit);
        var cleanSource = Clean(source, SourceLimit) ?? "聊天";
        if (items.Count >= ItemLimit) throw new InvalidOperationException($"便签最多保存 {ItemLimit} 条，请先删除一些已完成的便签。");
        var now = clock();
        var item = new TodoItem
        {
            Id = NewId(), Kind = MemoKind, Title = cleanTitle, Body = cleanBody,
            Priority = DefaultPriority, Source = cleanSource, CreatedAt = now, UpdatedAt = now,
            DismissedFromDesktop = !showOnDesktop
        };
        return Commit(() => { items.Add(item); return item; });
    }

    public TodoItem AddTodo(string title, string? project = null, IEnumerable<string>? subtasks = null, string priority = DefaultPriority, string? due = null, string? source = null, bool remind = true, int? advance = null)
    {
        var cleanTitle = RequireTextValue(title, "标题", TitleLimit);
        var cleanProject = Clean(project, ProjectLimit);
        var cleanPriority = NormalizePriorityValue(priority);
        var cleanDue = string.IsNullOrWhiteSpace(due) ? null : NormalizeDue(due);
        var cleanSource = Clean(source, SourceLimit);
        var builtSubtasks = subtasks == null ? new List<TodoSubtask>() : BuildSubtasks(subtasks.Select(s => (s, (bool?)null)), null);
        if (items.Count >= ItemLimit) throw new InvalidOperationException($"待办最多保存 {ItemLimit} 条，请先删除一些已完成的便签。");
        var now = clock();
        var item = new TodoItem
        {
            Id = NewId(), Kind = DefaultKind, Title = cleanTitle, Project = cleanProject, Priority = cleanPriority,
            Due = cleanDue, Source = cleanSource, Subtasks = builtSubtasks, CreatedAt = now, UpdatedAt = now
        };
        item.Configure(cleanDue, remind, advance ?? DefaultAdvance);
        return Commit(() => { items.Add(item); return item; });
    }

    public TodoItem UpdateItem(string id, string title, string? project, IEnumerable<string>? subtaskTitles, string priority, string? due, string? body = null, bool? remind = null, int? advance = null)
    {
        var item = Find(id);
        var cleanTitle = RequireTextValue(title, "标题", TitleLimit);
        var cleanProject = item.Kind == MemoKind ? null : Clean(project, ProjectLimit);
        var cleanPriority = NormalizePriorityValue(priority);
        var cleanDue = item.Kind == MemoKind || string.IsNullOrWhiteSpace(due) ? null : NormalizeDue(due);
        var cleanBody = item.Kind == MemoKind ? Clean(body, BodyLimit) : null;
        var builtSubtasks = item.Kind == MemoKind || subtaskTitles == null
            ? new List<TodoSubtask>()
            : BuildSubtasks(subtaskTitles.Select(s => (s, (bool?)null)), item.Subtasks);
        return Commit(() =>
        {
            item.Title = cleanTitle;
            item.Project = cleanProject;
            item.Priority = cleanPriority;
            item.Configure(cleanDue, remind ?? item.ReminderEnabled, advance ?? item.AdvanceMinutes);
            item.Body = cleanBody;
            item.Subtasks = builtSubtasks;
            item.UpdatedAt = clock();
            return item;
        });
    }

    public void SetCompleted(string id, bool done) => Commit(() => { var item = Find(id); MarkCompleted(item, done); item.UpdatedAt = clock(); return 0; });

    public void SetSubtask(string id, string subtaskId, bool done) => Commit(() =>
    {
        var item = Find(id);
        (item.Subtasks.FirstOrDefault(t => t.Id == subtaskId) ?? throw new ArgumentException("找不到这个子任务。")).Done = done;
        item.UpdatedAt = clock();
        return 0;
    });

    public void SetCollapsed(string id, bool collapsed) => Commit(() => { Find(id).Collapsed = collapsed; return 0; });

    public void SetPinned(string id, bool pinned) => Commit(() => { Find(id).Pinned = pinned; return 0; });

    public void SetDismissedFromDesktop(string id, bool dismissed) => Commit(() =>
    {
        var item = Find(id);
        if (dismissed && item.Pinned) throw new ArgumentException("请先取消钉住，再从桌面收起。");
        item.DismissedFromDesktop = dismissed;
        return 0;
    });

    public void SetPosition(string id, double left, double top) =>
        Commit(() => { var item = Find(id); item.Left = left; item.Top = top; return 0; }, false);

    public void SetPositions(IEnumerable<(string Id, double Left, double Top)> positions)
    {
        var changes = positions.Select(t => (Item: Find(t.Id), t.Left, t.Top))
            .Where(t => t.Item.Left != t.Left || t.Item.Top != t.Top).ToArray();
        if (changes.Length == 0) return;
        Commit(() =>
        {
            foreach (var t in changes) { t.Item.Left = t.Left; t.Item.Top = t.Top; }
            return 0;
        }, false);
    }

    public void ResetPositions() => Commit(() => { foreach (var item in items) { item.Left = null; item.Top = null; } return 0; });

    public void Delete(string id) => Commit(() => items.RemoveAll(i => i.Id == id));

    // ---- Formatting ----

    public string? DueDisplay(string? due)
    {
        if (string.IsNullOrEmpty(due)) return null;
        if (DateTime.TryParseExact(due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToString("M月d日", CultureInfo.InvariantCulture);
        if (DateTimeOffset.TryParse(due, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
            return TimeZoneInfo.ConvertTime(instant, TimeZone).ToString("M月d日 HH:mm", CultureInfo.InvariantCulture);
        return due;
    }

    public static string PriorityLabel(string priority) => priority switch { "high" => "高", "low" => "低", _ => "中" };

    public string NormalizeDue(string value)
    {
        var text = value.Trim();
        if (text.Length is 0 or > 40) throw new ArgumentException("due 必须是 yyyy-MM-dd 或带时间的 ISO 8601 文字。");
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (Offset.IsMatch(text) && text.Length > 10
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
            return instant.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        string[] local = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"];
        if (DateTime.TryParseExact(text, local, CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall))
        {
            // A time without an offset means this computer's wall clock.
            if (TimeZone.IsInvalidTime(wall)) wall = wall.AddHours(1);
            return new DateTimeOffset(wall, TimeZone.GetUtcOffset(wall)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }
        throw new ArgumentException("due 必须是 yyyy-MM-dd，或 yyyy-MM-ddTHH:mm（本机时间）/ 带时区的 ISO 8601。");
    }

    // ---- Helpers ----

    private void MarkCompleted(TodoItem item, bool done)
    {
        if (item.Completed == done) return;
        item.Completed = done;
        item.SnoozeUntil = null;
        item.CompletedAt = done ? clock() : null;
    }

    private string NewId()
    {
        while (true)
        {
            var id = "td-" + Guid.NewGuid().ToString("N")[..8];
            if (items.All(i => i.Id != id)) return id;
        }
    }

    private static void Only(JsonElement args, params string[] names)
    {
        if (args.ValueKind != JsonValueKind.Object) throw new ArgumentException("参数必须为对象。");
        foreach (var property in args.EnumerateObject())
            if (!names.Contains(property.Name)) throw new ArgumentException("未知字段：" + property.Name);
    }

    private static string Str(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new ArgumentException(name + " 必须是文字。");

    private static string? Clean(string? value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length > limit ? text[..limit] : text;
    }

    private static string? Text(JsonElement args, string name, int limit, bool required)
    {
        if (!args.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return required ? throw new ArgumentException(name + " 必填。") : null;
        var text = Str(value, name).Trim();
        if (text.Length == 0) return required ? throw new ArgumentException(name + " 不能为空。") : null;
        if (text.Length > limit) throw new ArgumentException($"{name} 最多 {limit} 个字符。");
        return text;
    }

    private static string RequireTextValue(string? value, string name, int limit)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) throw new ArgumentException(name + "不能为空。");
        if (text.Length > limit) throw new ArgumentException($"{name}最多 {limit} 个字符。");
        return text;
    }

    private static string NormalizePriorityValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return DefaultPriority;
        var text = value.Trim().ToLowerInvariant();
        text = text switch { "高" => "high", "中" => "medium", "低" => "low", _ => text };
        return Priorities.Contains(text) ? text : throw new ArgumentException("priority 只能是 high、medium 或 low。");
    }

    private static string Priority(JsonElement value) => NormalizePriorityValue(Str(value, "priority"));

    // Accepts ["文字", ...] or [{"title":"文字","done":false}, ...]. When replacing, a subtask with the same
    // title keeps its id and, unless done is given, its ticked state.
    private static List<TodoSubtask> Subtasks(JsonElement value, List<TodoSubtask>? previous)
    {
        if (value.ValueKind != JsonValueKind.Array) throw new ArgumentException("subtasks 必须是数组。");
        var parsed = new List<(string Title, bool? Done)>();
        foreach (var entry in value.EnumerateArray())
        {
            string title; bool? done = null;
            if (entry.ValueKind == JsonValueKind.String) title = entry.GetString()!;
            else if (entry.ValueKind == JsonValueKind.Object)
            {
                Only(entry, "title", "done");
                title = Text(entry, "title", TitleLimit, true)!;
                if (entry.TryGetProperty("done", out var d))
                    done = d.ValueKind is JsonValueKind.True or JsonValueKind.False ? d.GetBoolean() : throw new ArgumentException("subtasks[].done 必须为 true 或 false。");
            }
            else throw new ArgumentException("subtasks 每项必须是文字或 {title, done}。");
            parsed.Add((title, done));
        }
        return BuildSubtasks(parsed, previous);
    }

    private static List<TodoSubtask> BuildSubtasks(IEnumerable<(string Title, bool? Done)> entries, List<TodoSubtask>? previous)
    {
        var list = entries.ToList();
        if (list.Count > SubtaskLimit) throw new ArgumentException($"subtasks 最多 {SubtaskLimit} 项。");
        var result = new List<TodoSubtask>();
        var unused = previous?.ToList() ?? new();
        int next = (previous ?? new()).Select(t => int.TryParse(t.Id.TrimStart('s'), out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        foreach (var entry in list)
        {
            var title = entry.Title.Trim();
            if (title.Length == 0 || title.Length > TitleLimit) throw new ArgumentException($"子任务必须是 1–{TitleLimit} 个字符。");
            var match = unused.FirstOrDefault(t => t.Title == title);
            if (match != null) unused.Remove(match);
            result.Add(new TodoSubtask { Id = match?.Id ?? "s" + next++, Title = title, Done = entry.Done ?? match?.Done ?? false });
        }
        return result;
    }
}
