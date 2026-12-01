using System;
using System.Collections.Generic;
using System.Linq;

namespace BigBlueFish.Todos;

// Pure snap and column-placement math, kept free of WPF so Fast tests can run it without a window.
internal static class CompanionTodoSnap
{
    public const double Threshold = 10;
    public const double Gap = 12;
    public const double Margin = 12;
    // Task-notice overlay sits at work-area left + 16 and is 276 wide (260 card + 16 chrome).
    public const double NoticeLeftReserve = 292;
    // Card margin 8*2 and vertical padding 11+12; used when a hidden window has no reliable ActualHeight.
    public const double CardMarginY = 16;
    public const double CardPaddingY = 23;
    public const double MinimumHeight = 48;
    private const double ColumnAlignEpsilon = 1;

    public readonly record struct NoteBox(double Left, double Top, double Width, double Height)
    {
        public double Right => Left + Width;
        public double Bottom => Top + Height;
        public double MidX => Left + Width / 2;
        public double MidY => Top + Height / 2;
    }

    public readonly record struct ScreenBox(double Left, double Top, double Width, double Height)
    {
        public double Right => Left + Width;
        public double Bottom => Top + Height;
    }

    public readonly record struct SnapGuide(bool Vertical, double Position);

    public readonly record struct SnapResult(double Left, double Top, IReadOnlyList<SnapGuide> Guides);

    public readonly record struct DesktopChrome(
        bool ShowProject, bool ShowDue, bool ShowSource, bool ShowBody, bool ShowSubtasks);

    public static DesktopChrome Chrome(bool collapsed, bool isMemo, bool hasProject, bool hasDue, bool hasSource, bool hasBody)
    {
        bool expanded = !collapsed;
        return new DesktopChrome(
            ShowProject: !isMemo && hasProject,
            ShowDue: expanded && hasDue,
            ShowSource: expanded && hasSource,
            ShowBody: expanded && hasBody,
            ShowSubtasks: expanded);
    }

    public static bool IsOnScreen(NoteBox note, ScreenBox screen)
    {
        double x = note.MidX, y = note.MidY;
        return x >= screen.Left && x < screen.Right && y >= screen.Top && y < screen.Bottom;
    }

    public static SnapResult Snap(
        double left, double top, double width, double height,
        IReadOnlyList<NoteBox> sameScreenTargets,
        ScreenBox workArea,
        bool disableSnap)
    {
        if (disableSnap || width <= 0 || height <= 0)
            return new SnapResult(left, top, Array.Empty<SnapGuide>());

        var guides = new List<SnapGuide>(2);
        double snappedLeft = left;
        double snappedTop = top;

        if (TryBestAxis(left, width, true, sameScreenTargets, workArea, out var x))
        {
            snappedLeft = x.Position;
            guides.Add(new SnapGuide(true, x.Guide));
        }
        if (TryBestAxis(top, height, false, sameScreenTargets, workArea, out var y))
        {
            snappedTop = y.Position;
            guides.Add(new SnapGuide(false, y.Guide));
        }
        return new SnapResult(snappedLeft, snappedTop, guides);
    }

    public static SnapResult SnapOnScreen(
        double left, double top, double width, double height,
        IReadOnlyList<NoteBox> visibleNotes,
        ScreenBox workArea,
        bool disableSnap)
    {
        var targets = visibleNotes.Where(n => IsOnScreen(n, workArea)).ToList();
        return Snap(left, top, width, height, targets, workArea, disableSnap);
    }

    public static (double Left, double Top) PlaceNote(double width, double height, ScreenBox workArea, IReadOnlyList<NoteBox> visibleNotes)
    {
        if (width <= 0) width = 1;
        if (height < MinimumHeight) height = MinimumHeight;

        double defaultLeft = workArea.Right - width - Margin;
        double topStart = workArea.Top + Margin;
        double firstColLeft = FindExistingRightColumnLeft(visibleNotes, workArea, width) ?? defaultLeft;
        double noticeRight = workArea.Left + NoticeLeftReserve;
        double columnStep = width + Gap;

        for (int col = 0; ; col++)
        {
            double colLeft = firstColLeft - col * columnStep;
            if (colLeft < workArea.Left + Margin) break;
            if (col > 0 && colLeft < noticeRight) break;
            if (TryPlaceInColumn(colLeft, width, height, topStart, workArea.Bottom, visibleNotes, out double top))
                return (colLeft, top);
        }
        return (defaultLeft, topStart);
    }


    public readonly record struct LayoutItem(string Id, double? Left, double? Top, double Width, double Height, bool OnDesktop);

    public readonly record struct Placement(string Id, double Left, double Top);

    public static bool HasPosition(double? left, double? top) =>
        left is double l && top is double t && double.IsFinite(l) && double.IsFinite(t);

    public static double FallbackHeight(double fontSize, bool hasProject)
    {
        fontSize = Math.Clamp(fontSize, 12, 32);
        double height = CardMarginY + CardPaddingY + fontSize * 1.4;
        if (hasProject) height += fontSize * 0.8 + 3;
        return Math.Max(MinimumHeight, height);
    }

