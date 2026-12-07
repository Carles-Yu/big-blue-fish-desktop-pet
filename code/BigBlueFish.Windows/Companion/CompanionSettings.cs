using BigBlueFish.Deployment;
using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BigBlueFish.Windows;
public partial class MainWindow
{
    private Action? refreshCompanionSettings;
    private Action? disposeCompanionSettingsContent;
    private void OpenCompanionSettings()
    {
        if (exitAnimation || companionClosed || exitReady) return;
        if (companionSettings != null)
        {
            ActivateCompanionSettings(companionSettings);
            return;
        }

        CancelMovement();
        var w = new Window
        {
            Title = "大肥鱼设置",
            Width = Math.Min(860, SystemParameters.WorkArea.Width - 32),
            Height = Math.Min(690, SystemParameters.WorkArea.Height - 32),
            MinWidth = Math.Min(680, SystemParameters.WorkArea.Width - 32),
            MinHeight = Math.Min(450, SystemParameters.WorkArea.Height - 32),
            ResizeMode = ResizeMode.CanResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = new SolidColorBrush(Color.FromRgb(249, 250, 255)),
            Foreground = new SolidColorBrush(Color.FromRgb(65, 82, 113)),
            FontFamily = CompanionSettingsTheme.CuteFont,
            FontSize = 20,
            ShowInTaskbar = true,
            ShowActivated = true,
            Topmost = false
        };
        w.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/BigBlueFish;component/Companion/CompanionSettingsStyles.xaml", UriKind.Relative) });
        CompanionSettingsTheme.Apply(w);
        companionSettings = w;
        BuildCompanionSettingsContent(w);
        w.Closed += (_, _) =>
        {
            disposeCompanionSettingsContent?.Invoke();
            disposeCompanionSettingsContent = refreshCompanionSettings = null;
            companionSettings = null;
            refreshMemoryList = null;
            SaveCompanion();
        };
        ActivateCompanionSettings(w);
    }

