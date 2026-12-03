using System;

namespace BigBlueFish.Todos;

// Work-area edge docking for the glance inbox. Pure math so Fast tests can cover
// snap, tab placement, hover reveal, and inward expand without opening a window.
internal static class TodoInboxDock
{
    public enum Edge { None, Left, Right, Top, Bottom }

    // Drag-release distance: closer than this docks and is pulled flush.
    // Kept at the default mini margin so a bar sitting at that margin (including
    // the first placement) does not dock unless it is moved nearer the edge.
    public const double SnapThreshold = 16;
    // After restart, only a near-flush position counts as docked. This stays
    // below the default mini margin (16) so the first placement is not docked.
    public const double InferThreshold = 8;
    public const double TabWidth = 56;
    public const double TabHeight = 36;
    public const int SlideMs = 160;
    public const int HoverHideDelayMs = 240;

    public readonly record struct Box(double Left, double Top, double Width, double Height)
    {
        public double Right => Left + Width;
        public double Bottom => Top + Height;
    }

    public static Edge InferEdge(
        double left, double top, double miniWidth, double miniHeight,
        CompanionTodoSnap.ScreenBox work) =>
        ClosestEdge(left, top, miniWidth, miniHeight, work, InferThreshold, inclusive: true);

    public static (Edge Edge, double Left, double Top) SnapOnRelease(
        double left, double top, double miniWidth, double miniHeight,
        CompanionTodoSnap.ScreenBox work)
    {
        var edge = ClosestEdge(left, top, miniWidth, miniHeight, work, SnapThreshold, inclusive: false);
        if (edge == Edge.None)
        {
            var free = ClampInside(left, top, miniWidth, miniHeight, work);
            return (Edge.None, free.Left, free.Top);
        }
        var docked = DockedMiniAnchor(edge, left, top, miniWidth, miniHeight, work);
        return (edge, docked.Left, docked.Top);
    }

    public static (double Left, double Top) DockedMiniAnchor(
        Edge edge, double left, double top, double miniWidth, double miniHeight,
        CompanionTodoSnap.ScreenBox work)
    {
        var clamped = ClampInside(left, top, miniWidth, miniHeight, work);
        left = clamped.Left;
        top = clamped.Top;
        switch (edge)
        {
            case Edge.Left: left = work.Left; break;
            case Edge.Right: left = work.Right - miniWidth; break;
            case Edge.Top: top = work.Top; break;
            case Edge.Bottom: top = work.Bottom - miniHeight; break;
        }
        if (edge is Edge.Left or Edge.Right)
            top = ClampAxis(top, work.Top, work.Bottom - miniHeight);
        else if (edge is Edge.Top or Edge.Bottom)
            left = ClampAxis(left, work.Left, work.Right - miniWidth);
        return (left, top);
    }

    public static Box TabBounds(
        Edge edge, double miniLeft, double miniTop, double miniWidth, double miniHeight,
        CompanionTodoSnap.ScreenBox work)
    {
        var mini = edge == Edge.None
            ? ClampInside(miniLeft, miniTop, miniWidth, miniHeight, work)
            : DockedMiniAnchor(edge, miniLeft, miniTop, miniWidth, miniHeight, work);
        return edge switch
        {
            Edge.Left => new Box(work.Left, mini.Top, TabWidth, TabHeight),
            Edge.Right => new Box(work.Right - TabWidth, mini.Top, TabWidth, TabHeight),
            Edge.Top => new Box(mini.Left, work.Top, TabWidth, TabHeight),
            Edge.Bottom => new Box(mini.Left, work.Bottom - TabHeight, TabWidth, TabHeight),
            _ => new Box(mini.Left, mini.Top, miniWidth, miniHeight)
        };
    }

    public static Box MiniBounds(
        Edge edge, double miniLeft, double miniTop, double miniWidth, double miniHeight,
        CompanionTodoSnap.ScreenBox work)
    {
        if (edge == Edge.None)
        {
            var free = ClampInside(miniLeft, miniTop, miniWidth, miniHeight, work);
            return new Box(free.Left, free.Top, miniWidth, miniHeight);
        }
        var docked = DockedMiniAnchor(edge, miniLeft, miniTop, miniWidth, miniHeight, work);
        return new Box(docked.Left, docked.Top, miniWidth, miniHeight);
    }

