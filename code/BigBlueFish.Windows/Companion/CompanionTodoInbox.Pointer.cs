using BigBlueFish.Todos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace BigBlueFish.Windows;

internal sealed partial class CompanionTodoInbox
{
    private bool dragToggleOnClick;

    private void HookDrag(UIElement target, bool toggleOnClick)
    {
        target.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && WalksToButtonOrBox(source, target))
                return;
            if (!TryCursorLogical(out var x, out var y)) return;
            dragToggleOnClick = toggleOnClick;
            pointer = TodoInboxPointer.Begin();
            // Revealing the mini bar replaces Content, so the pressed element may
            // already be off the tree. Capture the window, which stays attached.
            if (!expanded && dockedEdge != TodoInboxDock.Edge.None)
                RevealDockedMiniForDrag();
            if (!TryCursorLogical(out x, out y)) return;
            dragOffsetX = x - Left;
            dragOffsetY = y - Top;
            CaptureMouse();
            e.Handled = true;
        };
    }

    private void OnDragMouseMove()
    {
        if (!pointer.Active) return;
        if (!TryCursorLogical(out var x, out var y)) return;
        double left = x - dragOffsetX;
        double top = y - dragOffsetY;
        var next = TodoInboxPointer.Move(pointer, left - Left, top - Top);
        if (!next.Moved) return;
        pointer = next;
        Left = left;
        Top = top;
    }

    private void OnDragMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!pointer.Active) return;
        CompletePointer(toggleIfClick: true);
        e.Handled = true;
    }

    private void CompletePointer(bool toggleIfClick)
    {
        if (!pointer.Active) return;
        var end = TodoInboxPointer.Complete(pointer, toggleIfClick && dragToggleOnClick);
        pointer = end.Pointer;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (end.FinishDrag)
        {
            FinishDrag();
            savePreferences();
        }
        else if (end.ToggleClick)
        {
            if (expanded) Collapse();
            else Expand();
        }
    }

    private static bool WalksToButtonOrBox(DependencyObject source, UIElement root)
    {
        for (DependencyObject? current = source; current != null && current != root; current = VisualTreeHelper.GetParent(current))
            if (current is Button or CheckBox) return true;
        return false;
    }

}
