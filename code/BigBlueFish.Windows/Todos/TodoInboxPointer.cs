using System;

namespace BigBlueFish.Todos;

// Pointer-drag bookkeeping for the glance inbox. Kept free of WPF so Fast tests can
// cover the reset that must happen when a drag ends; otherwise group fold and
// title-restore stay inert until the next press on a drag handle.
internal static class TodoInboxPointer
{
    public const double MoveThreshold = 3;

    public const string RestoreHiddenByMasterSwitchMessage =
        "请打开「显示待办便签」，打开后这条待办就会出现在桌面。";

    public readonly record struct Drag(bool Active, bool Moved);

    public static Drag Begin() => new(true, false);

    public static Drag Move(Drag drag, double deltaX, double deltaY)
    {
        if (!drag.Active) return drag;
        if (drag.Moved || Math.Abs(deltaX) >= MoveThreshold || Math.Abs(deltaY) >= MoveThreshold)
            return drag with { Moved = true };
        return drag;
    }

    public static Drag End(Drag drag) => new(false, false);

    public static bool WasMoved(Drag drag) => drag.Active && drag.Moved;

    public static bool WasClick(Drag drag) => drag.Active && !drag.Moved;

    public static bool IgnoreContentClick(bool dragMoved) => dragMoved;

    public readonly record struct DragEnd(bool FinishDrag, bool ToggleClick, Drag Pointer);

    // Mouse-up or lost capture must always End the pointer. A move finishes the
    // drag; an unmoved press may still toggle. Inactive input is a no-op so a
    // LostMouseCapture after ReleaseMouseCapture does not run twice.
    public static DragEnd Complete(Drag drag, bool toggleOnClick)
    {
        if (!drag.Active) return new(false, false, drag);
        return new(drag.Moved, !drag.Moved && toggleOnClick, End(drag));
    }
}