    private void BuildCompanionSettingsContent(Window w, int selectedPage = 0, double[]? scrollOffsets = null)
    {
        disposeCompanionSettingsContent?.Invoke();
        var shell = new Grid { Background = Brushes.Transparent };
        var backdrop = new CompanionSettingsBackdrop();
        Grid.SetColumnSpan(backdrop, 2); shell.Children.Add(backdrop);
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        shell.ColumnDefinitions.Add(new ColumnDefinition());
        w.Content = shell;
        var sidebar = new StackPanel { Margin = new Thickness(16, 22, 16, 12) };
        var sidebarLayout = new Grid();
        sidebarLayout.RowDefinitions.Add(new RowDefinition());
        sidebarLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebarLayout.Children.Add(sidebar);
        var aboutNavHost = new StackPanel { Margin = new Thickness(16, 0, 16, 12) };
        Grid.SetRow(aboutNavHost, 1);
        sidebarLayout.Children.Add(aboutNavHost);
        var sidebarFrame = new Border { Background = new SolidColorBrush(Color.FromArgb(170, 243, 248, 255)), BorderBrush = new SolidColorBrush(Color.FromRgb(233, 237, 247)), BorderThickness = new Thickness(0, 0, 1, 0), Child = sidebarLayout };
        shell.Children.Add(sidebarFrame);
        sidebar.Children.Add(new TextBlock { Text = "蓝色大肥鱼", FontSize = 25, FontWeight = FontWeights.Normal, Foreground = new SolidColorBrush(Color.FromRgb(53, 76, 129)), Margin = new Thickness(5, 0, 0, 8) });
        var version = typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().First().InformationalVersion.Split('+')[0];
#if COMPANION_SAFE
        version += " · 无MCP版";
#endif
        sidebar.Children.Add(new TextBlock { Text = version, Foreground = Brushes.SlateGray, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5, 0, 0, 24) });
#if COMPANION_SAFE
        var titles = new[] { "桌宠", "说话与天气", "模型与供电", "鱼鱼的记忆", "关于" };
        var subtitles = new[] { "把桌面布置成喜欢的样子。", "聊聊天，也关心一下今天的天气。", "给鱼鱼一点灵感，也留一点安静。", "把值得记住的小事，慢慢收好。", "版本、更新与上游信息。" };
        var navIcons = new[] { "\uE790", "\uE706", "\uE950", "\uE8F1", "\uE946" };
#else
        var titles = new[] { "桌宠", "说话与天气", "模型与供电", "Agent 与 MCP", "鱼鱼的记忆", "关于" };
        var subtitles = new[] { "把桌面布置成喜欢的样子。", "聊聊天，也关心一下今天的天气。", "给鱼鱼一点灵感，也留一点安静。", "连接你的助手，让鱼鱼帮忙传话。", "把值得记住的小事，慢慢收好。", "版本、更新与上游信息。" };
        var navIcons = new[] { "\uE790", "\uE706", "\uE950", "\uE71B", "\uE8F1", "\uE946" };
#endif
        var pages = new StackPanel[titles.Length];
        var views = new ScrollViewer[titles.Length];
        var navigation = new Button[titles.Length];
        int aboutIndex = titles.Length - 1;
        int memoryIndex = Array.IndexOf(titles, "鱼鱼的记忆");
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i] = new StackPanel { Margin = new Thickness(26, 24, 26, 24) };
            var pageHeader = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
            pageHeader.Children.Add(new TextBlock { Text = titles[i], FontSize = 29, Foreground = new SolidColorBrush(Color.FromRgb(65, 86, 130)) });
            pageHeader.Children.Add(new TextBlock { Text = subtitles[i], Foreground = new SolidColorBrush(Color.FromRgb(130, 146, 171)), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            pages[i].Children.Add(pageHeader);
            views[i] = new ScrollViewer { Content = pages[i], VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = i == selectedPage ? Visibility.Visible : Visibility.Collapsed };
            Grid.SetColumn(views[i], 1); shell.Children.Add(views[i]);
            int selected = i;
            var button = navigation[i] = new Button { Content = titles[i], Tag = navIcons[i], Style = (Style)w.FindResource("FishNavigationStyle"), FontSize = 20, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(0), Background = i == selectedPage ? new SolidColorBrush(Color.FromRgb(220, 234, 255)) : Brushes.Transparent };
            button.Click += (_, _) =>
            {
                selectedPage = selected;
                for (int n = 0; n < views.Length; n++)
                { views[n].Visibility = n == selected ? Visibility.Visible : Visibility.Collapsed; navigation[n].Background = n == selected ? new SolidColorBrush(Color.FromRgb(220, 234, 255)) : Brushes.Transparent; }
            };
            if (i == aboutIndex) aboutNavHost.Children.Add(button);
            else sidebar.Children.Add(button);
        }
        void Card(StackPanel panel)
        {
            var children = panel.Children.Cast<UIElement>().Skip(1).ToArray();
            foreach (var child in children) panel.Children.Remove(child);
            var inner = new StackPanel { Margin = new Thickness(20) };
            foreach (var child in children) inner.Children.Add(child);
            panel.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(205, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromRgb(226, 233, 243)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Child = inner });
        }
        StackPanel[] AddRightTabs(StackPanel host, string[] names)
        {
            static Brush BrushOf(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;
            var ink = BrushOf("#263C61");
            var muted = BrushOf("#7B8AA2");
            var blue = BrushOf("#527AC5");
            var tabs = new Grid { Background = BrushOf("#EAF0F8") };
            var tabFrame = new Border { CornerRadius = new CornerRadius(10), Background = tabs.Background, Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 14), Child = tabs };
            var pagePanels = names.Select(_ => new StackPanel()).ToArray();
            var tabButtons = new Button[names.Length];
            var pageHost = new Grid();
            for (var i = 0; i < names.Length; i++)
            {
                tabs.ColumnDefinitions.Add(new ColumnDefinition());
                pageHost.Children.Add(pagePanels[i]);
                pagePanels[i].Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            void SelectTab(int index)
            {
                for (var i = 0; i < names.Length; i++)
                {
                    pagePanels[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
                    tabButtons[i].Background = i == index ? Brushes.White : Brushes.Transparent;
                    tabButtons[i].Foreground = i == index ? blue : muted;
                    tabButtons[i].FontWeight = i == index ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
            for (var i = 0; i < names.Length; i++)
            {
                var index = i;
                var button = new Button
                {
                    Content = names[i], FontSize = 16, Padding = new Thickness(8, 8, 8, 8), Margin = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                    Background = i == 0 ? Brushes.White : Brushes.Transparent,
                    Foreground = i == 0 ? blue : muted,
                    FontWeight = i == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                    BorderThickness = new Thickness(0)
                };
                button.Click += (_, _) => SelectTab(index);
                Grid.SetColumn(button, i);
                tabs.Children.Add(button);
                tabButtons[i] = button;
            }
            host.Children.Add(tabFrame);
            host.Children.Add(pageHost);
            return pagePanels;
        }
        void SectionHeading(StackPanel panel, string text, double top = 0) =>
            panel.Children.Add(new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 6) });
        void ToggleOn(StackPanel panel, string label, bool value, Action<bool> change)
        {
            var c = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 7, 0, 7) };
            c.Click += (_, _) => { change(c.IsChecked == true); SaveCompanion(); };
            panel.Children.Add(c);
        }
        void ButtonOn(StackPanel panel, string text, Action action)
        {
            var b = new Button { Content = text, Padding = new Thickness(8), Margin = new Thickness(0, 4, 0, 4) };
            b.Click += (_, _) => action();
            panel.Children.Add(b);
        }

        // 桌宠：外观与动作 / 桌面便签
        var petTabs = AddRightTabs(pages[0], new[] { "外观与动作", "桌面便签" });
        var appearance = petTabs[0];
        var todoTab = petTabs[1];
        var scaleLabel = new TextBlock { Text = $"缩放：{preferences.Scale:P0}", Margin = new Thickness(0, 10, 0, 4) };
        appearance.Children.Add(scaleLabel);
        var scale = new Slider { Minimum = .5, Maximum = 2.0, Value = preferences.Scale, TickFrequency = .05, IsSnapToTickEnabled = true };
        scale.ValueChanged += (_, _) =>
        {
            preferences.Scale = scale.Value;
            scaleLabel.Text = $"缩放：{scale.Value:P0}";
            ApplyCompanionScale();
        };
        appearance.Children.Add(scale);
        var intervalLabel = new TextBlock { Text = $"动作触发间隔：{preferences.AnimationIntervalSeconds} 秒", Margin = new Thickness(0, 18, 0, 4) };
        appearance.Children.Add(intervalLabel);
        var interval = new Slider { Minimum = 30, Maximum = 300, Value = preferences.AnimationIntervalSeconds, TickFrequency = 10, IsSnapToTickEnabled = true };
        System.Windows.Automation.AutomationProperties.SetName(interval, "动作触发间隔");
        interval.ValueChanged += (_, _) =>
        {
            preferences.AnimationIntervalSeconds = (int)Math.Round(interval.Value);
            intervalLabel.Text = $"动作触发间隔：{preferences.AnimationIntervalSeconds} 秒";
            nextAction = DateTime.UtcNow.AddSeconds(preferences.AnimationIntervalSeconds);
            SaveCompanion();
        };
        appearance.Children.Add(interval);
        var meals = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 12) };
        void MealTime(string labelText, int initialHour, Action<int> change)
        {
            var column = new StackPanel { Margin = new Thickness(0, 0, 14, 0), Width = 110 };
            column.Children.Add(new TextBlock { Text = labelText, Margin = new Thickness(0, 0, 0, 6) });
            var selector = new ComboBox();
            for (int hour = 0; hour < 24; hour++) selector.Items.Add($"{hour:00}:00");
            selector.SelectedIndex = initialHour;
            selector.SelectionChanged += (_, _) => { if (selector.SelectedIndex >= 0) { change(selector.SelectedIndex); SaveCompanion(); } };
            column.Children.Add(selector); meals.Children.Add(column);
        }
        MealTime("早餐时间", preferences.BreakfastHour, h => preferences.BreakfastHour = h);
        MealTime("午餐时间", preferences.LunchHour, h => preferences.LunchHour = h);
        MealTime("晚餐时间", preferences.DinnerHour, h => preferences.DinnerHour = h);
        appearance.Children.Add(meals);
        ToggleOn(appearance, "全屏时自动隐藏桌宠", preferences.HideOnFullscreen, v =>
        {
            preferences.HideOnFullscreen = v;
            if (!v && fullscreenHidden)
            {
                fullscreenHidden = false;
                if (!hiddenByUser) { Show(); ClampCompanion(); }
            }
        });
        ToggleOn(appearance, "开机自动启动", StartupEnabled(), SetCompanionStartup);
        ButtonOn(appearance, "隐藏到任务栏通知区", HideCompanion);
        ButtonOn(appearance, "回到右下角", () =>
        {
            CompanionEdgeLayout.PlaceAtWorkAreaBottomRight(this);
            anchor = new Point(Left, Top);
            SaveCompanion();
        });
        ButtonOn(appearance, "关闭桌宠", () =>
        {
            w.Close();
            base.Close();
        });
        AddTodoNoteSettings(todoTab);
