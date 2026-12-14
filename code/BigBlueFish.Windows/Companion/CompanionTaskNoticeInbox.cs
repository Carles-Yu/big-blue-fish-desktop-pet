using BigBlueFish.DesktopHooks;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private Window? taskNoticeInbox;

    private void OpenTaskNoticeInbox()
    {
        if (companionClosed || exitAnimation || exitReady)
            return;
        if (taskNoticeInbox != null)
        {
            if (taskNoticeInbox.WindowState == WindowState.Minimized)
                taskNoticeInbox.WindowState = WindowState.Normal;
            taskNoticeInbox.Activate();
            return;
        }

        UpdateTaskNoticeStore(_ => true);
        var root = new DockPanel { Margin = new Thickness(18, 12, 18, 16) };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(controls, Dock.Top);
        root.Children.Add(controls);
        var unread = new RadioButton { Content = "未读", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var all = new RadioButton { Content = "全部", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var readAll = new Button { Content = "全部标为已读", Padding = new Thickness(12, 5, 12, 5) };
        controls.Children.Add(unread);
        controls.Children.Add(all);
        controls.Children.Add(readAll);
        var detail = new Button { Content = "查看详情", Margin = new Thickness(8,0,0,0) };
        var board = new Button { Content = "工作台", Margin = new Thickness(8,0,0,0) };
        board.Click += (_,_) => OpenWorkbench();
        controls.Children.Add(board);
        controls.Children.Add(detail);
        var status = new TextBlock { Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(status, Dock.Top);
        root.Children.Add(status);

        var list = new ListView
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xFB, 0xF4)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE1, 0xE8, 0xF5)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x41, 0x54, 0x72))
        };
        root.Children.Add(list);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        var columns = new GridView { AllowsColumnReorder = false };
        list.View = columns;
        columns.Columns.Add(new GridViewColumn { Header = "工具", Width = 72, DisplayMemberBinding = new Binding(nameof(NoticeRow.Tool)) });
        columns.Columns.Add(new GridViewColumn { Header = "项目", Width = 166, DisplayMemberBinding = new Binding(nameof(NoticeRow.Project)) });
        columns.Columns.Add(new GridViewColumn { Header = "状态", Width = 76, DisplayMemberBinding = new Binding(nameof(NoticeRow.Status)) });
        columns.Columns.Add(new GridViewColumn { Header = "本地时间", Width = 122, DisplayMemberBinding = new Binding(nameof(NoticeRow.Time)) });
        columns.Columns.Add(new GridViewColumn { Header = "已读状态", Width = 68, DisplayMemberBinding = new Binding(nameof(NoticeRow.Read)) });
        var sessionColumn = new GridViewColumn { Header = "会话", Width = 165, DisplayMemberBinding = new Binding(nameof(NoticeRow.Session)) };

        var window = new Window
        {
            Title = "任务通知",
            Width = Math.Min(740, SystemParameters.WorkArea.Width - 32),
            Height = Math.Min(490, SystemParameters.WorkArea.Height - 32),
            MinWidth = 390,
            MinHeight = 250,
            FontSize = 15,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = CompanionSettingsTheme.Scene(root)
        };
        CompanionSettingsTheme.Apply(window, "任务通知");
        taskNoticeInbox = window;
        TaskNoticesChanged += Refresh;
        window.Closed += (_, _) =>
        {
            TaskNoticesChanged -= Refresh;
            taskNoticeInbox = null;
        };
        unread.Checked += (_, _) => Refresh();
        all.Checked += (_, _) => Refresh();
        readAll.Click += (_, _) => MarkAllTaskNoticesRead();
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(list, source) is ListViewItem { DataContext: NoticeRow row })
                ReadRow(row);
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || list.SelectedItem is not NoticeRow row)
                return;
            e.Handled = true;
            ReadRow(row);
        };
        Refresh();
        window.Show();
        window.Activate();

        string? selectedId = null;
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is NoticeRow selected) selectedId = selected.Id; };
        detail.Click += (_, _) =>
        {
            if (selectedId != null && taskNoticeStore?.Items.FirstOrDefault(x => x.Id == selectedId) is { } entry)
                MessageBox.Show(taskNoticeInbox!, string.Join(Environment.NewLine, new[] { entry.Source ?? entry.Tool, entry.ProjectName,
                    entry.TaskTitle, entry.Status, entry.CreatedAt.ToLocalTime().ToString("g"), entry.Summary ?? "未保存摘要" }.Distinct()), "任务详情");
            else MessageBox.Show("请在全部通知中选择一条记录。");
        };

        void ReadRow(NoticeRow row) => ReadTaskNotice(row.Id,
            taskNoticeOverlay?.IsVisible == true && taskNoticeQueue.Visible.Any(item => item.Id == row.Id));

        void Refresh()
        {
            board.Visibility = preferences.AgentWorkbenchEnabled ? Visibility.Visible : Visibility.Collapsed;
            var history = taskNoticeStore?.Items ?? [];
            var rows = history.Where(item => all.IsChecked == true || !item.Read).Select(item => new NoticeRow(
                item.Id, item.Source ?? item.Tool, item.ProjectName ?? "", item.Status, TaskNotice.LocalTime(item.CreatedAt),
                item.Read ? "已读" : "未读", item.SessionKey?.ShortLabel)).ToArray();
            if (rows.Any(row => row.Session != null))
            {
                if (!columns.Columns.Contains(sessionColumn))
                    columns.Columns.Add(sessionColumn);
            }
            else
                columns.Columns.Remove(sessionColumn);
            list.ItemsSource = rows;
            readAll.IsEnabled = history.Any(item => !item.Read);
            status.Text = !string.IsNullOrEmpty(taskNoticeError) ? taskNoticeError
                : rows.Length > 0 ? "" : all.IsChecked == true ? "暂无任务通知" : "暂无未读任务通知";
            status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private sealed record NoticeRow(string Id, string Tool, string Project, string Status, string Time, string Read, string? Session);
}
