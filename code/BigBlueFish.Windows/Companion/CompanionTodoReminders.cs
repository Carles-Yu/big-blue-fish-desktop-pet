using BigBlueFish.Todos;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private TodoReminderService? reminderService;
    private DispatcherTimer? reminderTimer;
    private readonly Dictionary<string, TodoAlert> pendingAlerts = new();
    private Window? reminderPopup;
    private bool firstReminderCheck = true;
    private bool remindersBlocked;
    private bool reminderWriteError;

    private void StartTodoReminders(TodoStore store)
    {
        store.DefaultAdvance = preferences.TodoAdvance;
        reminderService = new TodoReminderService(store);
        store.Changed += CheckTodoReminders;
        reminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        reminderTimer.Tick += (_,_) => { CheckTodoReminders(); updateTodoDates?.Invoke(); };
        reminderTimer.Start();
        SystemEvents.PowerModeChanged += ReminderPowerChanged;
        SystemEvents.TimeChanged += ReminderTimeChanged;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, CheckTodoReminders);
    }

    private void StopTodoReminders()
    {
        if (todoStore != null) todoStore.Changed -= CheckTodoReminders;
        reminderTimer?.Stop();
        SystemEvents.PowerModeChanged -= ReminderPowerChanged;
        SystemEvents.TimeChanged -= ReminderTimeChanged;
        reminderPopup?.Close();
        reminderPopup = null;
        reminderService = null;
    }

    private void ReminderPowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(CheckTodoReminders);
    }

    private void ReminderTimeChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        TimeZoneInfo.ClearCachedData();
        CheckTodoReminders();
        updateTodoDates?.Invoke();
        QueueTodoRefresh();
    });

    private bool DeferReminders(bool fullscreen) => !preferences.TodoReminders ||
        preferences.TodoDeferQuiet && quietHours.Active || preferences.TodoDeferFullscreen && fullscreen;

    private void CheckTodoReminders()
    {
        if (reminderService == null || todoStore == null || companionClosed || exitAnimation) return;
        remindersBlocked = DeferReminders(CompanionNative.IsFullscreen());
        foreach (var alert in pendingAlerts.Values.ToArray())
            if (!todoStore.Items.Any(i => i.Id == alert.Id && i.Due == alert.Due && i.ReminderEnabled && !i.Completed))
                pendingAlerts.Remove(alert.Id);
        try
        {
            var time = TimeOnly.ParseExact(preferences.TodoDayTime, "HH:mm", CultureInfo.InvariantCulture);
            var batch = reminderService.Poll(remindersBlocked, preferences.TodoAtDue, time, firstReminderCheck && !preferences.TodoCatchUp);
            firstReminderCheck = false;
            reminderWriteError = false;
            foreach (var alert in batch) pendingAlerts[alert.Id] = alert;
            if (batch.Count > 0 && preferences.TodoAnimate) TryWorkAction("工作状态-清点归档");
        }
        catch (IOException error)
        {
            if (!reminderWriteError) ReportTodoProblem(error.Message);
            reminderWriteError = true;
        }
        RenderAlerts();
    }

    private void TryWorkAction(string id)
    {
        if (!companionReady || companionClosed || exitAnimation || dragging || PuppetActive || hiddenByUser ||
            fullscreenHidden || !IsVisible || AgentQuestionOpen || animationPhase != "Idle" || bubble.IsVisible) return;
        try { PlayAnimation(animationPolicy.Find(id), "External"); }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error.Message); }
    }

    private void RenderAlerts()
    {
        if (todoStore == null || reminderService == null) return;
        if (remindersBlocked || pendingAlerts.Count == 0)
        {
            reminderPopup?.Hide();
            return;
        }
        if (reminderPopup == null)
        {
            var popup = new Window
            {
                Title = "鱼鱼的提醒", Topmost = true, ShowActivated = false, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize, Width = Math.Min(365,SystemParameters.WorkArea.Width),
                SizeToContent = SizeToContent.Height, FontFamily = CompanionSettingsTheme.CuteFont
            };
            popup.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("/BigBlueFish;component/Companion/CompanionSettingsStyles.xaml", UriKind.Relative) });
            popup.SourceInitialized += (_,_) =>
            {
                var hwnd = new WindowInteropHelper(popup).Handle;
                CompanionNative.SetStyle(hwnd,-20,new IntPtr(CompanionNative.GetStyle(hwnd,-20).ToInt64() | 0x08000080L));
            };
            popup.SizeChanged += (_,_) =>
            {
                var area = SystemParameters.WorkArea;
                popup.Left = area.Right - popup.ActualWidth - 12;
                popup.Top = Math.Max(area.Top, area.Bottom - popup.ActualHeight - 12);
            };
            popup.Closed += (_,_) => reminderPopup = null;
            reminderPopup = popup;
        }

        // Keep open dropdowns intact during the periodic check.
        if (reminderPopup.IsVisible && reminderPopup.Content is ScrollViewer { Content: StackPanel existing } &&
            existing.Children.OfType<Border>().Any(card => card.Child is StackPanel content &&
                content.Children.OfType<WrapPanel>().Any(buttons => buttons.Children.OfType<ComboBox>().Any(x => x.IsDropDownOpen))))
            return;
        var stack = new StackPanel();
        var alerts = pendingAlerts.Values.OrderBy(a => a.At).ToArray();
        if (alerts.Length > 3) Card(alerts);
        else foreach (var alert in alerts) Card([alert]);
        reminderPopup.Content = new ScrollViewer { Content = stack, MaxHeight = SystemParameters.WorkArea.Height - 24,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (!reminderPopup.IsVisible) reminderPopup.Show();

        void Card(TodoAlert[] group)
        {
            var first = group[0];
            var item = todoStore.Find(first.Id);
            bool single = group.Length == 1;
            var panel = new StackPanel();
            var buttons = new WrapPanel { Margin = new Thickness(0,9,0,0) };
            void Line(string text, double size, Brush ink) => panel.Children.Add(new TextBlock
                { Text = text, FontSize = size, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,2,0,2) });
            string[] captions = ["主人，看看今天的安排吧～", "鱼鱼来提醒你啦", "别忘了这件事哦～"];
            Line(single ? captions[(int)((uint)first.Id.GetHashCode() % captions.Length)] : $"有 {group.Length} 条待办需要关注", 15, new SolidColorBrush(Color.FromRgb(0x50, 0x60, 0x98)));
            Line(single ? item.Title : string.Join("、",group.Take(3).Select(a => todoStore.Find(a.Id).Title)) + "…", 19, Brushes.MidnightBlue);
            if (single) Line(string.Join(" · ", new[] { item.Project, todoStore.DueDisplay(item.Due),
                first.Stage == "advance" ? first.At <= todoStore.Now ? "已到截止时间" : $"还有 {Math.Ceiling((first.At - todoStore.Now).TotalMinutes)} 分钟" :
                first.Stage == "snooze" ? "稍后提醒" : "到期提醒" }.Where(t => !string.IsNullOrEmpty(t))), 14, Brushes.SlateGray);

            void Act(Action work)
            {
                try
                {
                    if (group.Any(a => !pendingAlerts.TryGetValue(a.Id, out var latest) || latest != a))
                    { RenderAlerts(); return; }
                    work();
                    foreach (var a in group) pendingAlerts.Remove(a.Id);
                    RenderAlerts();
                }
                catch (Exception e) when (e is IOException or ArgumentException) { ReportTodoProblem(e.Message); }
            }
            void ButtonFor(string caption, Action work, bool primary = false)
            {
                var btn = new Button { Content = caption, Padding = new Thickness(10,5,10,5), Margin = new Thickness(0,3,4,0), MinHeight = 30 };
                if (primary && reminderPopup?.TryFindResource("FishPrimaryButtonStyle") is Style primaryStyle)
                    btn.Style = primaryStyle;
                btn.Click += (_,_) => Act(work);
                buttons.Children.Add(btn);
            }
            if (single) ButtonFor("已完成", () => todoStore.SetCompleted(first.Id,true), primary: true);
            var delay = new ComboBox { ItemsSource = new[] { 5,10,30 }, SelectedItem = preferences.TodoSnooze, ToolTip = "延后分钟数", Margin = new Thickness(0,3,3,0), MinHeight = 30, MinWidth = 64 };
            buttons.Children.Add(delay);
            ButtonFor("分钟后提醒", () => reminderService.Snooze(group.Select(a => a.Id),(int)delay.SelectedItem));
            ButtonFor("查看", () => { OpenTodoWindow(); focusTodo?.Invoke(single ? first.Id : ""); });
            ButtonFor("关闭", () => { });
            panel.Children.Add(buttons);
            stack.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xFB, 0xF4)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xE7, 0xF7)),
                BorderThickness = new Thickness(1), Padding = new Thickness(14), CornerRadius = new CornerRadius(18),
                Margin = new Thickness(0,5,0,0), Child = panel });
        }
    }
}
