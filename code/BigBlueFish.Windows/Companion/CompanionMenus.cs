using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private const string BatteryPauseNotice = "主人，当前设置为笔记本离电暂停模型，可以在设置里调节哦。";
    private int balanceQuery;

    private void BuildCompanionContextMenu()
    {
        companionContextMenu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint };
        companionContextMenu.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/BigBlueFish;component/Companion/CompanionMenuStyles.xaml", UriKind.Relative) });
        companionContextMenu.Style = (Style)companionContextMenu.FindResource(typeof(ContextMenu));
        companionMenuDismissal = new CompanionMenuDismissal(companionContextMenu);
        TextBlock Icon(string glyph) => new()
        {
            Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16,
            Foreground = new SolidColorBrush(Color.FromRgb(80, 96, 152)),
            VerticalAlignment = VerticalAlignment.Center
        };
        MenuItem Item(string header, string glyph, RoutedEventHandler click)
        {
            var item = new MenuItem { Header = header, Icon = Icon(glyph) };
            item.Click += click;
            return item;
        }
        void Add(params object[] entries)
        {
            foreach (var entry in entries) companionContextMenu.Items.Add(entry);
        }

        var settings = Item("设置", "", (_, _) => { companionContextMenu.IsOpen = false; OpenCompanionSettings(); });
        var todos = Item("待办", "", (_, _) => { companionContextMenu.IsOpen = false; OpenTodoWindow(); });
        var board = Item("Agent 工作台", "", (_, _) => { companionContextMenu.IsOpen = false; OpenWorkbench(); });
        var notices = Item("任务通知", "", (_, _) => { companionContextMenu.IsOpen = false; OpenTaskNoticeInbox(); });
        var weather = Item("天气", "", async (_, _) => { companionContextMenu.IsOpen = false; await SpeakCompanionWeather(); });
        var test = Item("吐字测试", "", async (_, _) => { companionContextMenu.IsOpen = false; await SpeakCompanionTest(); });
        var balance = Item("看看余额", "", async (_, _) => { companionContextMenu.IsOpen = false; await SpeakCompanionBalance(); });
        var quiet = Item(quietHours.MenuLabel, "", (_, _) => { companionContextMenu.IsOpen = false; ToggleQuietHours(); });
        var hide = Item("隐藏桌宠", "", (_, _) => { companionContextMenu.IsOpen = false; HideCompanion(); });
        var quota = new MenuItem { Header = "额度查询", Icon = Icon("") };
        var codexQuota = new MenuItem { Header = "Codex", Icon = CompanionBrandIcons.Create(CompanionBrand.Codex) };
        System.Windows.Automation.AutomationProperties.SetAutomationId(codexQuota, "codex-quota-menu");
        codexQuota.Click += (_, _) => OpenCodexQuota();
        var cursorQuota = new MenuItem { Header = "Cursor", Icon = CompanionBrandIcons.Create(CompanionBrand.Cursor) };
        System.Windows.Automation.AutomationProperties.SetAutomationId(cursorQuota, "cursor-quota-menu");
        cursorQuota.Click += (_, _) => OpenCursorQuota();
        var geminiQuota = new MenuItem { Header = "Gemini", Icon = CompanionBrandIcons.Create(CompanionBrand.Gemini) };
        System.Windows.Automation.AutomationProperties.SetAutomationId(geminiQuota, "gemini-quota-menu");
        geminiQuota.Click += (_, _) => OpenGeminiQuota();
        quota.Items.Add(codexQuota);
        quota.Items.Add(cursorQuota);
        quota.Items.Add(geminiQuota);

        Add(settings, new Separator(), todos, board, notices, new Separator(),
            weather, test, balance, new Separator(), quota, new Separator(), quiet, hide);
        companionContextMenu.Opened += (_, _) =>
        {
            quiet.Header = quietHours.MenuLabel;
            board.Visibility = preferences.AgentWorkbenchEnabled ? Visibility.Visible : Visibility.Collapsed;
            weather.IsEnabled = !PuppetActive;
            test.IsEnabled = !PuppetActive;
        };
    }

    private async Task SpeakCompanionBalance()
    {
        if (companionClosed || exitAnimation || Interlocked.Exchange(ref balanceQuery, 1) == 1) return;
        try
        {
            companionContextMenu.IsOpen = false;
            if (hiddenByUser || fullscreenHidden) RestoreCompanion();
            ShowCompanionNotice("主人，鱼鱼去看看还剩多少～");
            var report = await CompanionCloud.QueryBalance();
            if (companionClosed || exitAnimation || hiddenByUser || fullscreenHidden) return;
            ShowCompanionNotice(report.Speech, true);
        }
        finally { Interlocked.Exchange(ref balanceQuery, 0); }
    }

    private async Task SpeakCompanionWeather()
    {
        if (PuppetActive || weatherRequestPending || companionClosed || exitAnimation) return;
        if (!brain.ModelAvailable) { if (brain.UseCloud) ShowCompanionNotice("请先在设置中配置云端接口和 API Key。"); else OpenModelInstaller(); return; }
        if (hiddenByUser) RestoreCompanion();
        if (!preferences.ModelEnabled)
        {
            ShowCompanionNotice("主人，请先在设置里启用 AI 陪伴，再来查看天气吧～");
            return;
        }
        if (!brain.CanRunOnCurrentPower)
        {
            ShowCompanionNotice(brain.UseCloud ? brain.PowerPauseReason : BatteryPauseNotice, true);
            return;
        }
        weatherRequestPending = true;
        long version = ++speechRequestVersion;
        string regionCode = preferences.WeatherRegionCode;
        try
        {
            ShowCompanionNotice("主人，正在查看" + CompanionRegions.FullName(CompanionRegions.District(regionCode)) + "的天气～");
            // Let an in-flight warm-up or utterance finish; automatic speech yields to this request.
            var deadline = DateTime.UtcNow.AddSeconds(100);
            while (brain.Busy && DateTime.UtcNow < deadline && !companionClosed && brain.CanRunOnCurrentPower)
                await Task.Delay(100);
            if (version != speechRequestVersion || companionClosed || !preferences.ModelEnabled || !brain.CanRunOnCurrentPower || regionCode != preferences.WeatherRegionCode)
                return;
            if (brain.Busy) { ShowCompanionNotice("主人，模型暂时还在忙，请稍后再试一下～"); return; }
            BeginModelSpeech();
            string text;
            try
            {
                text = await brain.GenerateWeather(partial => ShowCompanionPartial(partial, version));
            }
            finally
            {
                EndModelSpeech();
            }
            if (version == speechRequestVersion && !companionClosed && !hiddenByUser && !fullscreenHidden && preferences.ModelEnabled
                && brain.CanRunOnCurrentPower)
            {
                if (text.Length > 0) { FinishCompanionPartial(text); }
                else ShowCompanionNotice("主人，" + brain.Status + "。");
            }
        }
        finally
        {
            weatherRequestPending = false;
            nextSpeech = DateTime.UtcNow.Add(preferences.NextSpeechDelay(companionRandom));
        }
    }

    private Task SpeakCompanionTest()
    {
        if (PuppetActive || companionClosed || exitAnimation) return Task.CompletedTask;
        if (hiddenByUser) RestoreCompanion();
        if (!preferences.ModelEnabled)
        {
            ShowCompanionNotice("主人，当前设置暂停了模型，请启用模型并确认供电设置后再测试～");
            return Task.CompletedTask;
        }
        if (!brain.CanRunOnCurrentPower)
        {
            ShowCompanionNotice(brain.UseCloud ? brain.PowerPauseReason : BatteryPauseNotice, true);
            return Task.CompletedTask;
        }
        if (!brain.ModelAvailable)
        {
            if (brain.UseCloud) ShowCompanionNotice("请先在设置中配置云端接口和 API Key，并测试连接。");
            else OpenModelInstaller();
            return Task.CompletedTask;
        }
        // A test directly enters the same single handler used when the ordinary
        // speech countdown reaches zero.
        speechForegroundOverride = CompanionNative.ResolveSpeechForeground(CompanionNative.GetForegroundWindow(), lastExternalForeground);
        return SpeechCountdownZeroAsync(false);
    }

    private void AddCompanionRegionSelectors(Panel panel)
    {
        panel.Children.Add(new TextBlock { Text = "天气地点", Margin = new Thickness(0, 10, 0, 4) });
        var grid = new Grid();
        for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        ComboBox Selector(string name, string caption, int column)
        {
            var columnPanel = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 6, 0, 0, 0) };
            columnPanel.Children.Add(new TextBlock { Text = caption, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
            var combo = new ComboBox { Name = name, DisplayMemberPath = "Name", SelectedValuePath = "Code", MinHeight = 30 };
            System.Windows.Automation.AutomationProperties.SetName(combo, caption);
            columnPanel.Children.Add(combo);
            Grid.SetColumn(columnPanel, column);
            grid.Children.Add(columnPanel);
            return combo;
        }
        var province = Selector("WeatherProvince", "省 / 自治区 / 直辖市", 0);
        var city = Selector("WeatherCity", "市 / 州", 1);
        var district = Selector("WeatherDistrict", "县 / 区", 2);
        var selected = CompanionRegions.District(preferences.WeatherRegionCode);
        var selectedCity = CompanionRegions.Parent(selected);
        province.ItemsSource = CompanionRegions.Children("0");
        province.SelectedValue = selectedCity.ParentCode;
        city.ItemsSource = CompanionRegions.Children(selectedCity.ParentCode);
        city.SelectedValue = selectedCity.Code;
        district.ItemsSource = CompanionRegions.Children(selectedCity.Code);
        district.SelectedValue = selected.Code;
        bool changing = false;
        void SaveRegion()
        {
            if (district.SelectedItem is not CompanionRegion region) return;
            preferences.WeatherRegionCode = region.Code;
            brain.WeatherRegionCode = region.Code;
            SaveCompanion();
        }
        province.SelectionChanged += (_, _) =>
        {
            if (changing || province.SelectedItem is not CompanionRegion region) return;
            changing = true;
            city.ItemsSource = CompanionRegions.Children(region.Code);
            city.SelectedIndex = 0;
            district.ItemsSource = city.SelectedItem is CompanionRegion c ? CompanionRegions.Children(c.Code) : Array.Empty<CompanionRegion>();
            district.SelectedIndex = 0;
            changing = false;
            SaveRegion();
        };
        city.SelectionChanged += (_, _) =>
        {
            if (changing || city.SelectedItem is not CompanionRegion region) return;
            changing = true;
            district.ItemsSource = CompanionRegions.Children(region.Code);
            district.SelectedIndex = 0;
            changing = false;
            SaveRegion();
        };
        district.SelectionChanged += (_, _) => { if (!changing) SaveRegion(); };
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = "天气来自 Open-Meteo，按所选区县中心附近估算。", FontSize = 11,
            Foreground = System.Windows.Media.Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 4) });
    }
}
