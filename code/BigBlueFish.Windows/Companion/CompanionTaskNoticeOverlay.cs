using BigBlueFish.DesktopHooks;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace BigBlueFish.Windows;

internal sealed class CompanionTaskNoticeOverlay : Window
{
    private static readonly Color Ink = Color.FromRgb(0x41, 0x54, 0x72);
    private static readonly Color SoftInk = Color.FromRgb(0x6B, 0x83, 0xAC);
    private static readonly Color Accent = Color.FromRgb(0x6F, 0x95, 0xD9);
    private static readonly Color Cream = Color.FromRgb(0xFF, 0xFB, 0xF4);
    private static readonly Color CreamHover = Color.FromRgb(0xF1, 0xF5, 0xFF);
    private static readonly Color Outline = Color.FromRgb(0xE1, 0xE8, 0xF5);
    private const double EdgeMargin = 16;
    private const double CardWidth = 260;
    private readonly TaskNoticeQueue queue;
    private readonly Func<bool> showOnFullscreen;
    private readonly Action<string> dismiss;
    private readonly StackPanel stack = new();
    private IReadOnlyList<TaskNotice>? displayed;
    private DateTime displayedDate;

    internal CompanionTaskNoticeOverlay(TaskNoticeQueue queue, Func<bool> showOnFullscreen, Action<string> dismiss, Action openInbox)
    {
        this.queue = queue;
        this.showOnFullscreen = showOnFullscreen;
        this.dismiss = dismiss;
        Title = "蓝色大肥鱼 · 任务通知";
        FontFamily = CompanionSettingsTheme.CuteFont;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Width = CardWidth + 16;
        SizeToContent = SizeToContent.Height;
        var panel = new DockPanel();
        var inbox = new TextBlock
        {
            Text = "收件箱",
            FontSize = 14,
            Foreground = new SolidColorBrush(Ink),
            Background = new SolidColorBrush(Cream),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(2, 2, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = Cursors.Hand
        };
        inbox.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            openInbox();
        };
        DockPanel.SetDock(inbox, Dock.Bottom);
        panel.Children.Add(inbox);
        panel.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = new Border { Padding = new Thickness(6), Child = panel };
        SourceInitialized += (_, _) => ApplyNoActivateStyle();
        LocationChanged += (_, _) => ApplyNoActivateStyle();
    }

    internal void Sync()
    {
        var show = queue.Visible.Count > 0 && TaskNoticeQueue.ShouldShowOverlay(CompanionNative.IsFullscreen(), showOnFullscreen());
        if (!show)
        {
            if (IsVisible)
                Hide();
            return;
        }

        var today = DateTime.Today;
        if (!ReferenceEquals(displayed, queue.Visible) || displayedDate != today)
        {
            displayed = queue.Visible;
            displayedDate = today;
            stack.Children.Clear();
            foreach (var card in displayed)
                stack.Children.Add(CreateCard(card));
        }
        PositionOnPrimaryWorkArea();
        if (!IsVisible)
            Show();
        else
            ApplyNoActivateStyle();
        Topmost = true;
    }

    internal void CloseOverlay()
    {
        try { Close(); } catch { }
    }

    private UIElement CreateCard(TaskNotice card)
    {
        var body = new StackPanel();
        var header = new DockPanel();
        var result = new TextBlock { Text = card.Status, FontSize = 15, Foreground = new SolidColorBrush(Accent) };
        DockPanel.SetDock(result, Dock.Right);
        header.Children.Add(result);
        header.Children.Add(new TextBlock { Text = card.Source ?? card.Tool, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 17, Foreground = new SolidColorBrush(Ink) });
        body.Children.Add(header);
        if (!string.IsNullOrEmpty(card.TaskTitle ?? card.ProjectName))
        {
            body.Children.Add(new TextBlock
            {
                Text = card.TaskTitle ?? card.ProjectName,
                FontSize = 15,
                Foreground = new SolidColorBrush(Ink),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        body.Children.Add(new TextBlock
        {
            Text = TaskNotice.LocalTime(card.CreatedAt),
            FontSize = 13,
            Margin = new Thickness(0, 2, 0, 0),
            Foreground = new SolidColorBrush(SoftInk)
        });

        var fill = new SolidColorBrush(Cream);
        var border = new Border
        {
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(2, 0, 2, 6),
            Background = fill,
            BorderBrush = new SolidColorBrush(Outline),
            BorderThickness = new Thickness(1.5),
            Child = body,
            Cursor = Cursors.Hand,
            Focusable = false,
            Effect = new DropShadowEffect
            {
                Color = CompanionBubble.HairBlue,
                BlurRadius = 12,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.16
            }
        };
        border.MouseEnter += (_, _) => fill.Color = CreamHover;
        border.MouseLeave += (_, _) => fill.Color = Cream;
        border.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            dismiss(card.Id);
        };
        return border;
    }

    private void PositionOnPrimaryWorkArea()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        Rect area;
        if (CompanionNative.TryGetPrimaryMonitorWorkArea(out var primary))
            area = new Rect(primary.Left / dpi.DpiScaleX, primary.Top / dpi.DpiScaleY, (primary.Right - primary.Left) / dpi.DpiScaleX, (primary.Bottom - primary.Top) / dpi.DpiScaleY);
        else
            area = SystemParameters.WorkArea;
        MaxHeight = Math.Max(1, area.Height - 2 * EdgeMargin);
        Left = area.Left + EdgeMargin;
        Top = area.Top + EdgeMargin;
    }

    private void ApplyNoActivateStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;
        CompanionNative.SetStyle(hwnd, -20, new IntPtr(CompanionNative.GetStyle(hwnd, -20).ToInt64() | 0x08000000L | 0x80L));
    }
}
