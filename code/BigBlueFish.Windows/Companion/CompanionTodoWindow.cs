using BigBlueFish.Todos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private Action<string>? focusTodo;
    private Action? updateTodoDates;
    private Window? todoWindow;

    private void OpenTodoWindow()
    {
        if (exitAnimation || companionClosed || exitReady) return;
        StartTodoNotes();
        if (todoWindow != null)
        {
            if (todoWindow.WindowState == WindowState.Minimized) todoWindow.WindowState = WindowState.Normal;
            todoWindow.Activate();
            return;
        }
        var store = todoStore;
        if (store == null)
        {
            MessageBox.Show(todoStoreError.Length > 0 ? todoStoreError : "待办数据目录无法使用。", "鱼鱼的待办");
            return;
        }

        string filter = "open"; // open | completed | memo | all
        string? editingId = null;

        var root = new Grid { Margin = new Thickness(18, 12, 18, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new TextBlock { Text = "鱼鱼的待办", FontSize = 27, Foreground = Brushes.MidnightBlue });
        header.Children.Add(Note("手动新建、修改与勾选待办，并定位到桌面便签；备忘录请在聊天角落用口令记下。"));
        var search = new TextBox { Width = 235, Padding = new Thickness(6), ToolTip = "搜索标题、正文、项目或子任务" };
        var projects = new ComboBox { Width = 165, Margin = new Thickness(12,0,0,0) };
        var filters = new WrapPanel { Margin = new Thickness(0,8,0,0) };
        filters.Children.Add(new TextBlock { Text = "搜索  ", VerticalAlignment = VerticalAlignment.Center });
        filters.Children.Add(search);
        filters.Children.Add(projects);
        header.Children.Add(filters);
        Grid.SetColumnSpan(header, 3);
        root.Children.Add(header);

        // Left: Filter tabs + item list
        var leftPanel = new Grid();
        leftPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftPanel.RowDefinitions.Add(new RowDefinition());

        var filterBar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var filterButtons = new Dictionary<string, Button>();
        var listHost = new StackPanel();
        var listScroll = new ScrollViewer { Content = listHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(listScroll, 1);
        leftPanel.Children.Add(filterBar);
        leftPanel.Children.Add(listScroll);
        Grid.SetRow(leftPanel, 1);
        root.Children.Add(leftPanel);

        // Right: Create / Edit form
        var formTitle = new TextBlock { Text = "新建待办", FontSize = 20, Foreground = new SolidColorBrush(Color.FromRgb(65, 86, 130)), Margin = new Thickness(0, 0, 0, 8) };
        var titleBox = new TextBox { FontSize = 16, Padding = new Thickness(8, 6, 8, 6), MaxLength = TodoStore.TitleLimit, Margin = new Thickness(0, 2, 0, 8) };
        AutomationProperties.SetAutomationId(titleBox, "fish-todo-title");

        var projectLabel = new TextBlock { Text = "项目（可选）", FontSize = 14, Foreground = Brushes.SlateGray };
        var projectBox = new TextBox { FontSize = 15, Padding = new Thickness(8, 6, 8, 6), MaxLength = TodoStore.ProjectLimit, Margin = new Thickness(0, 2, 0, 8) };

        var priorityLabel = new TextBlock { Text = "优先级", FontSize = 14, Foreground = Brushes.SlateGray };
        var priorityBox = new ComboBox { FontSize = 15, Margin = new Thickness(0, 2, 0, 8) };
        priorityBox.Items.Add(new ComboBoxItem { Content = "高", Tag = "high" });
        priorityBox.Items.Add(new ComboBoxItem { Content = "中", Tag = "medium" });
        priorityBox.Items.Add(new ComboBoxItem { Content = "低", Tag = "low" });
        priorityBox.SelectedIndex = 1;

        var dueLabel = new TextBlock { Text = "截止时间（可选，如 2026-12-01 或 2026-12-01 15:00）", FontSize = 14, Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap };
        var dueBox = new TextBox { FontSize = 15, Padding = new Thickness(8, 6, 8, 6), MaxLength = 40, Margin = new Thickness(0, 2, 0, 8) };

        var reminders = new WrapPanel { Margin = new Thickness(0,2,0,10) };
        var enabled = new CheckBox { Content = "到期提醒", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        var minutes = new ComboBox { ItemsSource = new[] { 0,10,30,60 }, SelectedItem = preferences.TodoAdvance };
        reminders.Children.Add(enabled);
        reminders.Children.Add(new TextBlock { Text = "   提前 ", VerticalAlignment = VerticalAlignment.Center });
        reminders.Children.Add(minutes);
        reminders.Children.Add(new TextBlock { Text = " 分钟", VerticalAlignment = VerticalAlignment.Center });
        var subtasksLabel = new TextBlock { Text = "子任务（可选，每行一项）", FontSize = 14, Foreground = Brushes.SlateGray };
        var subtasksBox = new TextBox { FontSize = 15, Padding = new Thickness(8, 6, 8, 6), AcceptsReturn = true, MinHeight = 76, MaxHeight = 130, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 8) };

        var bodyLabel = new TextBlock { Text = "正文（备忘内容）", FontSize = 14, Foreground = Brushes.SlateGray, Visibility = Visibility.Collapsed };
        var bodyBox = new TextBox { FontSize = 15, Padding = new Thickness(8, 6, 8, 6), AcceptsReturn = true, MinHeight = 96, MaxHeight = 180, MaxLength = TodoStore.BodyLimit, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 8), Visibility = Visibility.Collapsed };

        var formStatus = new TextBlock { FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(190, 72, 72)), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
        void ShowFormStatus(string msg)
        {
            formStatus.Text = msg;
            formStatus.Visibility = string.IsNullOrWhiteSpace(msg) ? Visibility.Collapsed : Visibility.Visible;
        }

        var saveButton = new Button { Content = "添加待办", Padding = new Thickness(16, 8, 16, 8) };
        AutomationProperties.SetAutomationId(saveButton, "fish-todo-save");
        var cancelEditButton = new Button { Content = "取消编辑", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };

        void ResetForm()
        {
            editingId = null;
            formTitle.Text = "新建待办";
            saveButton.Content = "添加待办";
            cancelEditButton.Visibility = Visibility.Collapsed;
            titleBox.Text = "";
            projectBox.Text = "";
            priorityBox.SelectedIndex = 1;
            reminders.Visibility = Visibility.Visible;
            enabled.IsChecked = true;
            minutes.SelectedItem = preferences.TodoAdvance;
            dueBox.Text = "";
            subtasksBox.Text = "";
            bodyBox.Text = "";
            projectLabel.Visibility = projectBox.Visibility = priorityLabel.Visibility = priorityBox.Visibility = dueLabel.Visibility = dueBox.Visibility = subtasksLabel.Visibility = subtasksBox.Visibility = Visibility.Visible;
            bodyLabel.Visibility = bodyBox.Visibility = Visibility.Collapsed;
            ShowFormStatus("");
        }

        void LoadIntoForm(TodoItem item)
        {
            editingId = item.Id;
            bool isMemo = item.Kind == TodoStore.MemoKind;
            formTitle.Text = isMemo ? "编辑备忘录" : "编辑待办";
            saveButton.Content = "保存修改";
            cancelEditButton.Visibility = Visibility.Visible;
            titleBox.Text = item.Title;
            projectBox.Text = item.Project ?? "";
            priorityBox.SelectedIndex = item.Priority switch { "high" => 0, "low" => 2, _ => 1 };
            reminders.Visibility = isMemo ? Visibility.Collapsed : Visibility.Visible;
            enabled.IsChecked = item.ReminderEnabled || item.Due == null;
            minutes.SelectedItem = item.AdvanceMinutes;
            dueBox.Text = item.Due ?? "";
            subtasksBox.Text = string.Join(Environment.NewLine, item.Subtasks.Select(t => t.Title));
            bodyBox.Text = item.Body ?? "";
            var todoVis = isMemo ? Visibility.Collapsed : Visibility.Visible;
            var memoVis = isMemo ? Visibility.Visible : Visibility.Collapsed;
            projectLabel.Visibility = projectBox.Visibility = priorityLabel.Visibility = priorityBox.Visibility = dueLabel.Visibility = dueBox.Visibility = subtasksLabel.Visibility = subtasksBox.Visibility = todoVis;
            bodyLabel.Visibility = bodyBox.Visibility = memoVis;
            ShowFormStatus("");
        }

        cancelEditButton.Click += (_, _) => ResetForm();

        saveButton.Click += (_, _) =>
        {
            try
            {
                var priority = (priorityBox.SelectedItem as ComboBoxItem)?.Tag as string ?? TodoStore.DefaultPriority;
                var subtaskLines = subtasksBox.Text.Replace("\r\n", "\n").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                if (editingId == null)
                    store.AddTodo(titleBox.Text, projectBox.Text, subtaskLines, priority, dueBox.Text, remind: enabled.IsChecked == true, advance: (int)minutes.SelectedItem);
                else
                    store.UpdateItem(editingId, titleBox.Text, projectBox.Text, subtaskLines, priority, dueBox.Text, bodyBox.Text, enabled.IsChecked == true, (int)minutes.SelectedItem);
                ResetForm();
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.IO.IOException)
            {
                ShowFormStatus(error.Message);
            }
        };

        var formButtons = new StackPanel { Orientation = Orientation.Horizontal };
        formButtons.Children.Add(saveButton);
        formButtons.Children.Add(cancelEditButton);

        var formStack = new StackPanel();
        formStack.Children.Add(formTitle);
        formStack.Children.Add(new TextBlock { Text = "标题（必填）", FontSize = 14, Foreground = Brushes.SlateGray });
        formStack.Children.Add(titleBox);
        formStack.Children.Add(projectLabel);
        formStack.Children.Add(projectBox);
        formStack.Children.Add(priorityLabel);
        formStack.Children.Add(priorityBox);
        formStack.Children.Add(dueLabel);
        formStack.Children.Add(dueBox);
        formStack.Children.Add(reminders);
        formStack.Children.Add(subtasksLabel);
        formStack.Children.Add(subtasksBox);
        formStack.Children.Add(bodyLabel);
        formStack.Children.Add(bodyBox);
        formStack.Children.Add(formStatus);
        formStack.Children.Add(formButtons);

        var formCard = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(221, 231, 247)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16),
            Child = new ScrollViewer { Content = formStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        Grid.SetRow(formCard, 1);
        Grid.SetColumn(formCard, 2);
        root.Children.Add(formCard);

        void RenderList()
        {
            foreach (var pair in filterButtons)
                pair.Value.Background = pair.Key == filter ? new SolidColorBrush(Color.FromRgb(220, 234, 255)) : Brushes.White;

            var project = projects.SelectedIndex > 0 ? projects.SelectedItem as string : null;
            foreach (var pair in filterButtons)
                pair.Value.Content = $"{pair.Value.Tag} {store.Query(pair.Key, project, search.Text).Count()}";
            var visible = store.Query(filter, project, search.Text).ToList();

            listHost.Children.Clear();
            if (visible.Count == 0)
            {
                listHost.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
                    CornerRadius = new CornerRadius(16),
                    Padding = new Thickness(18),
                    Child = new TextBlock
                    {
                        Text = filter switch
                        {
                            "open" => "目前没有未完成的待办。",
                            "completed" => "还没有已完成的待办。",
                            "memo" => "还没有备忘录，可以在聊天角落说「写进备忘录：…」。",
                            _ => "当前筛选下没有符合条件的待办。"
                        },
                        FontSize = 16, Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap
                    }
                });
                return;
            }

            foreach (var item in visible)
            {
                var cardBody = new StackPanel();
                var topRow = new DockPanel { LastChildFill = true };
                var check = new CheckBox { IsChecked = item.Completed, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 8, 0) };
                AutomationProperties.SetName(check, "勾选：" + item.Title);
                var itemId = item.Id;
                check.Click += (_, _) =>
                {
                    try { store.SetCompleted(itemId, check.IsChecked == true); }
                    catch (Exception error) when (error is ArgumentException or System.IO.IOException) { ShowFormStatus(error.Message); }
                };
                DockPanel.SetDock(check, Dock.Left);
                topRow.Children.Add(check);

                bool isMemo = item.Kind == TodoStore.MemoKind;
                var badge = new Border
                {
                    Background = new SolidColorBrush(isMemo
                        ? Color.FromRgb(138, 158, 198)
                        : item.Priority switch { "high" => Color.FromRgb(232, 120, 120), "low" => Color.FromRgb(150, 186, 160), _ => Color.FromRgb(111, 149, 217) }),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(7, 1, 7, 2),
                    Margin = new Thickness(8, 2, 0, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = isMemo ? "备忘" : TodoStore.PriorityLabel(item.Priority), FontSize = 13, Foreground = Brushes.White }
                };
                DockPanel.SetDock(badge, Dock.Right);
                topRow.Children.Add(badge);
                if (item.Pinned)
                {
                    var pinMark = new Border
                    {
                        Background = new SolidColorBrush(Color.FromRgb(111, 149, 217)),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(7, 1, 7, 2),
                        Margin = new Thickness(8, 2, 0, 0),
                        VerticalAlignment = VerticalAlignment.Top,
                        Child = new TextBlock { Text = "已钉", FontSize = 13, Foreground = Brushes.White }
                    };
                    DockPanel.SetDock(pinMark, Dock.Right);
                    topRow.Children.Add(pinMark);
                }

                topRow.Children.Add(new TextBlock
                {
                    Text = item.Title,
                    FontSize = 18,
                    Foreground = item.Completed ? Brushes.SlateGray : new SolidColorBrush(Color.FromRgb(53, 76, 129)),
                    TextWrapping = TextWrapping.Wrap,
                    TextDecorations = item.Completed ? TextDecorations.Strikethrough : null
                });
                cardBody.Children.Add(topRow);

                var meta = new[]
                {
                    item.Project,
                    store.DueDisplay(item.Due) is { } due ? "截止 " + due : null,
                    item.ReminderEnabled ? item.AdvanceMinutes > 0 && item.Due?.Length > 10 ? $"提前 {item.AdvanceMinutes} 分钟" : "已开启提醒" : null,
                    item.Source is { } source ? "来自 " + source : null
                }.Where(s => !string.IsNullOrEmpty(s)).ToArray();
                if (meta.Length > 0)
                    cardBody.Children.Add(new TextBlock
                    {
                        Text = string.Join(" · ", meta), FontSize = 14, Foreground = Brushes.SlateGray,
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(26, 4, 0, 0)
                    });

                if (!string.IsNullOrWhiteSpace(item.Body))
                    cardBody.Children.Add(new TextBlock
                    {
                        Text = item.Body, FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(75, 92, 124)),
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(26, 4, 0, 0)
                    });

                foreach (var sub in item.Subtasks)
                {
                    var subRow = new DockPanel { Margin = new Thickness(26, 4, 0, 0) };
                    var subId = sub.Id;
                    var subCheck = new CheckBox { IsChecked = sub.Done, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 6, 0) };
                    subCheck.Click += (_, _) =>
                    {
                        try { store.SetSubtask(itemId, subId, subCheck.IsChecked == true); }
                        catch (Exception error) when (error is ArgumentException or System.IO.IOException) { ShowFormStatus(error.Message); }
                    };
                    DockPanel.SetDock(subCheck, Dock.Left);
                    subRow.Children.Add(subCheck);
                    subRow.Children.Add(new TextBlock
                    {
                        Text = sub.Title, FontSize = 15, TextWrapping = TextWrapping.Wrap,
                        Foreground = sub.Done ? Brushes.SlateGray : new SolidColorBrush(Color.FromRgb(65, 85, 124)),
                        TextDecorations = sub.Done ? TextDecorations.Strikethrough : null
                    });
                    cardBody.Children.Add(subRow);
                }

                var rowActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 8, 0, 0) };
                Button SmallBtn(string label, Action onClick)
                {
                    var btn = new Button { Content = label, FontSize = 13, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
                    btn.Click += (_, _) => onClick();
                    return btn;
                }
                rowActions.Children.Add(SmallBtn(item.Pinned ? "取消钉住" : "钉在桌面", () =>
                {
                    try { store.SetPinned(itemId, !item.Pinned); }
                    catch (Exception error) when (error is ArgumentException or System.IO.IOException) { ShowFormStatus(error.Message); }
                }));
                if (item.Pinned)
                {
                    var blocked = SmallBtn("从桌面收起", () => { });
                    blocked.IsEnabled = false;
                    blocked.ToolTip = "请先取消钉住，再从桌面收起。";
                    rowActions.Children.Add(blocked);
                }
                else if (TodoStore.ShouldShowOnDesktop(item))
                {
                    rowActions.Children.Add(SmallBtn("从桌面收起", () =>
                    {
                        try { store.SetDismissedFromDesktop(itemId, true); }
                        catch (Exception error) when (error is ArgumentException or System.IO.IOException) { ShowFormStatus(error.Message); }
                    }));
                }
                else if (item.Kind == TodoStore.MemoKind || !item.Completed)
                {
                    rowActions.Children.Add(SmallBtn("贴到桌面", () =>
                    {
                        try { store.SetDismissedFromDesktop(itemId, false); }
                        catch (Exception error) when (error is ArgumentException or System.IO.IOException) { ShowFormStatus(error.Message); }
                    }));
                }
                rowActions.Children.Add(SmallBtn("定位便签", () => LocateTodoNote(itemId)));
                rowActions.Children.Add(SmallBtn("编辑", () => LoadIntoForm(item)));
                rowActions.Children.Add(SmallBtn("删除", () =>
                {
                    if (BigBlueFish.Deployment.ModernUI.Choice(todoWindow!, "删除便签", "删除「" + item.Title + "」？删除后无法恢复。", "删除", "取消") == 0)
                    {
                        if (editingId == itemId) ResetForm();
                        try { store.Delete(itemId); }
                        catch (Exception error) when (error is ArgumentException or System.IO.IOException) { ShowFormStatus(error.Message); }
                    }
                }));
                cardBody.Children.Add(rowActions);

                listHost.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(221, 231, 247)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(16),
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, 0, 0, 10),
                    Child = cardBody
                });
            }
        }

        foreach (var (key, label) in new[] { ("today","今日"), ("overdue","逾期"), ("future","未来"), ("open", "全部"), ("completed", "已完成"), ("memo", "备忘录") })
        {
            var btn = new Button { Content = label, Tag = label, FontSize = 14, Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(0, 0, 8, 0) };
            btn.Click += (_, _) => { filter = key; RenderList(); };
            filterButtons[key] = btn;
            filterBar.Children.Add(btn);
        }

        var w = new Window
        {
            Title = "鱼鱼的待办",
            Width = Math.Min(820, SystemParameters.WorkArea.Width - 32),
            Height = Math.Min(640, SystemParameters.WorkArea.Height - 32),
            MinWidth = 600,
            MinHeight = 460,
            FontFamily = CompanionSettingsTheme.CuteFont,
            FontSize = 18,
            ShowInTaskbar = true,
            Topmost = false,
            Background = Brushes.White,
            Content = CompanionSettingsTheme.Scene(root),
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        CompanionSettingsTheme.Apply(w, "鱼鱼的待办");
        saveButton.Style = (Style)w.FindResource("FishPrimaryButtonStyle");
        todoWindow = w;
        void RefreshProjects()
        {
            string? selected = projects.SelectedItem as string;
            projects.ItemsSource = new[] { "全部项目" }.Concat(store.Items.Select(t => t.Project).OfType<string>().Distinct().Order()).ToArray();
            projects.SelectedItem = selected;
            if (projects.SelectedIndex < 0) projects.SelectedIndex = 0;
            RenderList();
        }
        RefreshProjects();
        projects.SelectionChanged += (_,_) => RenderList();
        search.TextChanged += (_,_) => RenderList();
        updateTodoDates = RenderList;
        focusTodo = id =>
        {
            if (id == "") { filter = "open"; search.Text = ""; projects.SelectedIndex = 0; RenderList(); return; }
            if (store.Items.FirstOrDefault(t => t.Id == id) is not { } item) return;
            filter = "open";
            projects.SelectedIndex = 0;
            search.Text = item.Title;
            RenderList();
            LoadIntoForm(item);
            listScroll.ScrollToTop();
        };
        void OnStoreChanged() => Dispatcher.BeginInvoke(RefreshProjects);
        store.Changed += OnStoreChanged;
        w.Closed += (_, _) => { store.Changed -= OnStoreChanged; todoWindow = null; focusTodo = null; updateTodoDates = null; };
        RenderList();
        w.Show();
        w.Activate();
    }
}
