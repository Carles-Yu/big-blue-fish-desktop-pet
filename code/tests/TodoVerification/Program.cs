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

    Check(JsonDocument.Parse(File.ReadAllText(recovered.FilePath + ".bak")).RootElement.GetProperty("Items").GetArrayLength() > 0, "valid backup before save");
    recovered.ResetPositions();
    Check(JsonDocument.Parse(File.ReadAllText(recovered.FilePath + ".bak")).RootElement.GetProperty("Items").GetArrayLength() > 0, "valid backup after recovery save");
    foreach (var bad in new[] { "{}", """{"Version":1,"Items":[null]}""", """{"Version":2,"Items":[]}""", """{"Version":1,"Items":[{"Id":"x","Title":"a"},{"Id":"x","Title":"b"}]}""" })
    {
        File.WriteAllText(recovered.FilePath,bad);
        Check(new TodoStore(root).Items.Count > 0, "invalid structure falls back");
    }
    recovered.ResetPositions();
    var guard = Path.Combine(root,"guard");
    Directory.CreateDirectory(guard);
    File.WriteAllText(Path.Combine(guard,"todos.json"),"{}");
    var locked = new TodoStore(guard);
    try { locked.ResetPositions(); throw new Exception("invalid save"); } catch (IOException) { }
    Check(locked.Protected && File.ReadAllText(locked.FilePath) == "{}", "protected store");
    var bulk = new TodoStore(Path.Combine(root,"bulk"));
    for (int i=0;i<50;i++) bulk.Add(J(new { title="n"+i }));
    bulk.SetPositions(bulk.Items.Select((x,i) => (x.Id,(double)i,0d)));
    Check(new TodoStore(Path.GetDirectoryName(bulk.FilePath)!).Items.All(x => x.Left != null)
        && !File.ReadAllText(bulk.FilePath+".bak").Contains("\"Left\": 0")
        && Directory.GetFiles(Path.GetDirectoryName(bulk.FilePath)!,"*.bak*").Length == 5, "one bulk commit with five generations");
    var time = new DateTimeOffset(2026,12,14,8,29,0,TimeSpan.FromHours(8));
    var dir = Path.Combine(root,"alerts");
    var todos = new TodoStore(dir,china,()=>time);
    var job = todos.Add(J(new {title="测试", due="2026-12-14T09:00", advance_minutes=30}));
    var alerts = new TodoReminderService(todos);
    var nine = new TimeOnly(9,0);
    Check(alerts.Poll(false,true,nine).Count == 0, "not early");
    time = time.AddMinutes(1);
    Check(alerts.Poll(true,true,nine).Count == 0 && alerts.Poll(false,true,nine).Single().Stage == "advance", "defer and deliver");
    todos = new TodoStore(dir,china,()=>time);
    alerts = new TodoReminderService(todos);
    Check(alerts.Poll(false,true,nine).Count == 0, "restart deduplication");
    alerts.Snooze([job.Id],10);
    time = time.AddMinutes(10);
    Check(alerts.Poll(false,true,nine).Single().Stage == "snooze", "snooze");
    todos.AddTodo("日期",due:"2026-12-14");
    time = time.AddMinutes(21);
    Check(alerts.Poll(false,true,nine).Count == 2 && todos.Query("overdue").Count() == 1, "date only morning and timed due");
    todos.Update(J(new { id=job.Id, due="2026-12-15T09:00" }));
    Check(todos.List(J(new {status="future"})).Single().Id == job.Id, "future");
    time = time.AddDays(1);
    Check(alerts.Poll(false,true,nine).Single().Id == job.Id && todos.Query("overdue").Count() == 2, "rescheduled and midnight");
    alerts.Snooze([job.Id],5);
    todos.SetCompleted(job.Id,true);
    time = time.AddMinutes(5);
    Check(alerts.Poll(false,true,nine).Count == 0, "completion cancels snooze");
    todos.AddTodo("错过",due:"2026-12-14");
    Check(alerts.Poll(false,true,nine,true).Count == 0 && alerts.Poll(false,true,nine).Count == 0,"skip startup catch-up");
    Throws<ArgumentException>(()=>todos.Add(J(new {title="x",advance_minutes=8})), "invalid advance");
    var originalId = bulk.Items[0].Id;
    var originalTitle = bulk.Find(originalId).Title;
    Directory.CreateDirectory(bulk.FilePath+".tmp");
    Throws<IOException>(() => bulk.Update(J(new { id=originalId,title="不能保存" })), "write failure reported");
    Check(bulk.Find(originalId).Title == originalTitle && new TodoStore(Path.GetDirectoryName(bulk.FilePath)!).Find(originalId).Title == originalTitle,
        "write failure rolls back memory and disk");
    var travel = new TodoStore(Path.Combine(root,"travel"),china,()=>time);
    var flight = travel.AddTodo("跨时区",due:"2026-12-15T01:30:00Z");
    Check(travel.Query("today").Single().Id == flight.Id, "local calendar for UTC deadline");
    var west = TimeZoneInfo.CreateCustomTimeZone("West",TimeSpan.FromHours(-8),"West","West");
    time = new DateTimeOffset(2026,12,15,3,0,0,TimeSpan.Zero);
    travel = new TodoStore(Path.Combine(root,"travel"),west,()=>time);
    Check(travel.Query("today").Single().Id == flight.Id && travel.Query("overdue").Any(), "timezone change and expired timestamp");
    travel.Delete(flight.Id);
    Check(new TodoReminderService(travel).Poll(false,true,nine).Count == 0,"delete cancels reminder");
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

    // Desktop tuck-away: complete hides, pin keeps, dismiss and show-again, un-complete, memo setting, migration, master switch.
    var deskDir = Path.Combine(root, "desktop-tuck");
    var desk = new TodoStore(deskDir, china, () => now);
    var openNote = desk.AddTodo("写周报");
    desk.SetPosition(openNote.Id, 320, 80);
    Check(TodoStore.ShouldShowOnDesktop(openNote), "New todos appear on the desktop");
    Check(!openNote.Pinned && !openNote.DismissedFromDesktop, "New todos start unpinned and not dismissed");
    desk.SetCompleted(openNote.Id, true);
    Check(!TodoStore.ShouldShowOnDesktop(desk.Find(openNote.Id)), "Completing an unpinned todo hides it");
    Check(desk.Find(openNote.Id).Left == 320 && desk.Find(openNote.Id).Top == 80, "Hiding a completed todo keeps its position");
    Check(!desk.Find(openNote.Id).DismissedFromDesktop, "Completing does not mark the note as manually dismissed");

    var pinnedNote = desk.AddTodo("钉住的待办");
    desk.SetPinned(pinnedNote.Id, true);
    desk.SetCompleted(pinnedNote.Id, true);
    Check(TodoStore.ShouldShowOnDesktop(desk.Find(pinnedNote.Id)), "A pinned todo stays on the desktop after completion");

    var dismissedNote = desk.AddTodo("先收起再贴回");
    desk.SetPosition(dismissedNote.Id, 400, 90);
    desk.SetDismissedFromDesktop(dismissedNote.Id, true);
    Check(!TodoStore.ShouldShowOnDesktop(desk.Find(dismissedNote.Id)), "Manual dismiss hides an incomplete todo");
    desk.SetDismissedFromDesktop(dismissedNote.Id, false);
    var shownAgain = desk.Find(dismissedNote.Id);
    Check(TodoStore.ShouldShowOnDesktop(shownAgain) && shownAgain.Left == 400 && shownAgain.Top == 90, "Showing again restores the previous position");

    var heldBack = desk.AddTodo("收起后再取消完成");
    desk.SetDismissedFromDesktop(heldBack.Id, true);
    desk.SetCompleted(heldBack.Id, true);
    desk.SetCompleted(heldBack.Id, false);
    Check(!TodoStore.ShouldShowOnDesktop(desk.Find(heldBack.Id)), "Un-completing a manually dismissed todo keeps it hidden");
    desk.SetCompleted(openNote.Id, false);
    Check(TodoStore.ShouldShowOnDesktop(desk.Find(openNote.Id)) && desk.Find(openNote.Id).Left == 320, "Un-completing a todo that was not dismissed shows it again at the old position");

    var autoMemo = desk.AddMemo("默认贴出的备忘");
    Check(TodoStore.ShouldShowOnDesktop(autoMemo) && !autoMemo.DismissedFromDesktop, "New memos appear when auto-show is on");
    var quietMemo = desk.AddMemo("只进窗口的备忘", "正文", "聊天", false);
    Check(quietMemo.DismissedFromDesktop && !TodoStore.ShouldShowOnDesktop(quietMemo), "New memos stay off the desktop when auto-show is off");
    desk.SetCompleted(autoMemo.Id, true);
    Check(TodoStore.ShouldShowOnDesktop(desk.Find(autoMemo.Id)), "Completing a memo does not auto-hide it");

    Throws<ArgumentException>(() => desk.SetDismissedFromDesktop(pinnedNote.Id, true), "A pinned note cannot be dismissed until it is unpinned");
    desk.SetPinned(pinnedNote.Id, false);
    Check(!TodoStore.ShouldShowOnDesktop(desk.Find(pinnedNote.Id)), "Unpinning a completed todo hides it");

    var deskDescribed = JsonSerializer.SerializeToElement(desk.Describe(desk.Find(openNote.Id)));
    Check(!deskDescribed.TryGetProperty("Pinned", out _) && !deskDescribed.TryGetProperty("pinned", out _), "MCP describe has no Pinned field");
    Check(!deskDescribed.TryGetProperty("DismissedFromDesktop", out _) && !deskDescribed.TryGetProperty("dismissedFromDesktop", out _) && !deskDescribed.TryGetProperty("dismissed_from_desktop", out _), "MCP describe has no dismiss field");
    var completedTool = desk.Complete(J(new { id = desk.AddTodo("工具勾完").Id }));
    var completedJson = JsonSerializer.SerializeToElement(desk.Describe(completedTool));
    Check(completedTool.Completed && !TodoStore.ShouldShowOnDesktop(completedTool), "complete_todo hides an unpinned todo as a UI rule");
    Check(!completedJson.TryGetProperty("pinned", out _) && !completedJson.TryGetProperty("Pinned", out _), "complete_todo describe still has no pin field");

    var migrateDir = Path.Combine(root, "migrate-tuck");
    Directory.CreateDirectory(migrateDir);
    File.WriteAllText(Path.Combine(migrateDir, "todos.json"), """{"Version":1,"Items":[{"Id":"td-done","Title":"旧的已完成","Completed":true,"Left":100,"Top":200},{"Id":"td-open","Title":"旧的未完成","Left":12,"Top":34},{"Id":"td-memo","Kind":"memo","Title":"旧备忘","Left":50,"Top":60}]}""");
    var migrated = new TodoStore(migrateDir, china, () => now);
    var oldDone = migrated.Find("td-done");
    var oldOpen = migrated.Find("td-open");
    var oldMemo = migrated.Find("td-memo");
    Check(!oldDone.Pinned && !oldDone.DismissedFromDesktop && !oldOpen.Pinned && !oldMemo.DismissedFromDesktop, "Legacy items load as unpinned and not dismissed");
    Check(!TodoStore.ShouldShowOnDesktop(oldDone) && oldDone.Left == 100 && oldDone.Top == 200, "Existing unpinned completed todos hide but keep their position");
    Check(TodoStore.ShouldShowOnDesktop(oldOpen) && oldOpen.Left == 12, "Existing incomplete todos stay on the desktop");
    Check(TodoStore.ShouldShowOnDesktop(oldMemo) && oldMemo.Left == 50, "Existing memos stay on the desktop");

    desk.SetPinned(pinnedNote.Id, true);
    Check(!TodoStore.ShouldShowOnDesktop(desk.Find(pinnedNote.Id), false), "Master switch hides even a pinned note");
    Check(!TodoStore.ShouldShowOnDesktop(oldOpen, false), "Master switch hides incomplete todos too");
    Check(TodoStore.ShouldShowOnDesktop(desk.Find(pinnedNote.Id), true), "Turning the master switch on restores a pinned completed todo");
    Check(!TodoStore.ShouldShowOnDesktop(oldDone, true), "Turning the master switch on still hides unpinned completed todos");
    Check(TodoStore.ShouldShowOnDesktop(oldOpen, true), "Turning the master switch on keeps incomplete todos visible");
    desk.SetDismissedFromDesktop(dismissedNote.Id, true);
    Check(!TodoStore.ShouldShowOnDesktop(desk.Find(dismissedNote.Id), true), "Turning the master switch on does not override a manual dismiss");

    var reopenedDesk = new TodoStore(deskDir, china, () => now);
    Check(reopenedDesk.Find(pinnedNote.Id).Pinned && reopenedDesk.Find(quietMemo.Id).DismissedFromDesktop, "Pin and dismiss survive restart");

    checks += TodoSnapChecks.Run();
    checks += TodoInboxChecks.Run();
    checks += TodoClickThroughChecks.Run();
    checks += TodoAppearanceChecks.Run();

    Console.WriteLine($"Todo store: {checks} checks passed.");
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}