#if COMPANION_SAFE
        AddDesktopHookSettings(appearance);
#endif

        // 说话与天气：页内小标题，不拆标签
        var talk = pages[1];
        SectionHeading(talk, "说话");
        var bubbleScaleLabel = new TextBlock
        {
            Text = $"文字气泡大小：{preferences.BubbleScale:P0}",
            Margin = new Thickness(0, 8, 0, 4)
        };
        talk.Children.Add(bubbleScaleLabel);
        var bubbleScale = new Slider
        {
            Minimum = .5, Maximum = 2.0, Value = preferences.BubbleScale,
            TickFrequency = .05, IsSnapToTickEnabled = true
        };
        System.Windows.Automation.AutomationProperties.SetName(bubbleScale, "文字气泡大小");
        bubbleScale.ValueChanged += (_, _) =>
        {
            preferences.BubbleScale = bubbleScale.Value;
            bubbleScaleLabel.Text = $"文字气泡大小：{bubbleScale.Value:P0}";
            ApplyCompanionBubbleScale();
        };
        talk.Children.Add(bubbleScale);
        var freq = new ComboBox { Margin = new Thickness(0, 8, 0, 8) };
        foreach (var range in CompanionPreferences.SpeechRanges)
            freq.Items.Add($"说话间隔：{range.Min}–{range.Max} 分钟");
        freq.SelectedIndex = preferences.SpeechRangeIndex;
        freq.SelectionChanged += (_, _) =>
        {
            if (freq.SelectedIndex < 0) return;
            preferences.SpeechMinMinutes = CompanionPreferences.SpeechRanges[freq.SelectedIndex].Min;
            nextSpeech = DateTime.UtcNow.Add(preferences.NextSpeechDelay(companionRandom));
            SaveCompanion();
        };
        talk.Children.Add(freq);
        var dwellLabel = new TextBlock
        {
            Text = "气泡驻留时间：" + CompanionPreferences.BubbleDurationLabels[preferences.BubbleDurationIndex],
            Margin = new Thickness(0, 8, 0, 4)
        };
        talk.Children.Add(dwellLabel);
        var dwell = new Slider
        {
            Minimum = 0,
            Maximum = 7,
            Value = preferences.BubbleDurationIndex,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            SmallChange = 1,
            LargeChange = 1,
            TickPlacement = System.Windows.Controls.Primitives.TickPlacement.BottomRight,
            ToolTip = dwellLabel.Text
        };
        System.Windows.Automation.AutomationProperties.SetName(dwell, "气泡驻留时间");
        dwell.ValueChanged += (_, _) =>
        {
            preferences.BubbleDurationIndex = (int)Math.Round(dwell.Value);
            dwellLabel.Text = "气泡驻留时间：" + CompanionPreferences.BubbleDurationLabels[preferences.BubbleDurationIndex];
            dwell.ToolTip = dwellLabel.Text;
            if (bubble.Visibility == Visibility.Visible)
                ResetBubbleDeadline();
            SaveCompanion();
        };
        talk.Children.Add(dwell);
        SectionHeading(talk, "天气与感知", 18);
        ToggleOn(talk, "自动获取天气和科技新闻", preferences.PublicInfo, v => preferences.PublicInfo = v);
        ToggleOn(talk, "感知当前应用（云端模式会发送 OCR 文字）", preferences.ForegroundEnabled, v => { preferences.ForegroundEnabled = v; ApplyModelConfiguration(); });
        AddCompanionRegionSelectors(talk);

        // 模型与供电：模式与供电 / 线上接口
        var modelTabs = AddRightTabs(pages[2], new[] { "模式与供电", "线上接口" });
        var modelMode = modelTabs[0];
        var modelCloud = modelTabs[1];
        ToggleOn(modelMode, "启用 AI 陪伴", preferences.ModelEnabled, v =>
        {
            preferences.ModelEnabled = v;
            if (!v)
                ApplyModelConfiguration();
            else
            {
                nextWarmup = DateTime.MinValue;
                nextSpeech = DateTime.UtcNow.AddSeconds(20);
            }
        });
        modelMode.Children.Add(new TextBlock
        {
            Text = "请明确选择本地或云端模型；保存 Key 不会切换模式。",
            Foreground = Brushes.SlateGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        var mode = new ComboBox { ItemsSource = new[] { "本地模型", "云端模型" }, SelectedIndex = preferences.CloudSelected ? 1 : 0, Margin = new Thickness(0, 6, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetName(mode, "模型模式");
        modelMode.Children.Add(mode);
        var screenNotice = new TextBlock { Text = CompanionCloud.ScreenNotice, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray, Visibility = preferences.CloudSelected ? Visibility.Visible : Visibility.Collapsed };
        modelMode.Children.Add(screenNotice);
        mode.SelectionChanged += (_, _) => {
            preferences.ModelMode = mode.SelectedIndex == 1 ? "Cloud" : "Local";
            screenNotice.Visibility = preferences.CloudSelected ? Visibility.Visible : Visibility.Collapsed;
            ApplyModelConfiguration();
        };
        ToggleOn(modelMode, "电池供电时暂停云端调用", preferences.StopCloudOnBattery, v => { preferences.StopCloudOnBattery = v; ApplyCompanionPowerPolicy(); });
        ToggleOn(modelMode, "拔电时暂停并卸载本地模型", preferences.StopModelOnBattery, v =>
        {
            preferences.StopModelOnBattery = v;
            ApplyCompanionPowerPolicy();
        });
        ToggleOn(modelMode, "使用显卡加速（关闭则使用 CPU）", preferences.GpuEnabled, v =>
        {
            preferences.GpuEnabled = v;
            if (!preferences.CloudSelected) { speechRequestVersion++; brain.Stop(); EndModelSpeech(); ClearCompanionModelReply(); }
            brain.UseGpu = v;
            nextWarmup = DateTime.MinValue;
        });
        var installModel = new Button { Content = "安装模型", Margin = new Thickness(0, 8, 0, 8) };
        installModel.Click += (_, _) => OpenModelInstaller();
        modelMode.Children.Add(installModel);
        var status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.SlateGray,
            Margin = new Thickness(0, 8, 0, 8)
        };
        modelMode.Children.Add(status);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void UpdateStatus()
        {
            bool local = ModelStore.Resolve(Environment.CurrentDirectory) != null;
            var cloud = CompanionCloud.TryLoad();
            installModel.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
            string detail = preferences.CloudSelected
                ? "云端模型：" + (cloud?.Model ?? "未配置 Key") + "\n" + brain.CloudResult(cloud)
                : "本地模型：" + (local ? brain.Status : "尚未安装");
            status.Text = (brain.CanRunOnCurrentPower ? (CompanionNative.OnAC ? "已插电" : "电池供电 · 允许当前模式运行") : brain.PowerPauseReason)
                + "\n" + detail + "\n运行状态：" + brain.Status;
        }
        AddCloudSettings(modelCloud, UpdateStatus);
        timer.Tick += (_, _) => UpdateStatus();
        UpdateStatus();
        timer.Start();

#if !COMPANION_SAFE
        // Agent 与 MCP：MCP / 任务提醒
        var agentTabs = AddRightTabs(pages[3], new[] { "MCP", "任务提醒" });
        Action? disposeMcpSettings = AddMcpSettings(agentTabs[0], w);
        AddDesktopHookSettings(agentTabs[1]);
#else
        Action? disposeMcpSettings = null;
#endif

        AddMemorySettings(pages[memoryIndex]);

        // 关于
        var about = pages[aboutIndex];
        about.Children.Add(new TextBlock
        {
            Text = $"蓝色大肥鱼 {ReleaseIdentity.VersionText} · {ReleaseIdentity.Label}",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        about.Children.Add(new TextBlock
        {
            Text = $"{ReleaseIdentity.Edition} · {ReleaseIdentity.Channel} · 提交 {ReleaseIdentity.BuildCommit}",
            Foreground = Brushes.SlateGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        about.Children.Add(new TextBlock
        {
            Text = $"维护说明：{ReleaseIdentity.Label}（{ReleaseIdentity.Maintainer}）",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        about.Children.Add(new TextBlock
        {
            Text = "更新与反馈：" + ReleaseIdentity.Repository,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        about.Children.Add(new TextBlock
        {
            Text = "上游作者 Bai-Cute：" + ReleaseIdentity.Upstream,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });
        ToggleOn(about, "启动时检查更新", preferences.CheckUpdatesOnStartup, v => preferences.CheckUpdatesOnStartup = v);
        ButtonOn(about, "检查更新", async () => await CheckForUpdates(true));
        var updates = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray };
        about.Children.Add(updates);
        timer.Tick += (_, _) => updates.Text = updateStatus;

        for (int i = 0; i < pages.Length; i++)
        {
            if (i == memoryIndex) continue;
            Card(pages[i]);
        }
        disposeCompanionSettingsContent = () => { timer.Stop(); disposeMcpSettings?.Invoke(); };
        refreshCompanionSettings = () => BuildCompanionSettingsContent(w, selectedPage, views.Select(v => v.VerticalOffset).ToArray());
        if (scrollOffsets != null) w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
        {
            if (companionSettings != w || w.Content != shell) return;
            for (int i = 0; i < views.Length; i++) views[i].ScrollToVerticalOffset(scrollOffsets[i]);
        }));
    }

    private void AddCloudSettings(StackPanel panel, Action refreshStatus)
    {
        var editor = CompanionCloud.LoadEditor();
        panel.Children.Add(new TextBlock { Text = "线上接口", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 6) });
        panel.Children.Add(new TextBlock
        {
            Text = "选择云端模式后使用这里的接口。Key 保存在本机，不会从 MCP 设置里读出。测试连接会发送固定短句并产生少量调用费用，不读取屏幕。",
            Foreground = Brushes.SlateGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        var sources = new TextBlock { Text = editor.Sources + "\n" + editor.Warning, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray };
        panel.Children.Add(sources);
        TextBox Input(string name, string value)
        {
            panel.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0, 6, 0, 0) });
            var box = new TextBox
            {
                Text = value,
                MinHeight = 36,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 4, 0, 2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(220, 229, 242)),
                Background = new SolidColorBrush(Color.FromRgb(247, 249, 253))
            };
            System.Windows.Automation.AutomationProperties.SetName(box, name);
            panel.Children.Add(box);
            return box;
        }
        var baseUrl = Input("接口地址", editor.BaseUrl);
        var model = Input("模型", editor.Model);
        panel.Children.Add(new TextBlock { Text = "API Key", Margin = new Thickness(0, 6, 0, 0) });
        var key = new PasswordBox
        {
            Password = editor.ApiKey,
            MinHeight = 36,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 4, 0, 2),
            BorderBrush = new SolidColorBrush(Color.FromRgb(220, 229, 242)),
            Background = new SolidColorBrush(Color.FromRgb(247, 249, 253))
        };
        System.Windows.Automation.AutomationProperties.SetName(key, "API Key");
        panel.Children.Add(key);
        if (editor.EnvironmentOverridesKey)
            panel.Children.Add(new TextBlock { Text = "检测到环境变量 DEEPSEEK_API_KEY，它会盖过这里保存的 Key。", Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        var save = new Button { Content = "保存线上接口", Margin = new Thickness(0, 10, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        var message = new TextBlock { Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap };
        save.Click += (_, _) =>
        {
            try
            {
                var previousCloud = CompanionCloud.TryLoad();
                CompanionCloud.SaveUser(baseUrl.Text, model.Text, key.Password);
                if (preferences.CloudSelected && previousCloud != CompanionCloud.TryLoad()) ApplyModelConfiguration();
                else brain.RefreshModelAvailability();
                var effective = CompanionCloud.LoadEditor();
                baseUrl.Text = effective.BaseUrl; model.Text = effective.Model; key.Password = effective.ApiKey;
                sources.Text = effective.Sources + "\n" + effective.Warning;
                refreshStatus();
                message.Text = string.IsNullOrWhiteSpace(key.Password)
                    ? "已保存。没有有效 Key 时，云端模式不可用。"
                    : "已保存，生效配置见上方；模型模式保持不变。";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                message.Text = error.Message;
            }
        };
        panel.Children.Add(save);
        panel.Children.Add(message);
        var test = new Button { Content = "测试已保存的云端连接", Margin = new Thickness(0, 6, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        test.Click += async (_, _) => {
            test.IsEnabled = false;
            try { message.Text = "正在测试已保存的生效配置…"; message.Text = await brain.TestCloudConnection(); refreshStatus(); }
            finally { test.IsEnabled = true; }
        };
        panel.Children.Add(test);
        var balance = new Button { Content = "查询 DeepSeek 余额", Margin = new Thickness(0, 6, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        balance.Click += async (_, _) =>
        {
            balance.IsEnabled = false;
            try { message.Text = "正在查询已保存的 DeepSeek 余额…"; message.Text = (await CompanionCloud.QueryBalance()).Detail; }
            finally { balance.IsEnabled = true; }
        };
        panel.Children.Add(balance);
        panel.Children.Add(new TextBlock
        {
            Text = "只读取已保存的 DeepSeek 账户余额，不发送对话，也不产生模型费用。",
            Foreground = Brushes.SlateGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        });
    }

    private void ActivateCompanionSettings(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Topmost = false;
        window.Show();
        window.Activate();
        // Pet/tray menus finish restoring their previous foreground window after
        // the click handler. Activate once that input/menu work has completed.
        window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, (Action)(() =>
        {
            if (companionSettings == window && window.IsVisible && !companionClosed && !exitAnimation)
            {
                // This is only reached by an explicit user request. Keep the
                // ordinary window band even if a native topmost flag was left over.
                window.Topmost = false;
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                CompanionNative.SetWindowPos(handle, new IntPtr(-2), 0, 0, 0, 0, 0x0013);
                window.Activate();
            }
        }));
    }

}
