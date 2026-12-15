using BigBlueFish.DesktopHooks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private Window? workbench;
    private AgentTaskStore? agents;
    private DateTime nextCheck, nextMotion;
    private int motionPriority;
    private string? motion;
    private DateTime motionDeadline;
    private readonly Dictionary<(string,string),string> liveMessages = new();

    private AgentTaskStore Agents(TaskNoticeStore notices) =>
        agents ??= new AgentTaskStore(Path.Combine(notices.DirectoryPath, "agent-active.json"), notices);

    private AgentUpdate RecordReport(string source, string id, string title, string status, string? project,
        string? message, TaskNoticeSessionKey? session)
    {
        var notices = OpenTaskNoticeStore();
        var result = Agents(notices).Report(source,id,title,status,project,message,session,
            preferences.SaveTaskSummaries,preferences.McpTaskNotices);
        if (result.Accepted)
        {
            var key = (source.ToUpperInvariant(),id);
            if (AgentTaskStore.Terminal(status)) liveMessages.Remove(key);
            else if (message != null) liveMessages[key] = message;
            if (result.Notify && !TaskNoticesMuted) QueueAgentMotion(status);
            RefreshTaskNotices();
        }
        return result;
    }

    private void QueueAgentMotion(string status)
    {
        if (!preferences.AgentAnimations || TaskNoticesMuted || PuppetActive || hiddenByUser || fullscreenHidden) return;
        var (rank, action) = status switch
        {
            "waiting_user" => (4,"工作状态-思考冒泡"),
            "failed" => (3,"工作状态-垂头叹气冒汗"),
            "interrupted" => (3,"点击回应-傲娇生气"),
            "completed" => (2,"工作状态-雀跃庆祝"),
            "ended" => (2,"工作状态-清点归档"),
            "running" => (1,"工作状态-忙碌点按"),
            _ => (0,"")
        };
        if (rank == 0 || rank < motionPriority) return;
        motionPriority = rank;
        motion = action;
        motionDeadline = DateTime.UtcNow.AddSeconds(30);
    }

    private void TickAgents(DateTime now)
    {
        if (agents == null || companionClosed || exitAnimation) return;
        if (now >= nextCheck)
        {
            nextCheck = now.AddSeconds(15);
            try
            {
                if (agents.Expire() || workbench != null) TaskNoticesChanged?.Invoke();
            }
            catch (IOException error) { taskNoticeError = error.Message; }
            catch (UnauthorizedAccessException error) { taskNoticeError = error.Message; }
            if (preferences.McpTaskNotices && now >= nextMotion && agents.Active.Any(t => t.Status == "running") &&
                !agents.Active.Any(t => t.Status == "waiting_user"))
            {
                QueueAgentMotion("running");
                nextMotion = now.AddMinutes(2);
            }
        }
        if (motion == null) return;
        if (now < motionDeadline && preferences.AgentAnimations && !TaskNoticesMuted && !PuppetActive &&
            !hiddenByUser && !fullscreenHidden && (motionPriority != 1 || agents.Active.Any(t => t.Status == "running"))
            && (motionPriority != 4 || agents.Active.Any(t => t.Status == "waiting_user")))
        {
            if (dragging || animationPhase != "Idle" || AgentQuestionOpen || bubble.IsVisible) return;
            TryWorkAction(motion);
        }
        motion = null;
        motionPriority = 0;
    }

    private sealed record WorkRow(string Source, string Project, string Title, string Status, string Time, string Summary, bool Active)
    {
        public string Section => Active ? "进行中与待处理" : "最近任务";
        public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "未命名任务" : Title;
        public string Detail => string.Join("  ·  ", new[] { Source, Project == Title ? "" : Project, Time }.Where(x => !string.IsNullOrWhiteSpace(x)));
        public Visibility SummaryVisibility => string.IsNullOrWhiteSpace(Summary) ? Visibility.Collapsed : Visibility.Visible;
        public ImageSource? Brand => Source.ToUpperInvariant() switch
        {
            "CODEX" => CompanionBrandIcons.Source(CompanionBrand.Codex),
            "CURSOR" or "GROK BUILD" => CompanionBrandIcons.Source(CompanionBrand.Cursor),
            "GEMINI" or "ANTIGRAVITY" => CompanionBrandIcons.Source(CompanionBrand.Gemini),
            _ => null
        };
        public string BrandFallback => string.IsNullOrWhiteSpace(Source) ? "·" : Source.Trim()[..1].ToUpperInvariant();
        public Brush BadgeBackground => Status switch
        {
            "运行中" => WorkBrush(0xEEF5FF), "等待确认" => WorkBrush(0xFFF8E8),
            "已完成" => WorkBrush(0xE8F7F1), "未能完成" => WorkBrush(0xFDF0F0), _ => WorkBrush(0xF3F5F9)
        };
        public Brush BadgeForeground => Status switch
        {
            "运行中" => WorkBrush(0x506098), "等待确认" => WorkBrush(0x8A7040),
            "已完成" => WorkBrush(0x3D7A62), "未能完成" => WorkBrush(0x9A5560), _ => WorkBrush(0x5A6B80)
        };
    }

    private static Brush WorkBrush(uint rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private static DataTemplate WorkbenchTaskTemplate()
    {
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, WorkBrush(0xFFFBF4));
        frame.SetValue(Border.BorderBrushProperty, WorkBrush(0xDDE7F7));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        frame.SetValue(Border.PaddingProperty, new Thickness(12, 9, 12, 9));
        frame.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 6));
        var line = new FrameworkElementFactory(typeof(DockPanel));
        frame.AppendChild(line);

        var tile = new FrameworkElementFactory(typeof(Border));
        tile.SetValue(DockPanel.DockProperty, Dock.Left);
        tile.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        tile.SetValue(Border.BackgroundProperty, WorkBrush(0xF3F6FC));
        tile.SetValue(FrameworkElement.WidthProperty, 36d);
        tile.SetValue(FrameworkElement.HeightProperty, 36d);
        tile.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        tile.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 10, 0));
        line.AppendChild(tile);
        var iconLayer = new FrameworkElementFactory(typeof(Grid));
        tile.AppendChild(iconLayer);
        var mark = new FrameworkElementFactory(typeof(TextBlock), "BrandFallback");
        mark.SetBinding(TextBlock.TextProperty, new Binding(nameof(WorkRow.BrandFallback)));
        mark.SetValue(TextBlock.ForegroundProperty, WorkBrush(0x506098));
        mark.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        mark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        mark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        mark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        iconLayer.AppendChild(mark);
        var image = new FrameworkElementFactory(typeof(System.Windows.Controls.Image));
        image.SetBinding(System.Windows.Controls.Image.SourceProperty, new Binding(nameof(WorkRow.Brand)));
        image.SetValue(FrameworkElement.WidthProperty, 20d);
        image.SetValue(FrameworkElement.HeightProperty, 20d);
        image.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        image.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        iconLayer.AppendChild(image);

        var badge = new FrameworkElementFactory(typeof(Border));
        badge.SetValue(DockPanel.DockProperty, Dock.Right);
        badge.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        badge.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 2, 0, 0));
        badge.SetValue(Border.PaddingProperty, new Thickness(9, 3, 9, 4));
        badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        badge.SetBinding(Border.BackgroundProperty, new Binding(nameof(WorkRow.BadgeBackground)));
        line.AppendChild(badge);
        var status = new FrameworkElementFactory(typeof(TextBlock));
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(WorkRow.Status)));
        status.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(WorkRow.BadgeForeground)));
        status.SetValue(TextBlock.FontSizeProperty, 12d);
        status.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        badge.AppendChild(status);

        var body = new FrameworkElementFactory(typeof(StackPanel));
        line.AppendChild(body);
        void Add(string property, double size, uint color, bool bold, int margin)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(property));
            text.SetValue(TextBlock.FontSizeProperty, size);
            text.SetValue(TextBlock.ForegroundProperty, WorkBrush(color));
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(FrameworkElement.MarginProperty, new Thickness(0, margin, 0, 0));
            if (bold) text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            if (property == nameof(WorkRow.Summary))
                text.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(WorkRow.SummaryVisibility)));
            text.SetBinding(FrameworkElement.ToolTipProperty, new Binding(property));
            body.AppendChild(text);
        }
        Add(nameof(WorkRow.DisplayTitle), 14, 0x506098, true, 0);
        Add(nameof(WorkRow.Detail), 12, 0x415472, false, 2);
        Add(nameof(WorkRow.Summary), 12, 0x506098, false, 3);
        var template = new DataTemplate { VisualTree = frame };
        var fallback = new DataTrigger { Binding = new Binding(nameof(WorkRow.Brand)), Value = null };
        fallback.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "BrandFallback"));
        template.Triggers.Add(fallback);
        return template;
    }

    private void OpenWorkbench()
    {
        if (!preferences.AgentWorkbenchEnabled || companionClosed || exitAnimation) return;
        if (workbench != null)
        {
            if (workbench.WindowState == WindowState.Minimized) workbench.WindowState = WindowState.Normal;
            workbench.Activate();
            return;
        }
        if (!UpdateTaskNoticeStore(store => { Agents(store); return true; }))
        {
            MessageBox.Show(taskNoticeError, "工作台");
            return;
        }
        var root = new DockPanel
        {
            Background = Brushes.Transparent, LastChildFill = true
        };
        var top = new StackPanel { Margin = new Thickness(22, 15, 22, 0) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        TextBlock Label(string value, double size, uint ink, bool bold = false) => new()
        {
            Text = value, FontSize = size, Foreground = WorkBrush(ink),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };
        var heading = Label("鱼鱼的工作台", 27, 0x6B83AC, true);
        top.Children.Add(heading);
        var subtitle = Label("看谁在跑、哪些任务在等你", 13, 0x415472);
        subtitle.Margin = new Thickness(0, 3, 0, 12);
        top.Children.Add(subtitle);

        var metrics = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 12) };
        top.Children.Add(metrics);
        TextBlock Metric(string label, string symbol, uint background, uint ink)
        {
            var frame = new Border
            {
                Background = WorkBrush(background), CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, 0, metrics.Children.Count == 3 ? 0 : 8, 0),
                Padding = new Thickness(11, 8, 10, 8)
            };
            var body = new DockPanel();
            var icon = Label(symbol, 17, ink, true);
            icon.Margin = new Thickness(7, 0, 0, 0);
            DockPanel.SetDock(icon, Dock.Right);
            body.Children.Add(icon);
            var words = new StackPanel();
            words.Children.Add(Label(label, 12, ink, true));
            var count = Label("0", 24, 0x506098, true);
            count.Tag = label;
            words.Children.Add(count);
            body.Children.Add(words);
            frame.Child = body;
            metrics.Children.Add(frame);
            return count;
        }
        var runningCount = Metric("运行中", "▶", 0xEEF5FF, 0x506098);
        var waitingCount = Metric("等待确认", "!", 0xFFF8E8, 0x8A7040);
        var unknownCount = Metric("状态未知", "?", 0xF3F5F9, 0x5A6B80);
        var doneCount = Metric("今日完成", "✓", 0xE8F7F1, 0x3D7A62);
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
        top.Children.Add(toolbar);
        var taskArea = new Grid { Margin = new Thickness(20, 0, 15, 12) };
        root.Children.Add(taskArea);
        var rows = new ListBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            ItemTemplate = WorkbenchTaskTemplate()
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(rows, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizingWhenGrouping(rows, true);
        VirtualizingPanel.SetVirtualizationMode(rows, VirtualizationMode.Recycling);
        var containers = new Style(typeof(ListBoxItem));
        containers.Setters.Add(new Setter(System.Windows.Controls.Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        containers.Setters.Add(new Setter(System.Windows.Controls.Control.PaddingProperty, new Thickness(0)));
        rows.ItemContainerStyle = containers;
        var section = new FrameworkElementFactory(typeof(TextBlock));
        section.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        section.SetValue(TextBlock.FontSizeProperty, 15d);
        section.SetValue(TextBlock.ForegroundProperty, WorkBrush(0x6B83AC));
        section.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        section.SetValue(FrameworkElement.MarginProperty, new Thickness(1, 9, 0, 6));
        rows.GroupStyle.Add(new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = section } });
        taskArea.Children.Add(rows);
        var empty = Label("", 14, 0x415472);
        empty.Margin = new Thickness(1, 16, 0, 10);
        empty.VerticalAlignment = VerticalAlignment.Top;
        empty.IsHitTestVisible = false;
        taskArea.Children.Add(empty);
        var activity = Label("", 12, 0x415472);
        activity.Margin = new Thickness(1, 3, 0, 0);
        top.Children.Add(activity);
        ComboBox Filter(string label)
        {
            var pick = new ComboBox { Width = 116, MinHeight = 29, Margin = new Thickness(0,0,8,5), ToolTip = label, Tag = label };
            toolbar.Children.Add(pick);
            return pick;
        }
        var sources = Filter("全部工具");
        var projects = Filter("全部项目");
        var states = Filter("全部状态");
        var history = new Button { Content = "查看全部历史", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0,0,8,5) };
        var mute = new Button { Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0,0,0,5) };
        history.Click += (_,_) => OpenTaskNoticeInbox();
        mute.Click += (_,_) => ToggleTaskNoticeMute();
        toolbar.Children.Add(history);
        toolbar.Children.Add(mute);
        AttachCodexControlPanel(root, toolbar);
        var window = new Window
        {
            Title = "鱼鱼的工作台", Width = Math.Min(970,SystemParameters.WorkArea.Width-32),
            Height = Math.Min(620,SystemParameters.WorkArea.Height-32), MinWidth = 580, MinHeight = 390,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            FontSize = 13, Content = CompanionSettingsTheme.Scene(root)
        };
        CompanionSettingsTheme.Apply(window, window.Title);
        workbench = window;
        WorkRow[] data = [];
        WorkRow[] displayed = [];
        void Apply()
        {
            bool Pass(ComboBox pick,string value) => pick.SelectedIndex <= 0 || Equals(pick.SelectedItem,value);
            var filtered = data.Where(r => Pass(sources,r.Source) && Pass(projects,r.Project) && Pass(states,r.Status)).ToArray();
            if (rows.ItemsSource == null || !displayed.SequenceEqual(filtered))
            {
                displayed = filtered;
                var view = new ListCollectionView(displayed);
                view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(WorkRow.Section)));
                rows.ItemsSource = view;
            }
            empty.Text = data.Length == 0 ? "还没有任务记录。客户端上报后会出现在这里。" : "没有符合当前筛选的任务。";
            empty.Visibility = filtered.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            activity.Text = filtered.Any(r => r.Active) ? "有任务在进行，等待确认的任务置顶。" :
                data.Any(r => r.Active) ? "当前筛选未显示进行中的任务。" : "目前没有进行中的任务。";
        }
        void Fill(ComboBox pick, IEnumerable<string> values)
        {
            var selected = pick.SelectedItem;
            var options = values.Where(x => x.Length != 0).Distinct().Order().Prepend((string)pick.Tag).ToArray();
            if (pick.Items.Cast<string>().SequenceEqual(options)) return;
            pick.ItemsSource = options;
            pick.SelectedItem = selected;
            if (pick.SelectedIndex < 0) pick.SelectedIndex = 0;
        }
        void Refresh()
        {
            var current = agents!.Active;
            var past = taskNoticeStore!.Items.Where(t => AgentTaskStore.Terminal(AgentTaskStore.Code(t.Status))).ToList();
            void ShowCount(TextBlock count, int value)
            {
                count.Text = value.ToString();
                System.Windows.Automation.AutomationProperties.SetName(count, $"{count.Tag} {value}");
            }
            ShowCount(runningCount, current.Count(t => t.Status == "running"));
            ShowCount(waitingCount, current.Count(t => t.Status == "waiting_user"));
            ShowCount(unknownCount, current.Count(t => t.Status == "unknown"));
            ShowCount(doneCount, past.Count(t => t.Status == "已完成" && t.CreatedAt.LocalDateTime.Date == DateTime.Today));
            data = current.OrderByDescending(t => t.Status == "waiting_user").ThenByDescending(t => t.Updated)
                .Select(t => new WorkRow(t.Source,t.Project ?? "",t.Title,AgentTaskStore.Labels[t.Status],
                    t.Status == "unknown" ? TaskNotice.LocalTime(t.Updated) : $"已用 {Math.Max(0,(int)(DateTimeOffset.UtcNow-t.Started).TotalMinutes)} 分钟",
                    liveMessages.GetValueOrDefault((t.Source.ToUpperInvariant(),t.Id)) ?? t.Message ?? "", true))
                .Concat(past.Select(t => new WorkRow(t.Source ?? t.Tool,t.ProjectName ?? "",t.TaskTitle ?? t.ProjectName ?? "",
                    t.Status == "结束了" ? "结果未知" : t.Status,TaskNotice.LocalTime(t.CreatedAt),t.Summary ?? "", false))).ToArray();
            Fill(sources,data.Select(r => r.Source));
            Fill(projects,data.Select(r => r.Project));
            Fill(states,data.Select(r => r.Status));
            mute.Content = TaskNoticeMuteLabel;
            Apply();
        }
        foreach (var pick in new[] { sources, projects, states }) pick.SelectionChanged += (_,_) => Apply();
        TaskNoticesChanged += Refresh;
        window.Closed += (_,_) => { TaskNoticesChanged -= Refresh; workbench = null; };
        Refresh();
        window.Show();
    }
}
