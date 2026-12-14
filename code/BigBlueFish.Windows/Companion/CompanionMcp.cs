using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
#if !COMPANION_SAFE
using BigBlueFish.Control;
using BigBlueFish.Deployment;
#endif

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private bool externalBubble { get; set; }
#if COMPANION_SAFE
    private bool PuppetActive => false;
    private bool HasScheduledMcpSpeech => false;
    private void InitializeMcp() { preferences.McpEnabled = false; preferences.PuppetMode = false; }
    private void StopMcp() { }
    private bool PlayQueuedMcpAction() => false;
    private void PublishMcpInteraction(string kind, object detail) { }
    private bool ConsumeMcpSpeech() => false;
    private Action? AddMcpSettings(StackPanel panel, Window owner) => null;
    private bool TryOpenMcpInput() => false;
    private bool AgentQuestionOpen => false;
    private void CloseAgentQuestion() { }
#else
    private ControlServer? mcpServer;
    private readonly Queue<string> mcpActions = new();
    private string? mcpNextSpeech;
    private bool mcpConsentOpen;
    private Window? mcpConsentWindow;
    private Window? mcpInput;
    private bool McpInputAvailable => preferences.McpEnabled && preferences.McpChatEnabled && (mcpServer?.Connections ?? 0) > 0;
    private bool PuppetActive => preferences.McpEnabled && preferences.PuppetMode;
    private bool HasScheduledMcpSpeech => mcpNextSpeech != null;

    private void InitializeMcp()
    {
        if (preferences.McpEnabled) mcpServer ??= new ControlServer(ExecuteMcp, tools: [.. ControlTools.Definitions, .. ControlTools.TodoDefinitions, .. ControlTools.WorkbenchDefinitions]);
        if (PuppetActive) brain.Stop();
    }
    private void StopMcp()
    {
        agentPrompt?.Close();
        mcpConsentWindow?.Close();
        mcpInput?.Close();
        mcpServer?.Dispose(); mcpServer = null;
        mcpActions.Clear(); mcpNextSpeech = null;
    }
    private void SetPuppetMode(bool enabled)
    {
        if (preferences.PuppetMode == enabled) return;
        preferences.PuppetMode = enabled;
        speechRequestVersion++; brain.Stop(); EndModelSpeech(); EndGreetingNotice();
        if (!externalBubble) { speech.Cancel(); bubble.Visibility = Visibility.Collapsed; }
        CancelMovement();
        if (enabled && companionReady) PlayAnimation(animationPolicy.Find("待机呼吸休闲"), "PuppetIdle");
        RefreshMcpMenuAvailability();
        if (!enabled)
        {
            nextSpeech = DateTime.UtcNow.Add(preferences.NextSpeechDelay(companionRandom));
            nextAction = DateTime.UtcNow.AddSeconds(preferences.AnimationIntervalSeconds);
            nextWarmup = DateTime.MinValue;
            PlayIdle();
        }
    }
    private void PublishMcpInteraction(string kind, object detail) => mcpServer?.Publish(kind, detail);
    private bool PlayQueuedMcpAction()
    {
        if (mcpActions.Count == 0) return false;
        CancelMovement();
        PlayAnimation(animationPolicy.Find(mcpActions.Dequeue()), "External");
        return true;
    }
    private void RefreshMcpMenuAvailability()
    {
        if (companionContextMenu != null)
            foreach (var item in companionContextMenu.Items.OfType<MenuItem>())
                if (item.Header is "天气" or "吐字测试") item.IsEnabled = !PuppetActive;
        if (notifyIcon?.ContextMenuStrip != null)
            foreach (System.Windows.Forms.ToolStripItem item in notifyIcon.ContextMenuStrip.Items)
                if (item.Text is "天气" or "吐字测试") item.Enabled = !PuppetActive;
    }
    private void ShowMcpSpeech(string text)
    {
        speechRequestVersion++; brain.CancelGeneration(); EndModelSpeech(); EndGreetingNotice();
        automaticBubble = false;
        externalBubble = true;
        bubbleIsModelReply = false;
        bubbleUntil = DateTime.MaxValue;
        speech.Show(text, true);
    }
    private bool ConsumeMcpSpeech()
    {
        if (mcpNextSpeech == null) return false;
        var text = mcpNextSpeech; mcpNextSpeech = null;
        nextSpeech = DateTime.UtcNow.Add(preferences.NextSpeechDelay(companionRandom));
        ShowMcpSpeech(text);
        return true;
    }
    private async Task<object> ExecuteMcp(string name, JsonElement args, CancellationToken token)
    {
        // All mutations, scheduling and target selection run on the ordinary WPF dispatcher.
        var client = ControlServer.CurrentClientName; // Read before switching threads.
        return await Dispatcher.InvokeAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            if (!preferences.McpEnabled || companionClosed || exitAnimation) throw new InvalidOperationException("MCP 接口已关闭或桌宠正在退出。");
            switch (name)
            {
                case "report_task_status": return ReportAgentStatus(args);
                case "notify_task": return NotifyAgentTask(args);
                case "add_todo": case "update_todo": case "list_todos": case "complete_todo":
                    return ControlTools.Text(ExecuteTodoTool(name, args, client));
                case "ask_user": return await AskAgentUser(args, token);
                case "get_settings":
                    return ControlTools.Text(new { settings = CurrentMcpSettings(), state = new {
                        visible = IsVisible, hiddenByUser, fullscreenHidden, action = currentAction, animationPhase,
                        queuedActions = mcpActions.ToArray(), queuedSpeech = mcpNextSpeech, connections = mcpServer?.Connections ?? 0, inputOpen = mcpInput?.IsVisible == true, inputAvailable = McpInputAvailable,
                        modelAvailable = brain.ModelAvailable, modelBusy = brain.Busy, modelStatus = brain.Status } });
                case "update_settings":
                    await UpdateMcpSettings(args, token); return ControlTools.Text(new { settings = CurrentMcpSettings() });
                case "list_actions":
                    return ControlTools.Text(animationPolicy.Rules.Select(r => new { action = r.Id, pool = r.Pool, weight = r.Weight, duration_seconds = r.Pool == "Greeting" ? 10 / 1.5 : 10 }));
                case "capture_foreground": case "capture_screen":
                    var handle = CompanionNative.ResolveSpeechForeground(CompanionNative.GetForegroundWindow(), lastExternalForeground);
                    var identity = name == "capture_foreground" ? CompanionNative.ForegroundIdentity(handle) : "全部显示器组成的完整桌面";
                    var limit = ControlTools.ImageLimit(args, name == "capture_foreground" ? 2560 : 4096);
                    var image = await Task.Run(() => {
                        token.ThrowIfCancellationRequested();
                        return name == "capture_foreground" ? CompanionScreenCapture.Capture(handle, limit, true) : CompanionScreenCapture.CaptureScreen(limit);
                    }, token);
                    token.ThrowIfCancellationRequested();
                    if (!preferences.McpEnabled) throw new OperationCanceledException();
                    if (image == null) throw new IOException("未能截取屏幕。");
                    return ControlTools.Image(image.DataUrl, new { target = name, identity, image.Width, image.Height, capturedAt = DateTimeOffset.UtcNow });
                case "play_action": case "interrupt_action":
                    var action = ControlTools.RequiredText(args, "action", 200);
                    if (!companionReady || !animationPolicy.Rules.Any(r => r.Id == action)) throw new ArgumentException("动作不存在或播放器尚未就绪。");
                    if (name == "interrupt_action")
                    {
                        mcpActions.Clear(); CancelMovement();
                        PlayAnimation(animationPolicy.Find(action), "External");
                    }
                    else
                    {
                        if (mcpActions.Count >= 100) throw new InvalidOperationException("待播放动作队列已满。");
                        mcpActions.Enqueue(action);

                    }
                    return ControlTools.Text(new { action, started = name == "interrupt_action" || animationPhase == "External" && currentAction == action, queued = mcpActions.Count });
                case "say": case "say_next":
                    var text = ControlTools.RequiredText(args, "text");
                    if (name == "say") ShowMcpSpeech(text); else mcpNextSpeech = text;
                    return ControlTools.Text(new { displayed = name == "say", pending = name == "say_next", text });
                default: throw new ArgumentException("未知 MCP 工具。");
            }
        }).Task.Unwrap();
    }
    private Dictionary<string, object?> CurrentMcpSettings()
    {
        var result = typeof(CompanionPreferences).GetProperties().Where(p => p.Name == "McpEnabled" || ControlTools.SettingNames.Contains(p.Name)).ToDictionary(p => p.Name, p => p.GetValue(preferences));
        result["StartupEnabled"] = StartupEnabled();
        return result;
    }
    private async Task UpdateMcpSettings(JsonElement args, CancellationToken token)
    {
        if (!args.TryGetProperty("settings", out var patch) || patch.ValueKind != JsonValueKind.Object) throw new ArgumentException("settings 必须为对象。");
        var values = new Dictionary<string, object?>();
        foreach (var property in patch.EnumerateObject())
        {
            if (!ControlTools.SettingNames.Contains(property.Name)) throw new ArgumentException(property.Name == "McpEnabled" ? "MCP 接口只能由用户在设置中开启或关闭。" : "未知设置：" + property.Name);
            if (property.Name == "StartupEnabled") { values[property.Name] = property.Value.GetBoolean(); continue; }
            var field = typeof(CompanionPreferences).GetProperty(property.Name)!;
            values[property.Name] = JsonSerializer.Deserialize(property.Value.GetRawText(), field.PropertyType);
        }
        // Validate the entire patch before applying any part of it.
        foreach (var item in values)
        {
            bool Range(double low, double high) => item.Value is IConvertible c && double.IsFinite(c.ToDouble(null)) && c.ToDouble(null) >= low && c.ToDouble(null) <= high;
            bool valid = item.Key switch {
                "Scale" or "BubbleScale" => Range(.5, 2),
                "AnimationIntervalSeconds" => Range(30, 300),
                "BreakfastHour" or "LunchHour" or "DinnerHour" => Range(0, 23),
                "BubbleDurationIndex" => Range(0, 7),
                "SpeechMinMinutes" => item.Value is int minutes && CompanionPreferences.SpeechRanges.Any(r => r.Min == minutes),
                "WeatherRegionCode" => item.Value is string region && CompanionRegions.District(region).Code == region,
                "LastBrushDate" => item.Value == null || item.Value is string date && DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _),
                "Left" or "Top" => item.Value == null || Range(-1000000, 1000000),
                _ => item.Value is bool };
            if (!valid) throw new ArgumentException("设置值无效：" + item.Key);
        }
        if (values.TryGetValue("PuppetMode", out var puppet) && puppet is true && !preferences.PuppetMode
            && !await ConfirmMcp(companionSettings, "开启提线木偶模式", ControlTools.PuppetWarning, token)) throw new OperationCanceledException("用户取消开启提线木偶模式。");
        token.ThrowIfCancellationRequested();
        if (!preferences.McpEnabled) throw new OperationCanceledException();
        var before = CompanionSettingsSnapshot.From(preferences);
        foreach (var item in values)
        {
            if (item.Key == "StartupEnabled") SetCompanionStartup((bool)item.Value!);
            else if (item.Key != "PuppetMode") typeof(CompanionPreferences).GetProperty(item.Key)!.SetValue(preferences, item.Value);
        }
        if (values.TryGetValue("PuppetMode", out puppet)) SetPuppetMode((bool)puppet!);
        var after = CompanionSettingsSnapshot.From(preferences);
        if (before.MustStop(after, CompanionNative.OnAC)) { speechRequestVersion++; brain.Stop(); EndModelSpeech(); ClearCompanionModelReply(); }
        brain.UseGpu = preferences.GpuEnabled; brain.WeatherRegionCode = preferences.WeatherRegionCode;
        brain.StopOnBattery = preferences.StopModelOnBattery; brain.StopCloudOnBattery = preferences.StopCloudOnBattery;
        if (before != after) nextWarmup = DateTime.MinValue;
        if (before.Scale != after.Scale) ApplyCompanionScale(false);
        if (before.BubbleScale != after.BubbleScale) ApplyCompanionBubbleScale(false);
        if (values.TryGetValue("Left", out var left) && left is double x) Left = x;
        if (values.TryGetValue("Top", out var top) && top is double y) Top = y;
        ClampCompanion(); anchor = new(Left, Top);
        if (!preferences.HideOnFullscreen && fullscreenHidden) { fullscreenHidden = false; if (!hiddenByUser) Show(); }
        if (before.Speech != after.Speech) nextSpeech = DateTime.UtcNow.Add(preferences.NextSpeechDelay(companionRandom));
        if (before.Animation != after.Animation || before.Breakfast != after.Breakfast || before.Lunch != after.Lunch || before.Dinner != after.Dinner) nextAction = DateTime.UtcNow.AddSeconds(preferences.AnimationIntervalSeconds);
        if (before.Dwell != after.Dwell && bubble.Visibility == Visibility.Visible) ResetBubbleDeadline();
        SaveCompanion();
        refreshCompanionSettings?.Invoke();
    }
    private Action AddMcpSettings(StackPanel panel, Window owner)
    {
        var enabled = new CheckBox { Content = "开启 MCP 接口", IsChecked = preferences.McpEnabled, Margin = new(0, 12, 0, 4) };
        panel.Children.Add(enabled);
        panel.Children.Add(new TextBlock { Text = "开启后行为可被其他 Agent 控制", Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap });
        var extra = new StackPanel { Visibility = preferences.McpEnabled ? Visibility.Visible : Visibility.Collapsed, Margin = new(0, 8, 0, 0) };
        var puppet = new CheckBox { Content = "提线木偶模式", IsChecked = preferences.PuppetMode, Margin = new(0, 7, 0, 4) };
        extra.Children.Add(puppet);
        extra.Children.Add(new TextBlock { Text = "关闭大肥鱼自身的吐字和动作切换逻辑，完全由外部 Agent 接管", Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap });
        var chat = new CheckBox { Content = "双击与鱼鱼对话", IsChecked = preferences.McpChatEnabled, Margin = new(0, 16, 0, 4) };
        chat.Click += (_, _) => { preferences.McpChatEnabled = chat.IsChecked == true; if (!preferences.McpChatEnabled) mcpInput?.Close(); SaveCompanion(); };
        extra.Children.Add(chat);
        extra.Children.Add(new TextBlock { Text = "仅在 MCP 客户端已连接时生效，输入内容通过 MCP 发送给已连接的 Agent。", Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(extra);
        panel.Children.Add(new TextBlock { Text = "连接命令", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new(0, 16, 0, 6) });
        panel.Children.Add(new TextBlock
        {
            Text = CompanionClientConfig.BridgeExists
                ? "Cursor 和 Codex 都启动下面这个本机程序，没有网址。桌宠要先开着，桥接大约等待 5 秒。"
                : "还没有找到桥接程序。请先编译 BigBlueFish.Mcp，再把下面的路径写进客户端。",
            Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap
        });
        TextBox Preview(string name, string text, double height)
        {
            panel.Children.Add(new TextBlock { Text = name, Margin = new(0, 10, 0, 0) });
            var box = new TextBox
            {
                Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Height = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12,
                Padding = new Thickness(8, 6, 8, 6), Margin = new(0, 4, 0, 2),
                BorderBrush = new SolidColorBrush(Color.FromRgb(220, 229, 242)),
                Background = new SolidColorBrush(Color.FromRgb(247, 249, 253))
            };
            System.Windows.Automation.AutomationProperties.SetName(box, name);
            panel.Children.Add(box);
            return box;
        }
        Preview("桥接程序", CompanionClientConfig.BridgePath, 36);
        Preview("Cursor", CompanionClientConfig.CursorJson, 96);
        Preview("Codex", CompanionClientConfig.CodexToml, 88);
        var actions = new WrapPanel { Margin = new(0, 8, 0, 4) };
        var result = new TextBlock { Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) };
        var cursorPath = Preview("Cursor 配置文件（可修改）", CompanionClientConfig.CursorPath, 36); cursorPath.IsReadOnly = false;
        var codexPath = Preview("Codex 配置文件（可修改）", CompanionClientConfig.CodexPath, 36); codexPath.IsReadOnly = false;
        void WriteClient(string path, bool codex)
        {
            var change = CompanionClientConfig.Prepare(path, codex);
            if (!change.Changed) { result.Text = "已配置，无需改动。"; return; }
            if (BigBlueFish.Deployment.ModernUI.Choice(owner, "预览 MCP 配置修改", change.Preview, "备份并保存", "取消") != 0) return;
            result.Text = CompanionClientConfig.Save(change);
        }
        Button Command(string label, Action action)
        {
            var button = new Button { Content = label, Margin = new(0, 0, 8, 8) };
            button.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception error)
                { result.Text = error.Message; }
            };
            actions.Children.Add(button);
            return button;
        }
        Command("复制 Cursor 配置", () => { Clipboard.SetText(CompanionClientConfig.CursorJson); result.Text = "Cursor 配置已复制。"; });
        Command("写入 Cursor", () => WriteClient(cursorPath.Text, false));
        Command("复制 Codex 配置", () => { Clipboard.SetText(CompanionClientConfig.CodexToml); result.Text = "Codex 配置已复制。"; });
        Command("写入 Codex", () => WriteClient(codexPath.Text, true));
        panel.Children.Add(actions);
        panel.Children.Add(result);
        var status = new TextBlock { Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap };
        var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_, _) => status.Text = preferences.McpEnabled
            ? $"已连接 {mcpServer?.Connections ?? 0} 个客户端。"
            : "MCP 接口未开启。开启后，已写入配置的客户端才能连上。";
        clock.Start();
        panel.Children.Add(status);
        enabled.Click += async (_, _) => {
            enabled.IsEnabled = false;
            try {
            bool on = enabled.IsChecked == true;
            if (on && !await ConfirmMcp(owner, "开启 MCP 接口", ControlTools.PrivacyWarning)) { enabled.IsChecked = false; return; }
            if (on && !File.Exists(Path.Combine(AppContext.BaseDirectory, "BigBlueFish.Mcp.exe"))) {
                ModernUI.Choice(owner, "MCP 组件未就绪", "请使用包含 MCP 组件的完整标准版安装包。", "确定"); enabled.IsChecked = false; return;
            }
            if (!on) SetPuppetMode(false);
            preferences.McpEnabled = on;
            if (on) InitializeMcp(); else StopMcp();
            extra.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            puppet.IsChecked = preferences.PuppetMode; SaveCompanion();
            } finally { enabled.IsEnabled = true; }
        };
        puppet.Click += async (_, _) => {
            puppet.IsEnabled = false;
            try {
            bool on = puppet.IsChecked == true;
            if (on && !await ConfirmMcp(owner, "开启提线木偶模式", ControlTools.PuppetWarning)) { puppet.IsChecked = false; return; }
            SetPuppetMode(on); SaveCompanion();
            } finally { puppet.IsEnabled = true; }
        };
        return clock.Stop;
    }
    private async Task<bool> ConfirmMcp(Window? owner, string title, string message, CancellationToken token = default)
    {
        if (mcpConsentOpen) throw new InvalidOperationException("请先处理已打开的 MCP 提示窗口。");
        mcpConsentOpen = true;
        try
        {
            var dialog = new ModernWindow(title, title, message, 640, 460);
            if (owner?.IsVisible == true) { dialog.Owner = owner; dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            bool accepted = false;
            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Closed += (_, _) => finished.TrySetResult(accepted && !token.IsCancellationRequested);
            mcpConsentWindow = dialog;
            dialog.Actions.Children.Add(ModernUI.Button("了解并开启", () => { accepted = true; dialog.Close(); }, true));
            dialog.Actions.Children.Add(ModernUI.Button("取消", dialog.Close));
            using var registration = token.Register(() => Dispatcher.BeginInvoke(() => { accepted = false; dialog.Close(); }));
            dialog.Show();
            return await finished.Task;
        }
        finally { mcpConsentWindow = null; mcpConsentOpen = false; }
    }
    private bool TryOpenMcpInput()
    {
        if (!McpInputAvailable || exitAnimation || companionClosed) return false;
        if (mcpInput != null) { mcpInput.Show(); mcpInput.Activate(); return true; }
        const string hint = "通过鱼鱼和已连接的Agent说话";
        var blue = new SolidColorBrush(global::BigBlueFish.Windows.CompanionBubble.HairBlue);
        var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 4000,
            Height = 56, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
            FontSize = 18, Foreground = blue, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0, 2, 22, 0) };
        System.Windows.Automation.AutomationProperties.SetName(text, hint);
        var placeholder = new TextBlock { Text = hint, Foreground = Brushes.Gray, FontSize = 18,
            Margin = new Thickness(2, 4, 22, 0), IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap };
        var editor = new Grid(); editor.Children.Add(text); editor.Children.Add(placeholder);
        var status = new TextBlock { Text = "Ctrl+Enter 发送", Foreground = Brushes.SlateGray, FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) };
        var content = new StackPanel(); content.Children.Add(editor);
        var frame = new Border { Background = new SolidColorBrush(Color.FromRgb(242, 247, 255)), BorderBrush = blue,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(12), Child = content };
        var window = new Window { Title = "蓝色大肥鱼 · 输入", Width = 354, Height = 148, WindowStyle = WindowStyle.None,
            AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, Owner = this, Content = frame, FontFamily = CompanionSettingsTheme.CuteFont };
        using (var theme = typeof(ModernWindow).Assembly.GetManifestResourceStream("BigBlueFish.ModernTheme.xaml")!)
        {
            var resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(theme);
            window.Resources[typeof(Button)] = resources[typeof(Button)];
        }
        var close = new Button { Content = "×", Width = 20, Height = 20, Padding = new Thickness(0), FontSize = 16,
            MinHeight = 0, Margin = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Foreground = blue, Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = "收起输入框" };
        close.Click += (_, _) => window.Close(); editor.Children.Add(close);
        void Send()
        {
            if (!McpInputAvailable || string.IsNullOrWhiteSpace(text.Text)) return;
            PublishMcpInteraction("user_message", new { text = text.Text });
            text.Clear(); status.Text = "已发送给 Agent"; text.Focus();
        }
        var send = ModernUI.Button("发送", Send, true); send.MinWidth = 58; send.MinHeight = 0; send.Margin = new Thickness(0); send.Padding = new Thickness(12, 5, 12, 5); send.FontSize = 17;
        var actions = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        actions.ColumnDefinitions.Add(new ColumnDefinition()); actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.Children.Add(status); actions.Children.Add(send); Grid.SetColumn(send, 1); content.Children.Add(actions);
        text.TextChanged += (_, _) => { placeholder.Visibility = text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; send.IsEnabled = McpInputAvailable && !string.IsNullOrWhiteSpace(text.Text); };
        window.PreviewKeyDown += (_, e) => {
            if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; window.Close(); }
            else if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control) { e.Handled = true; Send(); }
        };
        bool positioning = false;
        void Follow()
        {
            if (positioning || mcpInput != window) return;
            positioning = true;
            try {
                if (!IsVisible) { window.Hide(); return; }
                var area = CompanionEdgeLayout.WorkArea(this); var body = CompanionEdgeLayout.PetBounds(this);
                window.Width = Math.Min(354, Math.Max(160, area.Width - 16));
                double x = Left + body.Left - window.Width - 8;
                if (x < area.Left + 8) x = Left + body.Right + 8;
                double y = Top + body.Bottom - window.Height;
                window.Left = Math.Clamp(x, area.Left + 8, Math.Max(area.Left + 8, area.Right - window.Width - 8));
                window.Top = Math.Clamp(y, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - window.Height - 8));
                if (!window.IsVisible) window.Show();
            } finally { positioning = false; }
        }
        EventHandler moved = (_, _) => Follow();
        SizeChangedEventHandler resized = (_, _) => Follow();
        DependencyPropertyChangedEventHandler visibility = (_, _) => Follow();
        DpiChangedEventHandler dpiChanged = (_, _) => Follow();
        LocationChanged += moved; SizeChanged += resized; IsVisibleChanged += visibility; DpiChanged += dpiChanged;
        var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        clock.Tick += (_, _) => {
            if (!preferences.McpEnabled || !preferences.McpChatEnabled) { window.Close(); return; }
            Follow();
            send.IsEnabled = McpInputAvailable && !string.IsNullOrWhiteSpace(text.Text);
            if (!McpInputAvailable) status.Text = "Agent 已断开，重新连接后可发送。";
            else if (status.Text.StartsWith("Agent 已断开")) status.Text = "Ctrl+Enter 发送";
        };
        clock.Start(); mcpInput = window;
        window.Closed += (_, _) => { clock.Stop(); LocationChanged -= moved; SizeChanged -= resized; IsVisibleChanged -= visibility; DpiChanged -= dpiChanged; mcpInput = null; };
        window.Loaded += (_, _) => { text.Focus(); send.IsEnabled = false; };
        Follow(); window.Activate(); return true;
    }
#endif
}
