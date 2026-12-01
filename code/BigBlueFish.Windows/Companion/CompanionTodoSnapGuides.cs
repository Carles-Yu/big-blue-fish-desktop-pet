using BigBlueFish.Todos;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BigBlueFish.Windows;

internal interface ICompanionTodoSnapHost
{
    void WhileDragging(CompanionTodoNote note, double left, double top, double width, double height, bool alt, out double snappedLeft, out double snappedTop);
    void EndDrag(CompanionTodoNote note);
}

// Thin alignment lines shown only while a note is snapped. Never activates, never appears in Alt+Tab, never blocks clicks.
internal sealed class CompanionTodoSnapGuides : Window
{
    private readonly Canvas canvas = new() { IsHitTestVisible = false };

    internal CompanionTodoSnapGuides()
    {
        Title = "蓝色大肥鱼 · 便签对齐线";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Focusable = false;
        Content = canvas;
        SourceInitialized += (_, _) => ApplyNoActivateStyle();
    }

    internal void ShowGuides(Rect area, IReadOnlyList<CompanionTodoSnap.SnapGuide> guides)
    {
        if (guides.Count == 0)
        {
            HideGuides();
            return;
        }
        Left = area.Left;
        Top = area.Top;
        Width = Math.Max(1, area.Width);
        Height = Math.Max(1, area.Height);
        canvas.Children.Clear();
        var brush = new SolidColorBrush(CompanionBubble.HairBlue);
        foreach (var guide in guides)
        {
            var line = new Line
            {
                Stroke = brush,
                StrokeThickness = 1,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            if (guide.Vertical)
            {
                line.X1 = line.X2 = guide.Position - area.Left;
                line.Y1 = 0;
                line.Y2 = Height;
            }
            else
            {
                line.Y1 = line.Y2 = guide.Position - area.Top;
                line.X1 = 0;
                line.X2 = Width;
            }
            canvas.Children.Add(line);
        }
        if (!IsVisible) Show();
        ApplyNoActivateStyle();
    }

    internal void HideGuides()
    {
        canvas.Children.Clear();
        if (IsVisible) Hide();
    }

    private void ApplyNoActivateStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT
        long style = CompanionNative.GetStyle(hwnd, -20).ToInt64();
        CompanionNative.SetStyle(hwnd, -20, new IntPtr(style | 0x08000000L | 0x80L | 0x20L));
    }
}