    // Two-pass placement used by refresh and "排回右侧": keep existing on-desktop positions as
    // obstacles first, then place only currently visible notes that still have no position.
    // Notes with OnDesktop=false are never assigned a position, regardless of list order.
    public static IReadOnlyList<Placement> PlaceUnpositioned(IReadOnlyList<LayoutItem> itemsInOrder, ScreenBox workArea)
    {
        var occupancy = new List<NoteBox>();
        foreach (var item in itemsInOrder)
        {
            if (!item.OnDesktop || !HasPosition(item.Left, item.Top)) continue;
            occupancy.Add(new NoteBox(item.Left!.Value, item.Top!.Value, item.Width, item.Height));
        }

        var placed = new List<Placement>();
        foreach (var item in itemsInOrder)
        {
            if (!item.OnDesktop || HasPosition(item.Left, item.Top)) continue;
            var pos = PlaceNote(item.Width, item.Height, workArea, occupancy);
            occupancy.Add(new NoteBox(pos.Left, pos.Top, Math.Max(item.Width, 1), Math.Max(item.Height, MinimumHeight)));
            placed.Add(new Placement(item.Id, pos.Left, pos.Top));
        }
        return placed;
    }

    public static double? FindExistingRightColumnLeft(IReadOnlyList<NoteBox> visibleNotes, ScreenBox workArea, double width)
    {
        double defaultLeft = workArea.Right - width - Margin;
        double minLeft = defaultLeft - (width + Gap);
        var rightSide = visibleNotes.Where(n => n.Left >= minLeft && n.Left <= workArea.Right - Margin + ColumnAlignEpsilon).ToList();
        if (rightSide.Count == 0) return null;
        double maxLeft = rightSide.Max(n => n.Left);
        return rightSide.Where(n => Math.Abs(n.Left - maxLeft) <= ColumnAlignEpsilon).Max(n => n.Left);
    }

    private enum SnapKind { Edge, Midline }

    private readonly record struct AxisPick(double Position, double Guide, double Distance, SnapKind Kind);

    private static bool TryBestAxis(
        double origin, double size, bool horizontal,
        IReadOnlyList<NoteBox> targets, ScreenBox workArea, out AxisPick best)
    {
        best = default;
        AxisPick? current = null;

        void Consider(double candidateOrigin, double guide, SnapKind kind)
        {
            double distance = Math.Abs(candidateOrigin - origin);
            if (distance > Threshold) return;
            var pick = new AxisPick(candidateOrigin, guide, distance, kind);
            if (current is not AxisPick existing
                || pick.Distance < existing.Distance
                || (pick.Distance == existing.Distance && pick.Kind == SnapKind.Edge && existing.Kind == SnapKind.Midline))
                current = pick;
        }

        foreach (var target in targets)
        {
            if (horizontal)
            {
                Consider(target.Left, target.Left, SnapKind.Edge);
                Consider(target.Right - size, target.Right, SnapKind.Edge);
                Consider(target.Right, target.Right, SnapKind.Edge);
                Consider(target.Left - size, target.Left, SnapKind.Edge);
                Consider(target.MidX - size / 2, target.MidX, SnapKind.Midline);
            }
            else
            {
                Consider(target.Top, target.Top, SnapKind.Edge);
                Consider(target.Bottom - size, target.Bottom, SnapKind.Edge);
                Consider(target.Bottom, target.Bottom, SnapKind.Edge);
                Consider(target.Top - size, target.Top, SnapKind.Edge);
                Consider(target.MidY - size / 2, target.MidY, SnapKind.Midline);
            }
        }

        if (horizontal)
        {
            Consider(workArea.Left, workArea.Left, SnapKind.Edge);
            Consider(workArea.Right - size, workArea.Right, SnapKind.Edge);
        }
        else
        {
            Consider(workArea.Top, workArea.Top, SnapKind.Edge);
            Consider(workArea.Bottom - size, workArea.Bottom, SnapKind.Edge);
        }

        if (current is not AxisPick chosen) return false;
        best = chosen;
        return true;
    }

    private static bool TryPlaceInColumn(
        double colLeft, double width, double height, double topStart, double areaBottom,
        IReadOnlyList<NoteBox> visibleNotes, out double top)
    {
        top = topStart;
        double colRight = colLeft + width;
        var obstacles = visibleNotes
            .Where(n => n.Left < colRight && n.Right > colLeft)
            .OrderBy(n => n.Top)
            .ToList();

        double y = topStart;
        foreach (var block in obstacles)
        {
            if (y + height + Gap <= block.Top && y + height <= areaBottom)
            {
                top = y;
                return true;
            }
            y = Math.Max(y, block.Bottom + Gap);
        }
        if (y + height <= areaBottom)
        {
            top = y;
            return true;
        }
        return false;
    }
}
