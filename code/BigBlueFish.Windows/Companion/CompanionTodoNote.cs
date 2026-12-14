using BigBlueFish.Todos;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace BigBlueFish.Windows;

internal sealed record TodoNoteAppearance(bool Topmost, double Opacity, double FontSize, string Preset);

// One independent, non-activating, draggable sticky note per todo. Ticking a box only ticks it;
// unlike the task-end notice cards, clicking a note never dismisses it. Dismiss and pin are explicit.
internal sealed class CompanionTodoNote : Window
{
    private static readonly Color Cream = Color.FromRgb(255, 251, 244);
    private static readonly Color Blue = CompanionBubble.HairBlue;
    private static readonly Color DoneInk = Color.FromRgb(150, 160, 186);
    private static readonly Color High = Color.FromRgb(232, 120, 120);
    private static readonly Color Medium = Color.FromRgb(111, 149, 217);
    private static readonly Color Low = Color.FromRgb(150, 186, 160);
    internal const double BaseWidth = 270;

    private readonly TodoStore store;
    private readonly Action<string> report;
    private readonly Action hideAll;
    private TodoItem item;
    private TodoNoteAppearance appearance;
    private string? renderedKey;
    private Border? cardBorder;
    private System.Windows.Threading.DispatcherTimer? locateTimer;
    private bool dragging;
    private double dragOffsetX, dragOffsetY;
    private bool clickThrough;

    internal string TodoId => item.Id;
    internal ICompanionTodoSnapHost? SnapHost { get; set; }

    internal CompanionTodoNote(TodoStore store, TodoItem item, TodoNoteAppearance appearance, Action<string> report, Action hideAll)
    {
        this.store = store; this.item = item; this.appearance = appearance; this.report = report; this.hideAll = hideAll;
        Title = "蓝色大肥鱼 · 待办便签";
        FontFamily = CompanionSettingsTheme.CuteFont;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += (_, _) => ApplyNoActivateStyle();
        Render();
    }

    internal static double WidthFor(double fontSize) => Math.Round(BaseWidth * Math.Clamp(fontSize, 12, 32) / 18);

    internal double MeasurePlacementHeight()
    {
        double width = Width > 0 ? Width : WidthFor(appearance.FontSize);
        UpdateLayout();
        if (double.IsFinite(ActualHeight) && ActualHeight >= CompanionTodoSnap.MinimumHeight)
            return ActualHeight;
        if (Content is UIElement content)
        {
            content.Measure(new Size(width, double.PositiveInfinity));
            double desired = content.DesiredSize.Height;
            if (double.IsFinite(desired) && desired >= CompanionTodoSnap.MinimumHeight)
                return desired;
        }
        bool hasProject = item.Kind != TodoStore.MemoKind && !string.IsNullOrWhiteSpace(item.Project);
        return CompanionTodoSnap.FallbackHeight(appearance.FontSize, hasProject);
    }

    internal void Update(TodoItem latest, TodoNoteAppearance look)
    {
        item = latest; appearance = look;
        Render();
    }

