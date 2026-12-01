using BigBlueFish.Todos;

internal static class TodoSnapChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string label) { if (!condition) throw new Exception("Todo snap verification failed: " + label); checks++; }

        var screen = new CompanionTodoSnap.ScreenBox(0, 0, 800, 400);
        var other = new CompanionTodoSnap.NoteBox(400, 80, 100, 80);
        const double w = 100, h = 80;

        // Threshold: 10 snaps inclusive, 11 does not.
        var edgeIn = CompanionTodoSnap.Snap(400 - 10, 200, w, h, new[] { other }, screen, false);
        Check(edgeIn.Left == 400 && edgeIn.Guides.Count == 1 && edgeIn.Guides[0].Vertical && edgeIn.Guides[0].Position == 400,
            "Distance 10 snaps left edges and draws a vertical guide");
        var edgeOut = CompanionTodoSnap.Snap(400 - 11, 200, w, h, new[] { other }, screen, false);
        Check(edgeOut.Left == 400 - 11 && edgeOut.Guides.Count == 0, "Distance 11 does not snap");

        // Axes are independent.
        var onlyX = CompanionTodoSnap.Snap(403, 200, w, h, new[] { other }, screen, false);
        Check(onlyX.Left == 400 && onlyX.Top == 200, "X snaps while Y stays put when only X is near");
        var onlyY = CompanionTodoSnap.Snap(200, 82, w, h, new[] { other }, screen, false);
        Check(onlyY.Left == 200 && onlyY.Top == 80, "Y snaps while X stays put when only Y is near");
        var both = CompanionTodoSnap.Snap(398, 85, w, h, new[] { other }, screen, false);
        Check(both.Left == 400 && both.Top == 80 && both.Guides.Count == 2, "Both axes can snap at once");

        // Nearest candidate wins on one axis.
        var leftNote = new CompanionTodoSnap.NoteBox(100, 80, 100, 80);
        var nearer = CompanionTodoSnap.Snap(108, 200, w, h, new[] { other, leftNote }, screen, false);
        Check(nearer.Left == 100, "Nearest edge on the same axis wins");

        // Tie: same distance, prefer edge over midline.
        // One target: left edge at 0 and midline origin at 10 are both 5px from rawLeft=5.
        var tieTarget = new CompanionTodoSnap.NoteBox(0, 0, 100, 40);
        var tie = CompanionTodoSnap.Snap(5, 300, 80, 40, new[] { tieTarget }, screen, false);
        Check(tie.Left == 0, "Equal distance prefers edge over midline");

        // Midline is used when it is the nearer option.
        var midOnly = CompanionTodoSnap.Snap(52, 200, w, h, new[] { other }, screen, false);
        // other MidX=450, midline origin=450-50=400... wait width 100, MidX=450, origin=400. raw=52 is far.
        // other MidX = 400+50=450, candidate left = 400. That's left-align too if width=100? other width=100, left-align is 400, midline is 450-50=400. Same!
        // Need a different width so midline != left edge.
        var midNote = new CompanionTodoSnap.NoteBox(400, 80, 120, 80); // MidX=460
        var midHit = CompanionTodoSnap.Snap(405, 200, 80, h, new[] { midNote }, screen, false);
        // left-align candidate=400 dist=5; midline candidate=460-40=420 dist=15>10; right-align=520-80=440; flush right=520; flush left=400-80=320
        Check(midHit.Left == 400, "Nearer left edge still wins over a farther midline");
        var midCloser = CompanionTodoSnap.Snap(418, 200, 80, h, new[] { midNote }, screen, false);
        // left edge dist=18>10, midline dist=2, should snap to 420
        Check(midCloser.Left == 420 && midCloser.Guides[0].Position == 460, "Nearer midline snaps when it is inside the threshold and closer than edges");

        // Work-area edges, but not the work-area midlines.
        var toRight = CompanionTodoSnap.Snap(800 - w - 6, 40, w, h, Array.Empty<CompanionTodoSnap.NoteBox>(), screen, false);
        Check(toRight.Left == 800 - w && toRight.Guides.Count == 1 && toRight.Guides[0].Position == 800, "Snaps to the work-area right edge");
        var toLeft = CompanionTodoSnap.Snap(7, 40, w, h, Array.Empty<CompanionTodoSnap.NoteBox>(), screen, false);
        Check(toLeft.Left == 0, "Snaps to the work-area left edge");
        var toTop = CompanionTodoSnap.Snap(200, 4, w, h, Array.Empty<CompanionTodoSnap.NoteBox>(), screen, false);
        Check(toTop.Top == 0, "Snaps to the work-area top edge");
        var toBottom = CompanionTodoSnap.Snap(200, 400 - h + 8, w, h, Array.Empty<CompanionTodoSnap.NoteBox>(), screen, false);
        Check(toBottom.Top == 400 - h, "Snaps to the work-area bottom edge");
        var nearCenter = CompanionTodoSnap.Snap(400 - 3, 200 - 3, w, h, Array.Empty<CompanionTodoSnap.NoteBox>(), screen, false);
        Check(nearCenter.Left == 400 - 3 && nearCenter.Top == 200 - 3 && nearCenter.Guides.Count == 0,
            "Work-area midlines are not snap targets");

        // Same-screen filter: a note whose center is on another screen is ignored.
        var otherScreen = new CompanionTodoSnap.NoteBox(900, 80, 100, 80);
        var same = CompanionTodoSnap.IsOnScreen(other, screen);
        var foreign = CompanionTodoSnap.IsOnScreen(otherScreen, screen);
        Check(same && !foreign, "IsOnScreen uses the note center and stays on one screen");
        var cross = CompanionTodoSnap.SnapOnScreen(403, 200, w, h, new[] { otherScreen }, screen, false);
        Check(cross.Left == 403 && cross.Guides.Count == 0, "Notes on another screen are not snap targets");

        // Alt disables snap and guides.
        var alt = CompanionTodoSnap.Snap(403, 82, w, h, new[] { other }, screen, true);
        Check(alt.Left == 403 && alt.Top == 82 && alt.Guides.Count == 0, "Holding Alt disables snap and guides");

        // Column placement: first note at the top-right inset.
        var tall = new CompanionTodoSnap.ScreenBox(0, 0, 800, 600);
        const double nw = 270, nh = 80;
        var first = CompanionTodoSnap.PlaceNote(nw, nh, tall, Array.Empty<CompanionTodoSnap.NoteBox>());
        Check(first.Left == 800 - nw - 12 && first.Top == 12, "First note sits at the right margin and top margin");

        var second = CompanionTodoSnap.PlaceNote(nw, nh, tall, new[] { new CompanionTodoSnap.NoteBox(first.Left, first.Top, nw, nh) });
        Check(second.Left == first.Left && second.Top == first.Top + nh + 12, "Second note shares the column left edge and keeps a 12px vertical gap");

        // A full column opens a new one to the left, left-aligned, 12px horizontal gap.
        var packed = new List<CompanionTodoSnap.NoteBox>();
        // Work area height 200: 12+80=92, next 104+80=184, next 196+80=276 overflows.
        var wrapScreen = new CompanionTodoSnap.ScreenBox(0, 0, 1200, 200);
        var a = CompanionTodoSnap.PlaceNote(nw, nh, wrapScreen, packed);
        packed.Add(new CompanionTodoSnap.NoteBox(a.Left, a.Top, nw, nh));
        var b = CompanionTodoSnap.PlaceNote(nw, nh, wrapScreen, packed);
        packed.Add(new CompanionTodoSnap.NoteBox(b.Left, b.Top, nw, nh));
        var c = CompanionTodoSnap.PlaceNote(nw, nh, wrapScreen, packed);
        Check(a.Left == 1200 - nw - 12 && b.Left == a.Left && c.Left == a.Left - (nw + 12),
            "A third note that would pass the work-area bottom opens a new column to the left");
        Check(c.Top == 12, "The new column starts at the top margin");

        // Prefer an existing right-hand column's left edge over the default inset.
        var existingCol = 500.0;
        var prefer = CompanionTodoSnap.PlaceNote(nw, nh, tall, new[] { new CompanionTodoSnap.NoteBox(existingCol, 12, nw, nh) });
        Check(prefer.Left == existingCol && prefer.Top == 12 + nh + 12, "New notes snap to an existing right-side column left edge");

        // Hidden / off-desktop items are not passed in, so they must not occupy slots.
        // If a completed item at the default first slot is omitted, the new note still takes the top-right.
        var compact = CompanionTodoSnap.PlaceNote(nw, nh, tall, Array.Empty<CompanionTodoSnap.NoteBox>());
        Check(compact.Left == first.Left && compact.Top == 12, "Placement only considers notes given as currently visible");

        // Overflow: when no column can fit another note, fall back to the top-right and allow overlap.
        var tiny = new CompanionTodoSnap.ScreenBox(0, 0, 800, 50);
        var overflow = CompanionTodoSnap.PlaceNote(nw, 80, tiny, Array.Empty<CompanionTodoSnap.NoteBox>());
        Check(overflow.Left == 800 - nw - 12 && overflow.Top == 12, "Overflow falls back to the top-right even if it overlaps");

        // Columns must not walk into the left task-notice reserve; after that they overflow to top-right.
        var reserved = new List<CompanionTodoSnap.NoteBox>();
        var noticeScreen = new CompanionTodoSnap.ScreenBox(0, 0, 800, 200);
        // One column on an 800-wide screen: first at 518, next would be 518-282=236 < 292 reserve, so overflow.
        var fillA = CompanionTodoSnap.PlaceNote(nw, 180, noticeScreen, reserved);
        reserved.Add(new CompanionTodoSnap.NoteBox(fillA.Left, fillA.Top, nw, 180));
        var fillB = CompanionTodoSnap.PlaceNote(nw, 180, noticeScreen, reserved);
        Check(fillA.Left == 800 - nw - 12 && fillB.Left == fillA.Left && fillB.Top == 12,
            "A new column that would enter the left notice area falls back to the top-right instead");

        // A note parked on the far left is not treated as the right-hand column.
        var stray = CompanionTodoSnap.PlaceNote(nw, nh, tall, new[] { new CompanionTodoSnap.NoteBox(40, 40, nw, nh) });
        Check(stray.Left == first.Left && stray.Top == 12, "Left-side notes do not define the right-hand column");

        // Desktop chrome: project stays visible when a todo is collapsed; due/source/body hide.
        var openTodo = CompanionTodoSnap.Chrome(false, false, true, true, true, true);
        Check(openTodo.ShowProject && openTodo.ShowDue && openTodo.ShowSource && openTodo.ShowBody && openTodo.ShowSubtasks,
            "Expanded todo shows project, due, source, body and subtasks");
        var folded = CompanionTodoSnap.Chrome(true, false, true, true, true, true);
        Check(folded.ShowProject && !folded.ShowDue && !folded.ShowSource && !folded.ShowBody && !folded.ShowSubtasks,
            "Collapsed todo keeps the project name and hides due, source, body and subtasks");
        var noProject = CompanionTodoSnap.Chrome(true, false, false, true, false, false);
        Check(!noProject.ShowProject, "A todo without a project does not reserve a project line");
        var memo = CompanionTodoSnap.Chrome(true, true, false, false, true, true);
        Check(!memo.ShowProject && !memo.ShowSource && !memo.ShowBody && !memo.ShowDue,
            "A collapsed memo does not show a project line; source and body stay with the details");

        var plainFallback = CompanionTodoSnap.FallbackHeight(18, false);
        var projectFallback = CompanionTodoSnap.FallbackHeight(18, true);
        Check(plainFallback >= CompanionTodoSnap.MinimumHeight && plainFallback > 1,
            "Fallback height is a realistic card minimum, not 1px");
        Check(projectFallback > plainFallback, "A project line increases the fallback height");

        // Refresh / "排回右侧" flow: master switch off means nothing is OnDesktop.
        // After ResetPositions clears Left/Top, no positions are written back.
        var hiddenAfterReset = new[]
        {
            new CompanionTodoSnap.LayoutItem("td-a", null, null, nw, nh, false),
            new CompanionTodoSnap.LayoutItem("td-b", null, null, nw, nh, false),
            new CompanionTodoSnap.LayoutItem("td-done", null, null, nw, nh, false)
        };
        var nonePlaced = CompanionTodoSnap.PlaceUnpositioned(hiddenAfterReset, tall);
        Check(nonePlaced.Count == 0, "Turning the master switch off and rearranging writes no positions");

        // Completed or dismissed notes stay empty; only currently visible notes are placed, in Items order.
        var mixedReset = new[]
        {
            new CompanionTodoSnap.LayoutItem("td-done", null, null, nw, nh, false),
            new CompanionTodoSnap.LayoutItem("td-open-1", null, null, nw, nh, true),
            new CompanionTodoSnap.LayoutItem("td-dismissed", null, null, nw, nh, false),
            new CompanionTodoSnap.LayoutItem("td-open-2", null, null, nw, nh, true)
        };
        var visiblePlaced = CompanionTodoSnap.PlaceUnpositioned(mixedReset, tall);
        Check(visiblePlaced.Count == 2 && visiblePlaced[0].Id == "td-open-1" && visiblePlaced[1].Id == "td-open-2",
            "Rearrange only assigns positions to notes that should currently appear on the desktop");
        Check(visiblePlaced[0].Left == 800 - nw - 12 && visiblePlaced[0].Top == 12, "First visible note after reset goes to the top-right");
        Check(visiblePlaced[1].Left == visiblePlaced[0].Left && visiblePlaced[1].Top == 12 + nh + 12,
            "Second visible note stacks in the same column with a 12px gap");

        // A new unpositioned note listed before an older note that already has a position
        // must still avoid the older note — occupancy is collected first, independent of order.
        double oldLeft = 800 - nw - 12, oldTop = 12;
        var newBeforeOld = new[]
        {
            new CompanionTodoSnap.LayoutItem("td-new", null, null, nw, nh, true),
            new CompanionTodoSnap.LayoutItem("td-old", oldLeft, oldTop, nw, nh, true)
        };
        var avoided = CompanionTodoSnap.PlaceUnpositioned(newBeforeOld, tall);
        Check(avoided.Count == 1 && avoided[0].Id == "td-new", "Only the unpositioned note is newly placed");
        Check(avoided[0].Left == oldLeft && avoided[0].Top == oldTop + nh + 12,
            "A new note earlier in Items still avoids an already-positioned note later in the list");
        var newBox = new CompanionTodoSnap.NoteBox(avoided[0].Left, avoided[0].Top, nw, nh);
        var oldBox = new CompanionTodoSnap.NoteBox(oldLeft, oldTop, nw, nh);
        Check(newBox.Bottom <= oldBox.Top || newBox.Top >= oldBox.Bottom || newBox.Right <= oldBox.Left || newBox.Left >= oldBox.Right,
            "The new note does not overlap the already-positioned older note");

        var oldBeforeNew = new[]
        {
            new CompanionTodoSnap.LayoutItem("td-old", oldLeft, oldTop, nw, nh, true),
            new CompanionTodoSnap.LayoutItem("td-new", null, null, nw, nh, true)
        };
        var avoidedSame = CompanionTodoSnap.PlaceUnpositioned(oldBeforeNew, tall);
        Check(avoidedSame.Single().Left == avoided[0].Left && avoidedSame.Single().Top == avoided[0].Top,
            "Avoidance does not depend on whether the existing note is listed first or last");

        return checks;
    }
}
