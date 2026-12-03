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

// Glance inbox for todos already tucked off the desktop. This is not a second todo manager:
// no search, add, filter, pin, or completed section. Position and expanded state live in
// companion preferences, not in todos.json or MCP.
internal sealed class CompanionTodoInbox : Window
{
    private static readonly Color Cream = Color.FromRgb(255, 251, 244);
    private static readonly Color Ink = Color.FromRgb(53, 76, 129);
    private static readonly Color SoftInk = Color.FromRgb(107, 131, 172);
    private static readonly Color Outline = Color.FromRgb(221, 231, 247);
    private static readonly Color High = Color.FromRgb(232, 120, 120);
    private static readonly Color Medium = Color.FromRgb(111, 149, 217);
    private static readonly Color Low = Color.FromRgb(150, 186, 160);

    internal const double MiniWidth = 118;
    internal const double MiniHeight = 36;
    internal const double ExpandedWidth = 320;
    internal const double ExpandedMaxHeight = 420;
    internal const double EdgeMargin = 16;

    private readonly TodoStore store;
    private readonly CompanionPreferences preferences;
    private readonly Action<string> report;
    private readonly Action openTodoWindow;
    private readonly Action savePreferences;
    private readonly Func<Rect> primaryWorkArea;
    private readonly Func<IReadOnlyList<CompanionTodoSnap.NoteBox>> visibleNotes;
    private readonly Func<bool, bool> shouldShow;
    private readonly HashSet<string> collapsedGroups = new(StringComparer.CurrentCulture);
    private readonly HashSet<string> knownGroups = new(StringComparer.CurrentCulture);

    private bool expanded;
    private TodoInboxPointer.Drag pointer;
    private double dragOffsetX, dragOffsetY;
    private int renderedCount = int.MinValue;
    private string? renderedKey;
    private bool expandLeft = true;
    private bool expandUp = true;
    private TodoInboxDock.Edge dockedEdge;
    private bool hoverRevealed;
    private readonly DispatcherTimer hoverHideTimer;

