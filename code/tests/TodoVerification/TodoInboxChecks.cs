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

        checks += RunDockChecks();
        return checks;
    }

    private static int RunDockChecks()
    {
        int checks = 0;
        void Check(bool condition, string label) { if (!condition) throw new Exception("Todo inbox dock verification failed: " + label); checks++; }

        const double miniW = 118;
        const double miniH = 36;
        // 1920x1080 screen with a 40px taskbar at the bottom: work area is 1040 tall.
        var work = new CompanionTodoSnap.ScreenBox(0, 0, 1920, 1040);

        Check(TodoInboxDock.SnapThreshold <= 16, "Snap threshold does not swallow the default 16px margin");
        Check(TodoInboxDock.InferThreshold < 16, "Infer threshold stays below the default mini margin");
        Check(TodoInboxDock.TabWidth < miniW && TodoInboxDock.TabHeight <= miniH, "The docked tab is smaller than the mini bar");

        double defaultLeft = 1600;
        double defaultTop = work.Bottom - miniH - 16;
        Check(TodoInboxDock.InferEdge(defaultLeft, defaultTop, miniW, miniH, work) == TodoInboxDock.Edge.None,
            "A bar sitting at the default 16px margin is not docked after restart");

        var noSnap = TodoInboxDock.SnapOnRelease(defaultLeft, defaultTop, miniW, miniH, work);
        Check(noSnap.Edge == TodoInboxDock.Edge.None && noSnap.Left == defaultLeft && noSnap.Top == defaultTop,
            "Releasing at the default 16px margin does not dock or move the bar");

        Check(TodoInboxDock.InferEdge(work.Right - miniW, 400, miniW, miniH, work) == TodoInboxDock.Edge.Right, "Flush right infers right dock");
        Check(TodoInboxDock.InferEdge(work.Left, 400, miniW, miniH, work) == TodoInboxDock.Edge.Left, "Flush left infers left dock");
        Check(TodoInboxDock.InferEdge(200, work.Top, miniW, miniH, work) == TodoInboxDock.Edge.Top, "Flush top infers top dock");
        Check(TodoInboxDock.InferEdge(200, work.Bottom - miniH, miniW, miniH, work) == TodoInboxDock.Edge.Bottom, "Flush bottom infers bottom dock");
        Check(TodoInboxDock.InferEdge(work.Right - miniW - 7, 400, miniW, miniH, work) == TodoInboxDock.Edge.Right, "A 7px gap still infers as docked");
        Check(TodoInboxDock.InferEdge(work.Right - miniW - 9, 400, miniW, miniH, work) == TodoInboxDock.Edge.None, "A 9px gap is not docked after restart");

        var nearRight = TodoInboxDock.SnapOnRelease(work.Right - miniW - 12, 500, miniW, miniH, work);
        Check(nearRight.Edge == TodoInboxDock.Edge.Right && nearRight.Left == work.Right - miniW && nearRight.Top == 500,
            "Releasing 12px from the right edge docks flush to the work area");

        var nearBottom = TodoInboxDock.SnapOnRelease(300, work.Bottom - miniH - 10, miniW, miniH, work);
        Check(nearBottom.Edge == TodoInboxDock.Edge.Bottom && nearBottom.Top == work.Bottom - miniH,
            "Releasing near the work-area bottom docks there, not under the taskbar");

        // Old clamp allowed only 60px of the bar to remain on-screen.
        var clipped = TodoInboxDock.SnapOnRelease(work.Right - 60, 200, miniW, miniH, work);
        Check(clipped.Edge == TodoInboxDock.Edge.None, "A bar hanging 58px past the edge is too far to dock");
        Check(clipped.Left == work.Right - miniW && clipped.Top == 200, "A hanging bar is pulled fully inside the work area");
        Check(clipped.Left + miniW <= work.Right && clipped.Left >= work.Left, "The recovered bar is not clipped to 60px");

        var offScreen = TodoInboxDock.ClampInside(work.Right - 60, work.Bottom + 20, miniW, miniH, work);
        Check(offScreen.Left == work.Right - miniW && offScreen.Top == work.Bottom - miniH,
            "ClampInside keeps the whole mini bar in the work area, never under the taskbar");

        var rightTab = TodoInboxDock.TabBounds(TodoInboxDock.Edge.Right, work.Right - miniW, 480, miniW, miniH, work);
        Check(rightTab.Width == TodoInboxDock.TabWidth && rightTab.Height == TodoInboxDock.TabHeight, "Right tab uses the compact size");
        Check(rightTab.Right == work.Right && rightTab.Left == work.Right - TodoInboxDock.TabWidth, "Right tab sits flush on the work-area edge");
        Check(rightTab.Top == 480 && TodoInboxDock.IsFullyInside(rightTab, work), "Right tab stays fully visible inside the work area");

        var bottomTab = TodoInboxDock.TabBounds(TodoInboxDock.Edge.Bottom, 400, work.Bottom - miniH, miniW, miniH, work);
        Check(bottomTab.Bottom == work.Bottom && bottomTab.Bottom <= 1040, "Bottom tab sits on the work-area edge, not the taskbar");
        Check(TodoInboxDock.IsFullyInside(bottomTab, work), "Bottom tab is fully inside the work area");

        var leftTab = TodoInboxDock.TabBounds(TodoInboxDock.Edge.Left, work.Left, 300, miniW, miniH, work);
        Check(leftTab.Left == work.Left && leftTab.Width == TodoInboxDock.TabWidth, "Left tab sits flush on the left work-area edge");

        var topTab = TodoInboxDock.TabBounds(TodoInboxDock.Edge.Top, 400, work.Top, miniW, miniH, work);
        Check(topTab.Top == work.Top && topTab.Width == TodoInboxDock.TabWidth, "Top tab sits flush on the top work-area edge");

        var revealed = TodoInboxDock.MiniBounds(TodoInboxDock.Edge.Right, work.Right - miniW, 480, miniW, miniH, work);
        Check(revealed.Left == work.Right - miniW && revealed.Width == miniW && revealed.Right == work.Right,
            "Hovering a right-docked tab slides out the full mini bar inward");
        Check(TodoInboxDock.IsFullyInside(revealed, work), "The revealed mini bar is fully visible and not clipped");

        var freeMini = TodoInboxDock.MiniBounds(TodoInboxDock.Edge.None, defaultLeft, defaultTop, miniW, miniH, work);
        Check(freeMini.Left == defaultLeft && freeMini.Top == defaultTop && freeMini.Width == miniW,
            "An undocked mini bar keeps its free position");

        var rightOpen = TodoInboxDock.ExpandedBounds(
            TodoInboxDock.Edge.Right, work.Right - miniW, 500, miniW, miniH, 320, 200, work, false, false);
        Check(rightOpen.ExpandLeft && !rightOpen.ExpandUp, "A right-docked inbox opens inward to the left");
        Check(rightOpen.Bounds.Right == work.Right && rightOpen.Bounds.Left == work.Right - 320,
            "The expanded panel stays flush to the right work-area edge");
        Check(rightOpen.Bounds.Top == 500 && TodoInboxDock.IsFullyInside(rightOpen.Bounds, work),
            "The expanded panel stays inside the work area");

        var leftOpen = TodoInboxDock.ExpandedBounds(
            TodoInboxDock.Edge.Left, work.Left, 100, miniW, miniH, 320, 200, work, true, true);
        Check(!leftOpen.ExpandLeft && leftOpen.Bounds.Left == work.Left, "A left-docked inbox opens inward to the right");

        var topOpen = TodoInboxDock.ExpandedBounds(
            TodoInboxDock.Edge.Top, 200, work.Top, miniW, miniH, 320, 200, work, true, true);
        Check(!topOpen.ExpandUp && topOpen.Bounds.Top == work.Top, "A top-docked inbox opens downward, inward");

        var bottomOpen = TodoInboxDock.ExpandedBounds(
            TodoInboxDock.Edge.Bottom, 200, work.Bottom - miniH, miniW, miniH, 320, 400, work, true, false);
        Check(bottomOpen.ExpandUp && bottomOpen.Bounds.Bottom == work.Bottom,
            "A bottom-docked inbox opens upward and stays above the taskbar");
        Check(bottomOpen.Bounds.Top == work.Bottom - 400 && TodoInboxDock.IsFullyInside(bottomOpen.Bounds, work),
            "The bottom-expanded panel is fully inside the work area");

        var tall = TodoInboxDock.ExpandedBounds(
            TodoInboxDock.Edge.Bottom, 200, work.Bottom - miniH, miniW, miniH, 320, 2000, work, true, false);
        Check(tall.Bounds.Height == work.Height && tall.Bounds.Top == work.Top && tall.Bounds.Bottom == work.Bottom,
            "A panel taller than the work area is capped to the work area");

        var corner = TodoInboxDock.SnapOnRelease(work.Right - miniW + 8, work.Bottom - miniH + 8, miniW, miniH, work);
        Check(corner.Edge == TodoInboxDock.Edge.Right, "An equal corner snap prefers the horizontal edge");
        Check(corner.Left == work.Right - miniW, "The preferred horizontal snap is flush to the right edge");

        var savedRight = work.Right - miniW;
        var inferred = TodoInboxDock.InferEdge(savedRight, 400, miniW, miniH, work);
        Check(inferred == TodoInboxDock.Edge.Right, "A saved flush-right position infers right dock before first paint");
        Check(TodoInboxDock.ShowsCollapsedTab(inferred, expanded: false, hoverRevealed: false, pointerActive: false),
            "Restart first paint of a docked collapsed inbox is the compact tab, not the full mini bar");
        var firstTab = TodoInboxDock.TabBounds(inferred, savedRight, 400, miniW, miniH, work);
        Check(firstTab.Width == TodoInboxDock.TabWidth && firstTab.Height == TodoInboxDock.TabHeight,
            "The first-paint tab uses the compact 56x36 size, not a clipped mini bar");
        Check(!TodoInboxDock.ShowsCollapsedTab(TodoInboxDock.Edge.None, false, false, false),
            "Without a resolved docked edge the first paint is the full mini bar");
        Check(!TodoInboxDock.ShowsCollapsedTab(inferred, expanded: true, hoverRevealed: false, pointerActive: false),
            "An expanded docked inbox does not first-paint as a tab");

        var clickOutside = TodoInboxPointer.Complete(TodoInboxPointer.Begin(), toggleOnClick: true);
        Check(!clickOutside.Pointer.Active && !clickOutside.FinishDrag && clickOutside.ToggleClick,
            "A click released outside still ends the pointer so a docked tab can collapse later");
        var lostAfterMove = TodoInboxPointer.Complete(TodoInboxPointer.Move(TodoInboxPointer.Begin(), 20, 0), toggleOnClick: true);
        Check(!lostAfterMove.Pointer.Active && lostAfterMove.FinishDrag && !lostAfterMove.ToggleClick,
            "Releasing or losing capture after a move finishes the drag and clears the pointer");
        var idleEnd = TodoInboxPointer.Complete(default, toggleOnClick: true);
        Check(!idleEnd.Pointer.Active && !idleEnd.FinishDrag && !idleEnd.ToggleClick,
            "Complete is ignored when no drag is active");

        var stay = TodoInboxDock.AnchorAfterExpandedDrag(
            work.Right - 320, 200, 320, 200, expandLeft: true, expandUp: false, miniW, miniH, work);
        Check(stay.Edge == TodoInboxDock.Edge.Right && stay.Left == work.Right - miniW,
            "Releasing an expanded inbox still on its edge keeps it docked there");
        const double awayPanelLeft = 400;
        var away = TodoInboxDock.AnchorAfterExpandedDrag(
            awayPanelLeft, 200, 320, 200, expandLeft: true, expandUp: false, miniW, miniH, work);
        Check(away.Edge == TodoInboxDock.Edge.None,
            "Dragging an expanded docked inbox off the original edge clears the dock");
        Check(away.Left == awayPanelLeft + 320 - miniW && away.Top == 200,
            "The mini anchor stays at the release position, not the original edge");

        return checks;
    }
}
