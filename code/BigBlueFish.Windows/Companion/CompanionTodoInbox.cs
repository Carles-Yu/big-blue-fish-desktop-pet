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
using System.Windows.Media.Effects;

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
    }

    internal void CloseInbox()
    {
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
        var key = (expanded ? "1|" : "0|") + count + "|" + string.Join("|", groups.Select(g =>
            (collapsedGroups.Contains(g.Name) ? "c" : "o") + g.Name + ":" + string.Join(",", g.Items.Select(ItemKey))));
        if (key == renderedKey) return;
        renderedKey = key;
        renderedCount = count;

        if (!expanded)
        {
            SizeToContent = SizeToContent.Manual;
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

    private void HookDrag(UIElement target, bool toggleOnClick)
    {
        target.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && WalksToButtonOrBox(source, target))
                return;
            if (!TryCursorLogical(out var x, out var y)) return;
            pointer = TodoInboxPointer.Begin();
            dragOffsetX = x - Left;
            dragOffsetY = y - Top;
            target.CaptureMouse();
            e.Handled = true;
        };
        target.MouseMove += (_, e) =>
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
        };
        target.MouseLeftButtonUp += (_, e) =>
        {
            if (!pointer.Active) return;
            bool moved = pointer.Moved;
            pointer = TodoInboxPointer.End(pointer);
            if (target.IsMouseCaptured) target.ReleaseMouseCapture();
            if (moved)
            {
                ClampToVirtualScreen();
                RememberCurrentAsMiniAnchor();
                savePreferences();
            }
            else if (toggleOnClick)
            {
                if (expanded) Collapse();
                else Expand();
            }
            e.Handled = true;
        };
    }

    private static bool WalksToButtonOrBox(DependencyObject source, UIElement root)
    {
        for (DependencyObject? current = source; current != null && current != root; current = VisualTreeHelper.GetParent(current))
            if (current is Button or CheckBox) return true;
        return false;
    }

    private void ApplyBounds(bool firstShow)
    {
        double width = expanded ? ExpandedWidth : MiniWidth;
        double height = expanded ? Math.Max(MiniHeight + 48, ActualHeight > 1 ? ActualHeight : 160) : MiniHeight;
        if (expanded && double.IsFinite(ActualHeight) && ActualHeight > 1)
            height = Math.Min(ActualHeight, ExpandedMaxHeight);

        var area = primaryWorkArea();
        var work = new CompanionTodoSnap.ScreenBox(area.Left, area.Top, area.Width, area.Height);
        if (!CompanionTodoSnap.HasPosition(preferences.TodoInboxLeft, preferences.TodoInboxTop))
        {
            var placed = DefaultMiniPosition(work, visibleNotes(), CompanionTodoNote.BaseWidth);
            preferences.TodoInboxLeft = placed.Left;
            preferences.TodoInboxTop = placed.Top;
        }

        ChooseExpandDirection(work, width, height);
        double left = preferences.TodoInboxLeft!.Value;
        double top = preferences.TodoInboxTop!.Value;
        if (expanded && expandLeft) left = left + MiniWidth - width;
        if (expanded && expandUp) top = top + MiniHeight - height;
        Left = left;
        Top = top;
        if (!expanded)
        {
            Width = MiniWidth;
            Height = MiniHeight;
        }
        ClampToVirtualScreen();
        if (firstShow) RememberCurrentAsMiniAnchor();
    }

    private void ChooseExpandDirection(CompanionTodoSnap.ScreenBox work, double width, double height)
    {
        double miniLeft = preferences.TodoInboxLeft ?? Left;
        double miniTop = preferences.TodoInboxTop ?? Top;
        double roomLeft = miniLeft - (work.Left + CompanionTodoSnap.NoticeLeftReserve);
        double roomRight = work.Right - (miniLeft + MiniWidth);
        expandLeft = roomLeft >= width - MiniWidth || roomLeft >= roomRight;
        double roomUp = miniTop - work.Top;
        double roomDown = work.Bottom - (miniTop + MiniHeight);
        expandUp = roomUp >= height - MiniHeight || roomUp >= roomDown;
    }

    private void RememberCurrentAsMiniAnchor()
    {
        double width = expanded ? (ActualWidth > 1 ? ActualWidth : ExpandedWidth) : MiniWidth;
        double height = expanded ? (ActualHeight > 1 ? ActualHeight : MiniHeight) : MiniHeight;
        double left = Left;
        double top = Top;
        if (expanded && expandLeft) left = left + width - MiniWidth;
        if (expanded && expandUp) top = top + height - MiniHeight;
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

    private void ClampToVirtualScreen()
    {
        var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        double width = ActualWidth >= 1 ? ActualWidth : Width;
        double height = ActualHeight >= 1 ? ActualHeight : Height;
        Left = Math.Clamp(Left, virtualScreen.Left - width + 60, virtualScreen.Right - 60);
        Top = Math.Clamp(Top, virtualScreen.Top, virtualScreen.Bottom - 40);
    }

    private bool TryCursorLogical(out double x, out double y)
    {
        x = y = 0;
        if (!CompanionNative.GetCursorPos(out var point)) return false;
        var dpi = VisualTreeHelper.GetDpi(this);
        x = point.X / dpi.DpiScaleX;
        y = point.Y / dpi.DpiScaleY;
        return true;
    }

    private void ApplyToolWindowStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        // WS_EX_TOOLWINDOW: stay off the taskbar and Alt+Tab, but remain activatable for checkboxes.
        CompanionNative.SetStyle(hwnd, -20, new IntPtr(CompanionNative.GetStyle(hwnd, -20).ToInt64() | 0x80L));
    }
}
