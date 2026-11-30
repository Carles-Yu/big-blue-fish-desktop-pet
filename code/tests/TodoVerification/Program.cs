using System.Text.Json;
using BigBlueFish.Todos;

int checks = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception("Todo verification failed: " + label); checks++; }
void Throws<T>(Action action, string label) where T : Exception
{
    try { action(); } catch (T) { checks++; return; }
    throw new Exception("Todo verification failed (no " + typeof(T).Name + "): " + label);
}
JsonElement J(object value) => JsonSerializer.SerializeToElement(value);
JsonElement Raw(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.Clone(); }

var root = Path.Combine(Path.GetTempPath(), "bigbluefish-todo-" + Guid.NewGuid().ToString("N"));
try
{
    var china = TimeZoneInfo.CreateCustomTimeZone("Test+8", TimeSpan.FromHours(8), "Test+8", "Test+8");
    var now = new DateTimeOffset(2026, 11, 26, 3, 0, 0, TimeSpan.Zero);
    var store = new TodoStore(root, china, () => now);
    int changes = 0; store.Changed += () => changes++;

    // Default directory is its own folder, not the memory database folder.
    Environment.SetEnvironmentVariable("BIGBLUEFISH_TODOS", null);
    var defaultDir = TodoStore.DefaultDirectory();
    Check(defaultDir.EndsWith(Path.Combine("BigBlueFish", "todos")), "Default todo directory is separate from memory");
    Check(!defaultDir.Contains("memory", StringComparison.OrdinalIgnoreCase), "Todo store does not live in the memory folder");

    // Title only: everything else stays empty, priority defaults to medium.
    var minimal = store.Add(J(new { title = "  买猫粮  " }));
    Check(minimal.Title == "买猫粮" && minimal.Project == null && minimal.Due == null && minimal.Subtasks.Count == 0, "Minimal add keeps optional fields empty");
    Check(minimal.Priority == "medium" && !minimal.Completed && minimal.Id.StartsWith("td-"), "Default priority and local id");
    Check(minimal.Source == null, "No invented source");
    Check(changes == 1, "Add raises Changed");

    // Full add with client fallback name.
    var full = store.Add(Raw("""{"title":"发布 1.1.0","project":"蓝色大肥鱼","subtasks":["跑测试",{"title":"写更新日志","done":true}],"priority":"high","due":"2026-11-28T15:00"}"""), "cursor-vscode");
    Check(full.Project == "蓝色大肥鱼" && full.Priority == "high", "Project and priority stored");
    Check(full.Subtasks.Count == 2 && full.Subtasks[0].Id == "s1" && !full.Subtasks[0].Done && full.Subtasks[1].Done, "Subtasks from strings and objects");
    Check(full.Due == "2026-11-28T15:00:00+08:00", "Local wall time gets this computer's offset: " + full.Due);
    Check(store.DueDisplay(full.Due) == "11月28日 15:00", "Due shown in local time zone");
    Check(full.Source == "cursor-vscode", "MCP client name used when source omitted");
    var explicitSource = store.Add(J(new { title = "看邮件", source = "Codex", priority = "低" }), "fallback");
    Check(explicitSource.Source == "Codex" && explicitSource.Priority == "low", "Explicit source wins; Chinese priority accepted");

    // Due formats.
    Check(store.NormalizeDue("2026-12-01") == "2026-12-01", "Date-only due kept as date");
    Check(store.DueDisplay("2026-12-01") == "12月1日", "Date-only display");
    Check(store.NormalizeDue("2026-11-28T07:00:00Z") == "2026-11-28T07:00:00+00:00", "UTC due accepted");
    Check(store.DueDisplay("2026-11-28T07:00:00+00:00") == "11月28日 15:00", "UTC instant displayed in local zone");
    Throws<ArgumentException>(() => store.NormalizeDue("下周五"), "Free text due rejected");
    Throws<ArgumentException>(() => store.NormalizeDue("2026-13-01"), "Invalid date rejected");

    // Validation.
    Throws<ArgumentException>(() => store.Add(J(new { })), "Title required");
    Throws<ArgumentException>(() => store.Add(J(new { title = "   " })), "Blank title rejected");
    Throws<ArgumentException>(() => store.Add(J(new { title = "x", priority = "urgent" })), "Unknown priority rejected");
    Throws<ArgumentException>(() => store.Add(J(new { title = "x", color = "red" })), "Appearance or unknown fields rejected");
    Throws<ArgumentException>(() => store.Add(J(new { title = new string('长', 201) })), "Title length limit");
    Throws<ArgumentException>(() => store.Add(J(new { title = "x", subtasks = "not array" })), "Subtasks must be an array");
    Check(store.Items.Count == 3, "Rejected adds do not persist anything");

    // Update: partial patch, clear with null, subtask replacement keeps ticks by title.
    now = now.AddMinutes(5);
    var updated = store.Update(Raw($$"""{"id":"{{full.Id}}","title":"发布 1.1.1","due":null,"subtasks":["写更新日志","打包"]}"""));
    Check(updated.Title == "发布 1.1.1" && updated.Due == null && updated.Project == "蓝色大肥鱼" && updated.Priority == "high", "Update changes only given fields");
    Check(updated.Subtasks.Count == 2 && updated.Subtasks[0].Title == "写更新日志" && updated.Subtasks[0].Done && updated.Subtasks[0].Id == "s2", "Same-title subtask keeps id and tick");
    Check(updated.Subtasks[1].Id == "s3" && !updated.Subtasks[1].Done, "New subtask gets a fresh id");
    Check(updated.UpdatedAt == now, "UpdatedAt advanced");
    Throws<ArgumentException>(() => store.Update(J(new { id = "td-missing", title = "x" })), "Unknown id rejected");
    Throws<ArgumentException>(() => store.Update(J(new { title = "x" })), "Update requires id");

    // Complete: one subtask, then the whole item, then undo.
    var sub = store.Complete(J(new { id = full.Id, subtask_id = "s3" }));
    Check(sub.Subtasks.Single(t => t.Id == "s3").Done && !sub.Completed, "Ticking a subtask does not complete the todo");
    Throws<ArgumentException>(() => store.Complete(J(new { id = full.Id, subtask_id = "s99" })), "Unknown subtask rejected");
    var done = store.Complete(J(new { id = minimal.Id }));
    Check(done.Completed && done.CompletedAt == now, "complete_todo completes");
    Check(store.List(J(new { })).Count == 2 && store.List(J(new { status = "completed" })).Single().Id == minimal.Id, "List filters open/completed");
    Check(store.List(J(new { status = "all", project = "蓝色大肥鱼" })).Single().Id == full.Id, "List filters by project");
    Throws<ArgumentException>(() => store.List(J(new { status = "later" })), "Unknown list status rejected");
    store.Complete(J(new { id = minimal.Id, completed = false }));
    Check(!store.Find(minimal.Id).Completed && store.Find(minimal.Id).CompletedAt == null, "Completion can be undone");

    // Desktop operations.
    store.SetSubtask(full.Id, "s3", false);
    store.SetCompleted(explicitSource.Id, true);
    store.SetCollapsed(full.Id, true);
    int before = changes;
    store.SetPosition(full.Id, 1500.5, 40);
    Check(changes == before, "Dragging a note saves silently without re-rendering");

    // Restart: everything is still there.
    var reopened = new TodoStore(root, china, () => now);
    var again = reopened.Find(full.Id);
    Check(reopened.Items.Count == 3, "Todos survive restart");
    Check(again.Title == "发布 1.1.1" && again.Collapsed && again.Left == 1500.5 && again.Top == 40, "Note position and collapsed state survive restart");
    Check(!again.Subtasks.Single(t => t.Id == "s3").Done && again.Subtasks.Single(t => t.Id == "s2").Done, "Subtask ticks survive restart");
    Check(reopened.Find(explicitSource.Id).Completed, "Completion survives restart");
    Check(reopened.Find(full.Id).Source == "cursor-vscode", "Source survives restart");

    // Describe exposes local display time and ids for MCP.
    var described = JsonSerializer.SerializeToElement(reopened.Describe(reopened.Find(full.Id)));
    Check(described.GetProperty("id").GetString() == full.Id && described.GetProperty("subtasks").GetArrayLength() == 2, "Describe includes id and subtasks");

    // Delete and reset.
    reopened.ResetPositions();
    Check(reopened.Items.All(i => i.Left == null && i.Top == null), "Positions can be reset");
    reopened.Delete(minimal.Id);
    Check(new TodoStore(root, china).Items.Count == 2, "Delete persists");

    // An unreadable file is kept aside and the backup is used.
    File.WriteAllText(Path.Combine(root, "todos.json"), "{broken");
    var recovered = new TodoStore(root, china, () => now);
    Check(recovered.Items.Count >= 2, "Backup loaded when the main file is unreadable");
    Check(Directory.GetFiles(root, "todos.json.unreadable-*").Length == 1, "Unreadable file preserved, not overwritten");

    // Memos live in the same store, default source is 聊天, and MCP list_todos does not mix them in.
    var memo = recovered.AddMemo("带伞提醒", "明天出门记得带折叠伞");
    Check(memo.Kind == TodoStore.MemoKind && memo.Source == "聊天" && memo.Body == "明天出门记得带折叠伞", "Memo stored with kind=memo and source=聊天");
    Check(recovered.List(J(new { status = "all" })).All(i => i.Kind == TodoStore.DefaultKind), "MCP list_todos excludes memos");

    // Desktop manual todo create and edit.
    var manual = recovered.AddTodo("整理桌面", "日常", ["擦桌子", "倒水"], "高", "2026-12-02 10:00");
    Check(manual.Kind == TodoStore.DefaultKind && manual.Priority == "high" && manual.Due == "2026-12-02T10:00:00+08:00" && manual.Subtasks.Count == 2, "Desktop AddTodo validates and stores fields");
    recovered.SetSubtask(manual.Id, manual.Subtasks[0].Id, true);
    var edited = recovered.UpdateItem(manual.Id, "整理书桌", "日常", ["擦桌子", "收书"], "low", null);
    Check(edited.Title == "整理书桌" && edited.Priority == "low" && edited.Due == null && edited.Subtasks[0].Done && !edited.Subtasks[1].Done, "Desktop UpdateItem preserves matching subtask done state");

    // Legacy todos.json without Kind loads as todo.
    var legacyDir = Path.Combine(root, "legacy");
    Directory.CreateDirectory(legacyDir);
    File.WriteAllText(Path.Combine(legacyDir, "todos.json"), """{"Version":1,"Items":[{"Id":"td-legacy1","Title":"旧待办"}]}""");
    var legacyStore = new TodoStore(legacyDir, china, () => now);
    Check(legacyStore.Find("td-legacy1").Kind == TodoStore.DefaultKind, "Legacy item without Kind defaults to todo");
    Check(legacyStore.List(J(new { status = "all" })).Count == 1, "Legacy item appears in list_todos");

    // Chat command parsing: never hijack 记住, redirect 加个待办, parse memo commands.
    Check(TodoStore.ParseChatNoteCommand("记住我喜欢蓝鲸").Intent == ChatNoteIntent.None, "Remember command is never hijacked");
    Check(TodoStore.ParseChatNoteCommand("请记住，明天休息").Intent == ChatNoteIntent.None, "Please-remember command is never hijacked");
    Check(TodoStore.ParseChatNoteCommand("加个待办：买牛奶").Intent == ChatNoteIntent.TodoRedirect, "Todo command in chat redirects to todo window");
    var singleMemo = TodoStore.ParseChatNoteCommand("写进备忘录：明天带伞");
    Check(singleMemo.Intent == ChatNoteIntent.Memo && singleMemo.Title == "明天带伞" && singleMemo.Body == null, "Single-line memo parsed");
    var multiMemo = TodoStore.ParseChatNoteCommand("帮我记一下\n会议纪要\n1. 确认进度\n2. 约下周评审");
    Check(multiMemo.Intent == ChatNoteIntent.Memo && multiMemo.Title == "会议纪要" && multiMemo.Body == "1. 确认进度\n2. 约下周评审", "Multi-line memo parsed into title and body");
    var emptyMemo = TodoStore.ParseChatNoteCommand("记一下");
    Check(emptyMemo.Intent == ChatNoteIntent.Memo && emptyMemo.Title == "", "Empty memo command detected");

    Console.WriteLine($"Todo store: {checks} checks passed.");
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}
