using BigBlueFish.DesktopHooks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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

    private sealed record WorkRow(string Source, string Project, string Title, string Status, string Time, string Summary);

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
        var root = new DockPanel { Margin = new Thickness(20) };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = "鱼鱼的工作台", Foreground = Brushes.MidnightBlue, FontSize = 26 });
        var counts = new TextBlock { FontSize = 18, Foreground = Brushes.SteelBlue, Margin = new Thickness(0,10,0,12) };
        top.Children.Add(counts);
        var toolbar = new WrapPanel { Margin = new Thickness(0,0,0,12) };
        top.Children.Add(toolbar);
        var rows = new ListView { Background = Brushes.FloralWhite, BorderBrush = Brushes.LightSteelBlue };
        var grid = new GridView();
        foreach (var (header, field, width) in new[] { ("工具","Source",98),("项目","Project",120),("任务","Title",204),
            ("状态","Status",105),("时间","Time",130),("摘要","Summary",230) })
            grid.Columns.Add(new GridViewColumn { Header = header, Width = width, DisplayMemberBinding = new System.Windows.Data.Binding(field) });
        rows.View = grid;
        root.Children.Add(rows);
        ComboBox Filter(string label)
        {
            var pick = new ComboBox { Width = 130, Margin = new Thickness(0,0,8,5), ToolTip = label, Tag = label };
            toolbar.Children.Add(pick);
            return pick;
        }
        var sources = Filter("全部工具");
        var projects = Filter("全部项目");
        var states = Filter("全部状态");
        var history = new Button { Content = "查看全部历史", Margin = new Thickness(0,0,8,5) };
        var mute = new Button { Margin = new Thickness(0,0,0,5) };
        history.Click += (_,_) => OpenTaskNoticeInbox();
        mute.Click += (_,_) => ToggleTaskNoticeMute();
        toolbar.Children.Add(history);
        toolbar.Children.Add(mute);
        var window = new Window
        {
            Title = "鱼鱼的工作台", Width = Math.Min(970,SystemParameters.WorkArea.Width-32),
            Height = Math.Min(580,SystemParameters.WorkArea.Height-32), MinWidth = 580, MinHeight = 340,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = CompanionSettingsTheme.CuteFont,
            FontSize = 16, Content = CompanionSettingsTheme.Scene(root)
        };
        CompanionSettingsTheme.Apply(window, window.Title);
        workbench = window;
        WorkRow[] data = [];
        void Apply()
        {
            bool Pass(ComboBox pick,string value) => pick.SelectedIndex <= 0 || Equals(pick.SelectedItem,value);
            rows.ItemsSource = data.Where(r => Pass(sources,r.Source) && Pass(projects,r.Project) && Pass(states,r.Status)).ToList();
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
            counts.Text = $"运行中 {current.Count(t => t.Status == "running")}     等待确认 {current.Count(t => t.Status == "waiting_user")}     状态未知 {current.Count(t => t.Status == "unknown")}     今日完成 {past.Count(t => t.Status == "已完成" && t.CreatedAt.LocalDateTime.Date == DateTime.Today)}";
            data = current.OrderByDescending(t => t.Status == "waiting_user").ThenByDescending(t => t.Updated)
                .Select(t => new WorkRow(t.Source,t.Project ?? "",t.Title,AgentTaskStore.Labels[t.Status],
                    t.Status == "unknown" ? TaskNotice.LocalTime(t.Updated) : $"已用 {Math.Max(0,(int)(DateTimeOffset.UtcNow-t.Started).TotalMinutes)} 分钟",
                    liveMessages.GetValueOrDefault((t.Source.ToUpperInvariant(),t.Id)) ?? t.Message ?? ""))
                .Concat(past.Select(t => new WorkRow(t.Source ?? t.Tool,t.ProjectName ?? "",t.TaskTitle ?? t.ProjectName ?? "",
                    t.Status == "结束了" ? "结果未知" : t.Status,TaskNotice.LocalTime(t.CreatedAt),t.Summary ?? ""))).ToArray();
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