    private void Render()
    {
        var key = System.Text.Json.JsonSerializer.Serialize(store.Describe(item)) + "|" + item.Kind + "|" + item.Body + "|" + item.Collapsed + "|" + item.Pinned + "|" + item.DismissedFromDesktop + appearance;
        if (key == renderedKey) return;
        Topmost = appearance.Topmost;
        Opacity = Math.Clamp(appearance.Opacity, .3, 1);
        Width = WidthFor(appearance.FontSize);
        renderedKey = key;

        double size = appearance.FontSize;
        bool isMemo = item.Kind == TodoStore.MemoKind;
        string preset = TodoNoteAppearancePreset.Normalize(appearance.Preset);
        var inkColor = FromArgb(TodoNoteAppearancePreset.InkArgb(preset));
        var doneInkColor = FromArgb(TodoNoteAppearancePreset.DoneInkArgb(preset));
        var cardColor = FromArgb(TodoNoteAppearancePreset.CardArgb(preset));
        var borderColor = FromArgb(TodoNoteAppearancePreset.BorderArgb(preset));
        var ink = new SolidColorBrush(item.Completed ? doneInkColor : inkColor);
        var body = new StackPanel();
        // Transparent cards keep solid ink; a soft white halo keeps text readable on busy wallpapers
        // without touching Window.Opacity (that still belongs to 便签透明度 alone).
        if (TodoNoteAppearancePreset.IsTransparent(preset))
            body.Effect = new DropShadowEffect { Color = Colors.White, BlurRadius = 6, ShadowDepth = 0, Opacity = .92 };

        var header = new DockPanel { LastChildFill = true };
        var check = Box(item.Completed, "完成：" + item.Title, done => Run(() => store.SetCompleted(item.Id, done)));
        check.VerticalAlignment = VerticalAlignment.Top;
        check.Margin = new Thickness(0, size * .22, 8, 0);
        DockPanel.SetDock(check, Dock.Left);
        header.Children.Add(check);

        var fold = new TextBlock
        {
            Text = item.Collapsed ? "▸" : "▾", FontSize = size, Foreground = ink, Cursor = Cursors.Hand,
            Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = item.Collapsed ? "展开" : "收起"
        };
        fold.MouseLeftButtonDown += (_, e) => { e.Handled = true; Run(() => store.SetCollapsed(item.Id, !item.Collapsed)); };
        DockPanel.SetDock(fold, Dock.Right);
        header.Children.Add(fold);

        var pin = new TextBlock
        {
            Text = item.Pinned ? "★" : "☆", FontSize = size, Foreground = ink, Cursor = Cursors.Hand,
            Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            ToolTip = item.Pinned ? "取消钉住" : "钉在桌面", Opacity = item.Pinned ? 1 : .7
        };
        pin.MouseLeftButtonDown += (_, e) => { e.Handled = true; Run(() => store.SetPinned(item.Id, !item.Pinned)); };
        DockPanel.SetDock(pin, Dock.Right);
        header.Children.Add(pin);

        var badgeColor = isMemo ? Color.FromRgb(138, 158, 198) : item.Priority switch { "high" => High, "low" => Low, _ => Medium };
        var badgeText = isMemo ? "备忘" : TodoStore.PriorityLabel(item.Priority);
        var priority = new Border
        {
            Background = new SolidColorBrush(badgeColor),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(6, size * .18, 0, 0),
            VerticalAlignment = VerticalAlignment.Top, Opacity = item.Completed ? .5 : 1,
            Child = new TextBlock { Text = badgeText, FontSize = size * .72, Foreground = Brushes.White }
        };
        DockPanel.SetDock(priority, Dock.Right);
        header.Children.Add(priority);

        header.Children.Add(new TextBlock
        {
            Text = item.Title, FontSize = size * 1.08, Foreground = ink, TextWrapping = TextWrapping.Wrap,
            TextDecorations = item.Completed ? TextDecorations.Strikethrough : null
        });
        body.Children.Add(header);

        if (!isMemo && !string.IsNullOrWhiteSpace(item.Project))
        {
            body.Children.Add(new TextBlock
            {
                Text = item.Project, FontSize = size * .8, Foreground = ink, Opacity = .78,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(size * 1.2 + 8, 3, 0, 0)
            });
        }

        if (!item.Collapsed)
        {
            var meta = new[]
            {
                store.DueDisplay(item.Due) is { } due ? "截止 " + due : null,
                item.Source is { } source ? "来自 " + source : null
            }.Where(s => !string.IsNullOrEmpty(s)).ToArray();
            if (meta.Length > 0)
                body.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", meta), FontSize = size * .8, Foreground = ink, Opacity = .78,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(size * 1.2 + 8, 3, 0, 0)
                });
            if (!string.IsNullOrWhiteSpace(item.Body))
                body.Children.Add(new TextBlock
                {
                    Text = item.Body, FontSize = size * .9, Foreground = ink, Opacity = .92,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(size * 1.2 + 8, 5, 0, 0)
                });
            foreach (var subtask in item.Subtasks)
            {
                var row = new DockPanel { Margin = new Thickness(size * 1.2 + 8, 6, 0, 0) };
                var id = subtask.Id;
                var box = Box(subtask.Done, "子任务：" + subtask.Title, done => Run(() => store.SetSubtask(item.Id, id, done)));
                box.VerticalAlignment = VerticalAlignment.Top;
                box.Margin = new Thickness(0, size * .15, 7, 0);
                DockPanel.SetDock(box, Dock.Left);
                row.Children.Add(box);
                row.Children.Add(new TextBlock
                {
                    Text = subtask.Title, FontSize = size * .92, TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(subtask.Done || item.Completed ? doneInkColor : inkColor),
                    TextDecorations = subtask.Done ? TextDecorations.Strikethrough : null
                });
                body.Children.Add(row);
            }
        }

        var card = new Border
        {
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(14, 11, 12, 12),
            Margin = new Thickness(8),
            Background = new SolidColorBrush(cardColor),
            BorderBrush = new SolidColorBrush(borderColor),
            BorderThickness = new Thickness(1.5),
            Child = body,
            Cursor = Cursors.SizeAll,
            Effect = TodoNoteAppearancePreset.IsTransparent(preset)
                ? null
                : new DropShadowEffect
                {
                    Color = TodoNoteAppearancePreset.IsDark(preset) ? Color.FromRgb(8, 10, 16) : Blue,
                    BlurRadius = 12, ShadowDepth = 1, Direction = 270,
                    Opacity = TodoNoteAppearancePreset.IsDark(preset) ? .28 : .16
                },
            ContextMenu = Menu()
        };
        // Custom drag so snap can run on the path without fighting DragMove, and without activating the window.
        card.MouseLeftButtonDown += OnCardMouseLeftButtonDown;
        card.MouseMove += OnCardMouseMove;
        card.MouseLeftButtonUp += OnCardMouseLeftButtonUp;
        card.LostMouseCapture += OnCardLostMouseCapture;
        cardBorder = card;
        Content = card;
    }

    internal void FlashLocate()
    {
        if (cardBorder == null) return;
        cardBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(69, 116, 225));
        cardBorder.BorderThickness = new Thickness(3);
        locateTimer?.Stop();
        locateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        locateTimer.Tick += (_, _) =>
        {
            locateTimer?.Stop();
            if (cardBorder != null)
            {
                cardBorder.BorderBrush = new SolidColorBrush(Blue);
                cardBorder.BorderThickness = new Thickness(1.5);
            }
        };
        locateTimer.Start();
    }

    private void OnCardMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (!TryCursorLogical(out var x, out var y)) return;
        dragOffsetX = x - Left;
        dragOffsetY = y - Top;
        dragging = true;
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void OnCardMouseMove(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        MoveDraggedNote();
    }

    private void OnCardMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => FinishDrag((UIElement)sender);

    private void OnCardLostMouseCapture(object sender, MouseEventArgs e) => FinishDrag(null);

    private void MoveDraggedNote()
    {
        if (!TryCursorLogical(out var x, out var y)) return;
        double rawLeft = x - dragOffsetX;
        double rawTop = y - dragOffsetY;
        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : 1;
        bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;
        double left = rawLeft, top = rawTop;
        SnapHost?.WhileDragging(this, rawLeft, rawTop, width, height, alt, out left, out top);
        Left = left;
        Top = top;
    }

    private void FinishDrag(UIElement? captor)
    {
        if (!dragging) return;
        dragging = false;
        if (captor != null && captor.IsMouseCaptured)
            captor.ReleaseMouseCapture();
        SnapHost?.EndDrag(this);
        Run(() => store.SetPosition(item.Id, Left, Top));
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

    private static Color FromArgb(uint argb)
    {
        var (a, r, g, b) = TodoNoteAppearancePreset.Parts(argb);
        return Color.FromArgb(a, r, g, b);
    }

    private CheckBox Box(bool value, string name, Action<bool> change)
    {
        var box = new CheckBox { IsChecked = value, Focusable = false, Cursor = Cursors.Hand, LayoutTransform = new ScaleTransform(appearance.FontSize / 16, appearance.FontSize / 16) };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        box.Click += (_, e) => { e.Handled = true; change(box.IsChecked == true); };
        return box;
    }

    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        menu.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/BigBlueFish;component/Companion/CompanionMenuStyles.xaml", UriKind.Relative) });
        menu.Style = (Style)menu.FindResource(typeof(ContextMenu));
        MenuItem Add(string header, Action action)
        {
            var entry = new MenuItem { Header = header };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
            return entry;
        }
        Add(item.Collapsed ? "展开这条便签" : "收起这条便签", () => Run(() => store.SetCollapsed(item.Id, !item.Collapsed)));
        Add(item.Pinned ? "取消钉住" : "钉在桌面", () => Run(() => store.SetPinned(item.Id, !item.Pinned)));
        var dismiss = Add("从桌面收起", () => Run(() => store.SetDismissedFromDesktop(item.Id, true)));
        if (item.Pinned)
        {
            dismiss.IsEnabled = false;
            dismiss.ToolTip = "请先取消钉住，再从桌面收起。";
        }
        Add(item.Completed ? "标记为未完成" : "标记为已完成", () => Run(() => store.SetCompleted(item.Id, !item.Completed)));
        Add("删除这条便签", () =>
        {
            if (BigBlueFish.Deployment.ModernUI.Choice(this, "删除待办便签", "删除「" + item.Title + "」？删除后无法恢复。", "删除", "取消") == 0)
                Run(() => store.Delete(item.Id));
        });
        Add("暂时藏起全部便签", hideAll);
        return menu;
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is System.IO.IOException or ArgumentException)
        {
            if (store.Items.FirstOrDefault(t => t.Id == item.Id) is { } saved)
            {
                renderedKey = "";
                Update(saved, appearance);
                if (saved.Left.HasValue && saved.Top.HasValue) { Left = saved.Left.Value; Top = saved.Top.Value; }
            }
            report(error.Message);
        }
    }

    internal void SetClickThrough(bool enabled)
    {
        clickThrough = enabled;
        ApplyNoActivateStyle();
    }

    private void ApplyNoActivateStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW: never steals typing focus and stays off the taskbar / Alt+Tab.
        // WS_EX_TRANSPARENT is added only when the shared click-through switch is on; opacity is unchanged.
        long style = CompanionNative.GetStyle(hwnd, -20).ToInt64() | 0x08000000L | 0x80L;
        CompanionNative.SetExtendedStyle(hwnd, TodoClickThrough.WithClickThrough(style, clickThrough));
    }
}
