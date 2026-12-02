using BigBlueFish.Todos;

internal static class TodoInboxChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string label) { if (!condition) throw new Exception("Todo inbox verification failed: " + label); checks++; }

        var root = Path.Combine(Path.GetTempPath(), "bigbluefish-todo-inbox-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var china = TimeZoneInfo.CreateCustomTimeZone("Inbox+8", TimeSpan.FromHours(8), "Inbox+8", "Inbox+8");
            var now = new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
            var store = new TodoStore(root, china, () => now);

            Check(TodoStore.CountTuckedOpenTodos(store.Items) == 0, "Empty store has a zero inbox count");
            Check(TodoStore.GroupTuckedOpenTodos(store.Items).Count == 0, "Empty store has no inbox groups");

            var deskTodo = store.AddTodo("还在桌面上");
            var folded = store.AddTodo("只是折起来");
            store.SetCollapsed(folded.Id, true);
            var memo = store.AddMemo("收起的备忘", "正文", "聊天", false);
            var done = store.AddTodo("勾完未收起");
            store.SetCompleted(done.Id, true);
            Check(!TodoStore.IsTuckedOpenTodo(store.Find(deskTodo.Id)), "An open desktop todo is not in the inbox");
            Check(!TodoStore.IsTuckedOpenTodo(store.Find(folded.Id)), "A collapsed but still-desktop todo is not in the inbox");
            Check(memo.DismissedFromDesktop && !TodoStore.IsTuckedOpenTodo(memo), "A dismissed memo is not in the inbox");
            Check(!done.DismissedFromDesktop && !TodoStore.IsTuckedOpenTodo(store.Find(done.Id)), "Completing does not write a dismiss mark or enter the inbox");
            Check(TodoStore.CountTuckedOpenTodos(store.Items) == 0, "None of the desktop, folded, memo, or completed items count");

            var alphaOne = store.AddTodo("写方案", "Alpha");
            var alphaTwo = store.AddTodo("补测试", "Alpha", ["跑 Fast", "看日志"]);
            var zeta = store.AddTodo("发邮件", "Zeta");
            var otherA = store.AddTodo("买菜");
            var otherB = store.AddTodo("  取快递  ", "   ");
            foreach (var id in new[] { alphaOne.Id, alphaTwo.Id, zeta.Id, otherA.Id, otherB.Id })
                store.SetDismissedFromDesktop(id, true);

            Check(TodoStore.IsTuckedOpenTodo(store.Find(alphaOne.Id)), "A dismissed open todo is in the inbox");
            Check(TodoStore.CountTuckedOpenTodos(store.Items) == 5, "N counts tucked open todos, not subtasks");
            Check(alphaTwo.Subtasks.Count == 2, "Subtasks exist but do not inflate the inbox count");

            var groups = TodoStore.GroupTuckedOpenTodos(store.Items);
            Check(groups.Count == 3, "Named projects plus 其他 form three groups");
            Check(groups[0].Name == "Alpha" && !groups[0].IsOther && groups[0].Items.Count == 2, "Alpha is a named group of two");
            Check(groups[0].Items[0].Id == alphaOne.Id && groups[0].Items[1].Id == alphaTwo.Id, "Items inside a group keep store order");
            Check(groups[1].Name == "Zeta" && groups[1].Items[0].Id == zeta.Id, "Named groups sort by project name");
            Check(groups[2].Name == TodoStore.OtherInboxGroupName && groups[2].IsOther && groups[2].Items.Count == 2, "Untitled and whitespace projects go to 其他, last");
            Check(groups[2].Items[0].Id == otherA.Id && groups[2].Items[1].Id == otherB.Id, "其他 keeps store order");

            var pinnedAfterDismiss = store.AddTodo("先收起再钉住", "Alpha");
            store.SetDismissedFromDesktop(pinnedAfterDismiss.Id, true);
            store.SetPinned(pinnedAfterDismiss.Id, true);
            var both = store.Find(pinnedAfterDismiss.Id);
            Check(both.Pinned && both.DismissedFromDesktop, "Pinning does not clear a previous dismiss mark");
            Check(!TodoStore.IsTuckedOpenTodo(both), "A pinned item is not in the inbox even with a dismiss mark");
            Check(TodoStore.CountTuckedOpenTodos(store.Items) == 5, "Pinning a tucked item drops it from N");
            Check(TodoStore.GroupTuckedOpenTodos(store.Items)[0].Items.Count == 2, "The pinned item leaves the Alpha group");
            store.SetPinned(pinnedAfterDismiss.Id, false);
            Check(TodoStore.IsTuckedOpenTodo(store.Find(pinnedAfterDismiss.Id)), "Unpinning a still-dismissed todo returns it to the inbox");
            Check(TodoStore.CountTuckedOpenTodos(store.Items) == 6, "N increases again after unpinning");

            var doneTucked = store.AddTodo("收起后勾完");
            store.SetDismissedFromDesktop(doneTucked.Id, true);
            store.SetCompleted(doneTucked.Id, true);
            Check(!TodoStore.IsTuckedOpenTodo(store.Find(doneTucked.Id)), "A completed tucked todo is outside v1 membership");

            var restore = store.AddTodo("贴回", "Zeta");
            store.SetPosition(restore.Id, 410, 90);
            store.SetDismissedFromDesktop(restore.Id, true);
            Check(TodoStore.IsTuckedOpenTodo(store.Find(restore.Id)), "Item is in the inbox before restore");
            store.SetDismissedFromDesktop(restore.Id, false);
            var restored = store.Find(restore.Id);
            Check(!restored.DismissedFromDesktop, "Restore only clears the dismiss mark");
            Check(restored.Left == 410 && restored.Top == 90, "Restore keeps the remembered position");
            Check(TodoStore.ShouldShowOnDesktop(restored, true), "With the master switch on, restore puts the note back on the desktop");
            Check(!TodoStore.ShouldShowOnDesktop(restored, false), "With the master switch off, clearing dismiss does not show the note");
            Check(!TodoStore.IsTuckedOpenTodo(restored), "After clearing dismiss the item leaves the inbox");

            // Repeat restore while the switch is off: flag is still cleared, visibility stays off.
            store.SetDismissedFromDesktop(restore.Id, true);
            store.SetDismissedFromDesktop(restore.Id, false);
            Check(!store.Find(restore.Id).DismissedFromDesktop, "Restore still clears dismiss when the master switch is off");
            Check(!TodoStore.ShouldShowOnDesktop(store.Find(restore.Id), false), "Restore must not bypass the master switch");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        var idle = default(TodoInboxPointer.Drag);
        Check(!idle.Active && !idle.Moved && !TodoInboxPointer.IgnoreContentClick(idle.Moved), "A fresh pointer ignores nothing");
        Check(TodoInboxPointer.Move(idle, 10, 10) == idle, "Move is ignored before Begin");
        Check(!TodoInboxPointer.WasMoved(idle) && !TodoInboxPointer.WasClick(idle), "Inactive pointer is neither a click nor a drag");

        var drag = TodoInboxPointer.Begin();
        Check(drag.Active && !drag.Moved && TodoInboxPointer.WasClick(drag), "Begin starts an unmoved click");
        Check(!TodoInboxPointer.IgnoreContentClick(drag.Moved), "A press without movement still allows group fold and title restore");
        drag = TodoInboxPointer.Move(drag, 2, 2);
        Check(!drag.Moved && TodoInboxPointer.WasClick(drag), "Movement under the threshold is still a click");
        drag = TodoInboxPointer.Move(drag, 3, 0);
        Check(drag.Moved && TodoInboxPointer.WasMoved(drag) && !TodoInboxPointer.WasClick(drag), "Distance 3 counts as a drag");
        Check(TodoInboxPointer.IgnoreContentClick(drag.Moved), "After a drag, group fold and title restore stay inert until End");
        var ended = TodoInboxPointer.End(drag);
        Check(!ended.Active && !ended.Moved, "End clears both Active and Moved");
        Check(!TodoInboxPointer.IgnoreContentClick(ended.Moved), "After End, group fold and title restore work again");
        Check(TodoInboxPointer.Move(ended, 8, 0) == ended, "Move after End does not revive the drag");

        Check(TodoInboxPointer.RestoreHiddenByMasterSwitchMessage.Contains("显示待办便签"), "Prompt still names the master switch");
        Check(TodoInboxPointer.RestoreHiddenByMasterSwitchMessage.Contains("就会出现在桌面"), "Prompt says the item appears after the switch is turned on");
        Check(!TodoInboxPointer.RestoreHiddenByMasterSwitchMessage.Contains("再把这条待办贴回"), "Prompt does not ask the user to paste again");

        return checks;
    }
}