    public static (Box Bounds, bool ExpandLeft, bool ExpandUp) ExpandedBounds(
        Edge edge,
        double miniLeft, double miniTop, double miniWidth, double miniHeight,
        double width, double height,
        CompanionTodoSnap.ScreenBox work,
        bool preferExpandLeft, bool preferExpandUp)
    {
        bool expandLeft = edge switch
        {
            Edge.Left => false,
            Edge.Right => true,
            _ => preferExpandLeft
        };
        bool expandUp = edge switch
        {
            Edge.Top => false,
            Edge.Bottom => true,
            _ => preferExpandUp
        };

        width = Math.Min(width, Math.Max(1, work.Width));
        height = Math.Min(height, Math.Max(1, work.Height));

        var mini = edge == Edge.None
            ? ClampInside(miniLeft, miniTop, miniWidth, miniHeight, work)
            : DockedMiniAnchor(edge, miniLeft, miniTop, miniWidth, miniHeight, work);

        double left = expandLeft ? mini.Left + miniWidth - width : mini.Left;
        double top = expandUp ? mini.Top + miniHeight - height : mini.Top;
        var placed = ClampInside(left, top, width, height, work);
        left = placed.Left;
        top = placed.Top;

        if (edge == Edge.Left && width <= work.Width) left = work.Left;
        if (edge == Edge.Right && width <= work.Width) left = work.Right - width;
        if (edge == Edge.Top && height <= work.Height) top = work.Top;
        if (edge == Edge.Bottom && height <= work.Height) top = work.Bottom - height;

        return (new Box(left, top, width, height), expandLeft, expandUp);
    }

    public static (double Left, double Top) ClampInside(
        double left, double top, double width, double height,
        CompanionTodoSnap.ScreenBox work)
    {
        left = ClampAxis(left, work.Left, work.Right - width);
        top = ClampAxis(top, work.Top, work.Bottom - height);
        return (left, top);
    }

    public static bool IsFullyInside(Box box, CompanionTodoSnap.ScreenBox work, double epsilon = 0.01) =>
        box.Left + epsilon >= work.Left
        && box.Top + epsilon >= work.Top
        && box.Right <= work.Right + epsilon
        && box.Bottom <= work.Bottom + epsilon;

    // First paint and hover collapse use the same rule: a docked, collapsed, idle inbox
    // is the compact tab. Callers must resolve the edge before the first Render.
    public static bool ShowsCollapsedTab(
        Edge edge, bool expanded, bool hoverRevealed, bool pointerActive) =>
        !expanded && edge != Edge.None && !hoverRevealed && !pointerActive;

    // Expanded drag release: derive the mini anchor from the panel at the drop
    // point, then snap. The previous docked edge is ignored so dragging off the
    // original edge leaves the anchor at the release position.
    public static (Edge Edge, double Left, double Top) AnchorAfterExpandedDrag(
        double expandedLeft, double expandedTop, double expandedWidth, double expandedHeight,
        bool expandLeft, bool expandUp,
        double miniWidth, double miniHeight,
        CompanionTodoSnap.ScreenBox work)
    {
        double left = expandLeft ? expandedLeft + expandedWidth - miniWidth : expandedLeft;
        double top = expandUp ? expandedTop + expandedHeight - miniHeight : expandedTop;
        return SnapOnRelease(left, top, miniWidth, miniHeight, work);
    }

    private static double ClampAxis(double value, double min, double max) =>
        Math.Clamp(value, min, Math.Max(min, max));

    private static Edge ClosestEdge(
        double left, double top, double miniWidth, double miniHeight,
        CompanionTodoSnap.ScreenBox work, double threshold, bool inclusive)
    {
        double dLeft = Math.Abs(left - work.Left);
        double dRight = Math.Abs(left + miniWidth - work.Right);
        double dTop = Math.Abs(top - work.Top);
        double dBottom = Math.Abs(top + miniHeight - work.Bottom);

        Edge edge = Edge.None;
        double best = double.PositiveInfinity;

        void Consider(Edge candidate, double distance)
        {
            bool close = inclusive ? distance <= threshold : distance < threshold;
            if (!close) return;
            bool horizontal = candidate is Edge.Left or Edge.Right;
            bool bestHorizontal = edge is Edge.Left or Edge.Right;
            if (edge == Edge.None
                || distance < best
                || (distance == best && horizontal && !bestHorizontal))
            {
                edge = candidate;
                best = distance;
            }
        }

        Consider(Edge.Left, dLeft);
        Consider(Edge.Right, dRight);
        Consider(Edge.Top, dTop);
        Consider(Edge.Bottom, dBottom);
        return edge;
    }
}