    internal CompanionTodoInbox(
        TodoStore store,
        CompanionPreferences preferences,
        Action<string> report,
        Action openTodoWindow,
        Action savePreferences,
        Func<Rect> primaryWorkArea,
        Func<IReadOnlyList<CompanionTodoSnap.NoteBox>> visibleNotes,
        Func<bool, bool> shouldShow)
    {
        this.store = store;
        this.preferences = preferences;
        this.report = report;
        this.openTodoWindow = openTodoWindow;
        this.savePreferences = savePreferences;
        this.primaryWorkArea = primaryWorkArea;
        this.visibleNotes = visibleNotes;
        this.shouldShow = shouldShow;
        expanded = preferences.TodoInboxExpanded;
        Title = "蓝色大肥鱼 · 待办收纳箱";
        FontFamily = CompanionSettingsTheme.CuteFont;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += (_, _) => ApplyToolWindowStyle();
        LocationChanged += (_, _) => ApplyToolWindowStyle();
        hoverHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TodoInboxDock.HoverHideDelayMs) };
        hoverHideTimer.Tick += (_, _) =>
        {
            hoverHideTimer.Stop();
            CollapseDockedToTab();
        };
        MouseEnter += (_, _) => OnInboxMouseEnter();
        MouseLeave += (_, _) => OnInboxMouseLeave();
        MouseMove += (_, _) => OnDragMouseMove();
        MouseLeftButtonUp += (_, e) => OnDragMouseLeftButtonUp(e);
        LostMouseCapture += (_, _) => CompletePointer(toggleIfClick: false);
        Closed += (_, _) =>
        {
            hoverHideTimer.Stop();
            StopDockAnimation();
        };
    }

    internal void CloseInbox()
    {
        hoverHideTimer.Stop();
        StopDockAnimation();
        try { Close(); } catch { }
    }

    internal void Sync()
    {
        if (!shouldShow(CompanionNative.IsFullscreen()))
        {
            if (IsVisible) Hide();
            return;
        }

        expanded = preferences.TodoInboxExpanded;
        int count = TodoStore.CountTuckedOpenTodos(store.Items);
        bool firstShow = !CompanionTodoSnap.HasPosition(preferences.TodoInboxLeft, preferences.TodoInboxTop);
        // Infer the docked edge before the first Render so a saved edge position
        // paints as the compact tab, not a full mini bar later squeezed to 56x36.
        RefreshDockedEdge(WorkBoxForBounds());
        Render(count);
        UpdateLayout();
        ApplyBounds(firstShow);
        Topmost = preferences.TodoNotesTopmost;
        Opacity = Math.Clamp(preferences.TodoNotesOpacity, .3, 1);
        if (!IsVisible) Show();
        else ApplyToolWindowStyle();
    }

    internal void SyncVisibility(bool fullscreen)
    {
        if (!shouldShow(fullscreen))
        {
            if (IsVisible) Hide();
            return;
        }
        Topmost = preferences.TodoNotesTopmost;
        Opacity = Math.Clamp(preferences.TodoNotesOpacity, .3, 1);
        if (!IsVisible) Sync();
        else ApplyToolWindowStyle();
    }

    private void Render(int count)
    {
        var groups = TodoStore.GroupTuckedOpenTodos(store.Items);
        RememberGroupFolds(groups);
        var key = (expanded ? "1|" : ShowsDockTab() ? "t|" : "0|") + count + "|" + string.Join("|", groups.Select(g =>
            (collapsedGroups.Contains(g.Name) ? "c" : "o") + g.Name + ":" + string.Join(",", g.Items.Select(ItemKey))));
        if (key == renderedKey) return;
        renderedKey = key;
        renderedCount = count;

        if (!expanded)
        {
            SizeToContent = SizeToContent.Manual;
            if (ShowsDockTab())
            {
                Width = TodoInboxDock.TabWidth;
                Height = TodoInboxDock.TabHeight;
                MaxHeight = TodoInboxDock.TabHeight;
                Content = DockTab(count);
                return;
            }
            Width = MiniWidth;
            Height = MiniHeight;
            MaxHeight = MiniHeight;
            Content = MiniBar(count);
            return;
        }

        SizeToContent = SizeToContent.Height;
        Width = ExpandedWidth;
        MaxHeight = ExpandedMaxHeight;
        Content = ExpandedPanel(count, groups);
    }

    private static string ItemKey(TodoItem item) =>
        item.Id + ":" + item.Title + ":" + item.Priority + ":" + (item.Due ?? "");

    private void RememberGroupFolds(IReadOnlyList<TodoStore.TodoInboxGroup> groups)
    {
        foreach (var group in groups)
        {
            if (knownGroups.Add(group.Name) && group.IsOther)
                collapsedGroups.Add(group.Name);
        }
        knownGroups.IntersectWith(groups.Select(g => g.Name));
        collapsedGroups.IntersectWith(knownGroups);
    }

    private UIElement MiniBar(int count)
    {
        var fill = new SolidColorBrush(Cream);
        var text = new TextBlock
        {
            Text = "待办 (" + count + ")",
            FontSize = 15,
            Foreground = new SolidColorBrush(Ink),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var border = Chrome(fill, text, new Thickness(10, 6, 10, 6));
        border.Cursor = Cursors.SizeAll;
        HookDrag(border, toggleOnClick: true);
        AutomationProperties.SetName(border, "待办收纳箱，" + count + " 项");
        return border;
    }

    private UIElement DockTab(int count)
    {
        var fill = new SolidColorBrush(Cream);
        var text = new TextBlock
        {
            Text = "待办",
            FontSize = 14,
            Foreground = new SolidColorBrush(Ink),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var border = Chrome(fill, text, new Thickness(8, 6, 8, 6));
        border.Cursor = Cursors.SizeAll;
        HookDrag(border, toggleOnClick: true);
        AutomationProperties.SetName(border, "待办收纳箱，已贴边，" + count + " 项");
        return border;
    }

    private UIElement ExpandedPanel(int count, IReadOnlyList<TodoStore.TodoInboxGroup> groups)
    {
        var root = new DockPanel();
        var header = BuildHeader(count);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        if (count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = "还没有从桌面收起的未完成待办",
                FontSize = 14,
                Foreground = new SolidColorBrush(SoftInk),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 8, 4, 4)
            });
        }
        else
        {
            var list = new StackPanel();
            foreach (var group in groups)
                list.Children.Add(BuildGroup(group));
            root.Children.Add(new ScrollViewer
            {
                Content = list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 4, 0, 0)
            });
        }

        var fill = new SolidColorBrush(Cream);
        return Chrome(fill, root, new Thickness(12, 10, 12, 12));
    }

    private UIElement BuildHeader(int count)
    {
        var row = new DockPanel { LastChildFill = true, Cursor = Cursors.SizeAll };
        HookDrag(row, toggleOnClick: false);

        var collapse = QuietButton("收起", Collapse);
        DockPanel.SetDock(collapse, Dock.Right);
        row.Children.Add(collapse);

        var open = QuietButton("打开待办", () => openTodoWindow());
        DockPanel.SetDock(open, Dock.Right);
        row.Children.Add(open);

        row.Children.Add(new TextBlock
        {
            Text = "待办收纳箱 (" + count + ")",
            FontSize = 16,
            Foreground = new SolidColorBrush(Ink),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 8, 0)
        });
        return row;
    }

    private UIElement BuildGroup(TodoStore.TodoInboxGroup group)
    {
        bool folded = collapsedGroups.Contains(group.Name);
        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        var header = new DockPanel { LastChildFill = true, Cursor = Cursors.Hand, Margin = new Thickness(0, 2, 0, 4) };
        header.MouseLeftButtonUp += (_, e) =>
        {
            if (TodoInboxPointer.IgnoreContentClick(pointer.Moved)) return;
            e.Handled = true;
            if (!collapsedGroups.Add(group.Name)) collapsedGroups.Remove(group.Name);
            renderedKey = null;
            Render(renderedCount);
            UpdateLayout();
            ApplyBounds(false);
        };
        header.Children.Add(new TextBlock
        {
            Text = (folded ? "▸ " : "▾ ") + group.Name + " (" + group.Items.Count + ")",
            FontSize = 14,
            Foreground = new SolidColorBrush(Ink),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        box.Children.Add(header);
        if (!folded)
        {
            foreach (var item in group.Items)
                box.Children.Add(BuildRow(item));
        }
        return box;
    }

    private UIElement BuildRow(TodoItem item)
    {
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
        var check = new CheckBox
        {
            IsChecked = false,
            Focusable = true,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 3, 8, 0)
        };
        AutomationProperties.SetName(check, "勾选：" + item.Title);
        var itemId = item.Id;
        check.Click += (_, e) =>
        {
            e.Handled = true;
            bool want = check.IsChecked == true;
            try { store.SetCompleted(itemId, want); }
            catch (Exception error) when (error is ArgumentException or System.IO.IOException)
            {
                check.IsChecked = !want;
                report(error.Message);
            }
        };
        DockPanel.SetDock(check, Dock.Left);
        row.Children.Add(check);

        var restore = QuietButton("贴回桌面", () => RestoreToDesktop(itemId));
        DockPanel.SetDock(restore, Dock.Right);
        restore.Margin = new Thickness(6, 0, 0, 0);
        row.Children.Add(restore);

        var badge = new Border
        {
            Background = new SolidColorBrush(item.Priority switch { "high" => High, "low" => Low, _ => Medium }),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1, 6, 2),
            Margin = new Thickness(6, 2, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = TodoStore.PriorityLabel(item.Priority), FontSize = 12, Foreground = Brushes.White }
        };
        DockPanel.SetDock(badge, Dock.Right);
        row.Children.Add(badge);

        var text = new StackPanel();
        var title = new TextBlock
        {
            Text = item.Title,
            FontSize = 15,
            Foreground = new SolidColorBrush(Ink),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Cursor = Cursors.Hand,
            ToolTip = item.Title
        };
        title.MouseLeftButtonUp += (_, e) =>
        {
            if (TodoInboxPointer.IgnoreContentClick(pointer.Moved)) return;
            e.Handled = true;
            RestoreToDesktop(itemId);
        };
        text.Children.Add(title);
        if (store.DueDisplay(item.Due) is { } due)
        {
            text.Children.Add(new TextBlock
            {
                Text = "截止 " + due,
                FontSize = 12,
                Foreground = new SolidColorBrush(SoftInk),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        row.Children.Add(text);
        return row;
    }

    private void RestoreToDesktop(string id)
    {
        try
        {
            var item = store.Find(id);
            if (item.DismissedFromDesktop && !item.Pinned)
                store.SetDismissedFromDesktop(id, false);
        }
        catch (Exception error) when (error is ArgumentException or System.IO.IOException)
        {
            report(error.Message);
            return;
        }
        if (!preferences.TodoNotesVisible)
            report(TodoInboxPointer.RestoreHiddenByMasterSwitchMessage);
    }

    private void Collapse()
    {
        if (!expanded) return;
        RememberCurrentAsMiniAnchor();
        preferences.TodoInboxExpanded = false;
        expanded = false;
        savePreferences();
        renderedKey = null;
        Sync();
    }

    private void Expand()
    {
        if (expanded) return;
        RememberCurrentAsMiniAnchor();
        preferences.TodoInboxExpanded = true;
        expanded = true;
        savePreferences();
        renderedKey = null;
        Sync();
    }

    private Button QuietButton(string label, Action click)
    {
        var btn = new Button
        {
            Content = label,
            FontSize = 13,
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(4, 0, 0, 0),
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(Ink)
        };
        btn.Click += (_, e) => { e.Handled = true; click(); };
        return btn;
    }

    private Border Chrome(SolidColorBrush fill, UIElement child, Thickness padding) =>
        new()
        {
            CornerRadius = new CornerRadius(16),
            Padding = padding,
            Background = fill,
            BorderBrush = new SolidColorBrush(Outline),
            BorderThickness = new Thickness(1.5),
            Child = child,
            Effect = new DropShadowEffect
            {
                Color = CompanionBubble.HairBlue,
                BlurRadius = 12,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.16
            }
        };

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

    private void FinishDrag()
    {
        StopDockAnimation();
        var work = CurrentWorkBox();
        if (expanded)
        {
            double width = ActualWidth > 1 ? ActualWidth : ExpandedWidth;
            double height = ActualHeight > 1 ? ActualHeight : MiniHeight;
            var snapExpanded = TodoInboxDock.AnchorAfterExpandedDrag(
                Left, Top, width, height, expandLeft, expandUp,
                MiniWidth, MiniHeight, work);
            dockedEdge = snapExpanded.Edge;
            preferences.TodoInboxLeft = snapExpanded.Left;
            preferences.TodoInboxTop = snapExpanded.Top;
            preferences.TodoInboxExpanded = true;
        }
        else
        {
            var snapMini = TodoInboxDock.SnapOnRelease(Left, Top, MiniWidth, MiniHeight, work);
            dockedEdge = snapMini.Edge;
            preferences.TodoInboxLeft = snapMini.Left;
            preferences.TodoInboxTop = snapMini.Top;
            preferences.TodoInboxExpanded = false;
        }
        hoverRevealed = !expanded && dockedEdge != TodoInboxDock.Edge.None && IsMouseOver;
        renderedKey = null;
        if (!expanded)
        {
            int count = renderedCount == int.MinValue ? TodoStore.CountTuckedOpenTodos(store.Items) : renderedCount;
            Render(count);
            UpdateLayout();
        }
        ApplyBounds(false);
    }

    private void OnInboxMouseEnter()
    {
        hoverHideTimer.Stop();
        if (expanded || dockedEdge == TodoInboxDock.Edge.None || pointer.Active) return;
        if (hoverRevealed) return;
        hoverRevealed = true;
        AnimateDockState();
    }

    private void OnInboxMouseLeave()
    {
        if (expanded || dockedEdge == TodoInboxDock.Edge.None || pointer.Active) return;
        hoverHideTimer.Stop();
        hoverHideTimer.Start();
    }

    private void CollapseDockedToTab()
    {
        if (expanded || pointer.Active || IsMouseOver) return;
        if (dockedEdge == TodoInboxDock.Edge.None || !hoverRevealed) return;
        hoverRevealed = false;
        AnimateDockState();
    }

    private void RevealDockedMiniForDrag()
    {
        hoverHideTimer.Stop();
        hoverRevealed = true;
        StopDockAnimation();
        var work = CurrentWorkBox();
        var mini = TodoInboxDock.MiniBounds(dockedEdge, AnchorLeft(), AnchorTop(), MiniWidth, MiniHeight, work);
        renderedKey = null;
        int count = renderedCount == int.MinValue ? TodoStore.CountTuckedOpenTodos(store.Items) : renderedCount;
        Render(count);
        Left = mini.Left;
        Top = mini.Top;
        Width = MiniWidth;
        Height = MiniHeight;
        MaxHeight = MiniHeight;
    }

    private double AnchorLeft() => preferences.TodoInboxLeft ?? Left;
    private double AnchorTop() => preferences.TodoInboxTop ?? Top;

    private void AnimateDockState()
    {
        var work = CurrentWorkBox(AnchorLeft(), AnchorTop(), MiniWidth, MiniHeight);
        double fromLeft = Left;
        double fromTop = Top;
        double fromWidth = ActualWidth >= 1 ? ActualWidth : Width;
        double fromHeight = ActualHeight >= 1 ? ActualHeight : Height;
        renderedKey = null;
        int count = renderedCount == int.MinValue ? TodoStore.CountTuckedOpenTodos(store.Items) : renderedCount;
        Render(count);
        var box = ShowsDockTab()
            ? TodoInboxDock.TabBounds(dockedEdge, AnchorLeft(), AnchorTop(), MiniWidth, MiniHeight, work)
            : TodoInboxDock.MiniBounds(dockedEdge, AnchorLeft(), AnchorTop(), MiniWidth, MiniHeight, work);
        AnimateTo(box, fromLeft, fromTop, fromWidth, fromHeight);
    }

    private void StopDockAnimation()
    {
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
    }

    private void AnimateTo(TodoInboxDock.Box box, double fromLeft, double fromTop, double fromWidth, double fromHeight)
    {
        StopDockAnimation();
        if (Math.Abs(fromLeft - box.Left) < 0.5
            && Math.Abs(fromTop - box.Top) < 0.5
            && Math.Abs(fromWidth - box.Width) < 0.5
            && Math.Abs(fromHeight - box.Height) < 0.5)
        {
            Left = box.Left;
            Top = box.Top;
            Width = box.Width;
            Height = box.Height;
            MaxHeight = box.Height;
            return;
        }

        Left = box.Left;
        Top = box.Top;
        Width = box.Width;
        Height = box.Height;
        MaxHeight = Math.Max(fromHeight, box.Height);
        var duration = TimeSpan.FromMilliseconds(TodoInboxDock.SlideMs);
        int pending = 4;
        void Finished(object? s, EventArgs e)
        {
            if (--pending > 0) return;
            StopDockAnimation();
            Left = box.Left;
            Top = box.Top;
            Width = box.Width;
            Height = box.Height;
            MaxHeight = box.Height;
        }

        void Run(DependencyProperty property, double from, double to)
        {
            var anim = new DoubleAnimation(from, to, duration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            anim.Completed += Finished;
            BeginAnimation(property, anim);
        }

        Run(LeftProperty, fromLeft, box.Left);
        Run(TopProperty, fromTop, box.Top);
        Run(WidthProperty, fromWidth, box.Width);
        Run(HeightProperty, fromHeight, box.Height);
    }

    private CompanionTodoSnap.ScreenBox CurrentWorkBox() =>
        CurrentWorkBox(
            Left,
            Top,
            ActualWidth >= 1 ? ActualWidth : Width,
            ActualHeight >= 1 ? ActualHeight : Height);

    private CompanionTodoSnap.ScreenBox CurrentWorkBox(double left, double top, double width, double height)
    {
        if (width < 1) width = MiniWidth;
        if (height < 1) height = MiniHeight;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            int px = (int)Math.Round((left + width / 2) * dpi.DpiScaleX);
            int py = (int)Math.Round((top + height / 2) * dpi.DpiScaleY);
            if (CompanionNative.TryGetMonitorWorkAreaFromPoint(px, py, out var work))
                return ToScreenBox(LogicalWorkArea(work, dpi));
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && CompanionNative.TryGetMonitorWorkAreaFromWindow(hwnd, out work))
                return ToScreenBox(LogicalWorkArea(work, dpi));
        }
        catch { }
        return ToScreenBox(primaryWorkArea());
    }

    private static Rect LogicalWorkArea(CompanionNative.Rect pixels, DpiScale dpi) =>
        new(pixels.Left / dpi.DpiScaleX, pixels.Top / dpi.DpiScaleY,
            (pixels.Right - pixels.Left) / dpi.DpiScaleX, (pixels.Bottom - pixels.Top) / dpi.DpiScaleY);

    private static CompanionTodoSnap.ScreenBox ToScreenBox(Rect area) =>
        new(area.Left, area.Top, area.Width, area.Height);

    private bool TryCursorLogical(out double x, out double y)
    {
        x = y = 0;
        if (!CompanionNative.GetCursorPos(out var point)) return false;
        var dpi = VisualTreeHelper.GetDpi(this);
        x = point.X / dpi.DpiScaleX;
        y = point.Y / dpi.DpiScaleY;
        return true;
    }

    internal void ApplyClickThrough() => ApplyToolWindowStyle();

    private void ApplyToolWindowStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        // WS_EX_TOOLWINDOW: stay off the taskbar and Alt+Tab, but remain activatable for checkboxes.
        // WS_EX_TRANSPARENT follows the shared click-through switch, including the docked mini tab.
        long style = CompanionNative.GetStyle(hwnd, -20).ToInt64() | 0x80L;
        CompanionNative.SetExtendedStyle(hwnd, TodoClickThrough.WithClickThrough(style, preferences.TodoNotesClickThrough));
    }
}
