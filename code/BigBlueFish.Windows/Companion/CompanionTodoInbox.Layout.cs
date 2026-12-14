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
    private void ApplyBounds(bool firstShow)
    {
        StopDockAnimation();
        MeasureInboxSize(out var width, out var height);
        var work = WorkBoxForBounds();
        if (!CompanionTodoSnap.HasPosition(preferences.TodoInboxLeft, preferences.TodoInboxTop))
        {
            work = ToScreenBox(primaryWorkArea());
            var placed = DefaultMiniPosition(work, visibleNotes(), CompanionTodoNote.BaseWidth);
            preferences.TodoInboxLeft = placed.Left;
            preferences.TodoInboxTop = placed.Top;
            dockedEdge = TodoInboxDock.Edge.None;
        }
        else
        {
            RefreshDockedEdge(work);
        }

        ChooseExpandDirection(work, width, height);
        TodoInboxDock.Box box;
        if (expanded)
        {
            var result = TodoInboxDock.ExpandedBounds(
                dockedEdge,
                preferences.TodoInboxLeft!.Value, preferences.TodoInboxTop!.Value,
                MiniWidth, MiniHeight, width, height, work, expandLeft, expandUp);
            box = result.Bounds;
            expandLeft = result.ExpandLeft;
            expandUp = result.ExpandUp;
        }
        else if (ShowsDockTab())
        {
            box = TodoInboxDock.TabBounds(
                dockedEdge, preferences.TodoInboxLeft!.Value, preferences.TodoInboxTop!.Value,
                MiniWidth, MiniHeight, work);
        }
        else
        {
            box = TodoInboxDock.MiniBounds(
                dockedEdge, preferences.TodoInboxLeft!.Value, preferences.TodoInboxTop!.Value,
                MiniWidth, MiniHeight, work);
        }

        Left = box.Left;
        Top = box.Top;
        if (!expanded)
        {
            Width = box.Width;
            Height = box.Height;
            MaxHeight = box.Height;
        }
        if (firstShow) RememberCurrentAsMiniAnchor();
    }

    private void MeasureInboxSize(out double width, out double height)
    {
        width = expanded ? ExpandedWidth : MiniWidth;
        height = expanded ? Math.Max(MiniHeight + 48, ActualHeight > 1 ? ActualHeight : 160) : MiniHeight;
        if (expanded && double.IsFinite(ActualHeight) && ActualHeight > 1)
            height = Math.Min(ActualHeight, ExpandedMaxHeight);
    }

    private CompanionTodoSnap.ScreenBox WorkBoxForBounds()
    {
        MeasureInboxSize(out var width, out var height);
        return CurrentWorkBox(
            preferences.TodoInboxLeft ?? Left,
            preferences.TodoInboxTop ?? Top,
            width, height);
    }

    private void RefreshDockedEdge(CompanionTodoSnap.ScreenBox work)
    {
        if (!CompanionTodoSnap.HasPosition(preferences.TodoInboxLeft, preferences.TodoInboxTop))
            dockedEdge = TodoInboxDock.Edge.None;
        else
            dockedEdge = TodoInboxDock.InferEdge(
                preferences.TodoInboxLeft!.Value, preferences.TodoInboxTop!.Value,
                MiniWidth, MiniHeight, work);
    }

    private void ChooseExpandDirection(CompanionTodoSnap.ScreenBox work, double width, double height)
    {
        double miniLeft = preferences.TodoInboxLeft ?? Left;
        double miniTop = preferences.TodoInboxTop ?? Top;
        if (dockedEdge == TodoInboxDock.Edge.Left) expandLeft = false;
        else if (dockedEdge == TodoInboxDock.Edge.Right) expandLeft = true;
        else
        {
            double roomLeft = miniLeft - (work.Left + CompanionTodoSnap.NoticeLeftReserve);
            double roomRight = work.Right - (miniLeft + MiniWidth);
            expandLeft = roomLeft >= width - MiniWidth || roomLeft >= roomRight;
        }
        if (dockedEdge == TodoInboxDock.Edge.Top) expandUp = false;
        else if (dockedEdge == TodoInboxDock.Edge.Bottom) expandUp = true;
        else
        {
            double roomUp = miniTop - work.Top;
            double roomDown = work.Bottom - (miniTop + MiniHeight);
            expandUp = roomUp >= height - MiniHeight || roomUp >= roomDown;
        }
    }

    private void RememberCurrentAsMiniAnchor()
    {
        double width = expanded ? (ActualWidth > 1 ? ActualWidth : ExpandedWidth) : MiniWidth;
        double height = expanded ? (ActualHeight > 1 ? ActualHeight : MiniHeight) : MiniHeight;
        double left = Left;
        double top = Top;
        if (expanded && expandLeft) left = left + width - MiniWidth;
        if (expanded && expandUp) top = top + height - MiniHeight;
        var work = CurrentWorkBox(left, top, MiniWidth, MiniHeight);
        if (dockedEdge != TodoInboxDock.Edge.None)
        {
            var docked = TodoInboxDock.DockedMiniAnchor(dockedEdge, left, top, MiniWidth, MiniHeight, work);
            left = docked.Left;
            top = docked.Top;
        }
        else
        {
            var free = TodoInboxDock.ClampInside(left, top, MiniWidth, MiniHeight, work);
            left = free.Left;
            top = free.Top;
        }
        preferences.TodoInboxLeft = left;
        preferences.TodoInboxTop = top;
        preferences.TodoInboxExpanded = expanded;
    }

    internal static (double Left, double Top) DefaultMiniPosition(
        CompanionTodoSnap.ScreenBox work,
        IReadOnlyList<CompanionTodoSnap.NoteBox> notes,
        double noteColumnWidth)
    {
        double margin = Math.Max(EdgeMargin, CompanionTodoSnap.Margin);
        double rightColLeft = work.Right - noteColumnWidth - CompanionTodoSnap.Margin;
        double left = rightColLeft - CompanionTodoSnap.Gap - MiniWidth;
        double minLeft = work.Left + CompanionTodoSnap.NoticeLeftReserve + margin;
        if (left < minLeft)
            left = Math.Max(work.Left + margin, work.Right - MiniWidth - margin);
        double top = work.Bottom - MiniHeight - margin;
        var box = new CompanionTodoSnap.NoteBox(left, top, MiniWidth, MiniHeight);
        foreach (var note in notes)
        {
            if (!Overlaps(box, note)) continue;
            left = Math.Max(minLeft, note.Left - CompanionTodoSnap.Gap - MiniWidth);
            box = new CompanionTodoSnap.NoteBox(left, top, MiniWidth, MiniHeight);
            if (!Overlaps(box, note)) continue;
            top = Math.Max(work.Top + margin, note.Top - CompanionTodoSnap.Gap - MiniHeight);
            box = new CompanionTodoSnap.NoteBox(left, top, MiniWidth, MiniHeight);
        }
        left = Math.Clamp(left, work.Left + margin, Math.Max(work.Left + margin, work.Right - MiniWidth - margin));
        top = Math.Clamp(top, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - MiniHeight - margin));
        return (left, top);
    }

    private static bool Overlaps(CompanionTodoSnap.NoteBox a, CompanionTodoSnap.NoteBox b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    private bool ShowsDockTab() =>
        TodoInboxDock.ShowsCollapsedTab(dockedEdge, expanded, hoverRevealed, pointer.Active);

}
