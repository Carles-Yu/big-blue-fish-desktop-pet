using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace BigBlueFish.Windows;

public partial class MainWindow
{
    private void AttachCodexControlPanel(DockPanel root, Panel toolbar)
    {
        var panel = new Border
        {
            Width = 340,
            Margin = new Thickness(0, 12, 16, 12),
            Padding = new Thickness(14),
            Background = WorkBrush(0xFFFBF4),
            BorderBrush = WorkBrush(0xDDE7F7),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Visibility = Visibility.Collapsed
        };
        DockPanel.SetDock(panel, Dock.Right);
        root.Children.Add(panel);
        var stack = new DockPanel();
        panel.Child = stack;

        TextBlock Label(string value, double size, uint ink, bool bold = false) => new()
        {
            Text = value, FontSize = size, Foreground = WorkBrush(ink), TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };
        Button Action(string text) => new()
        {
            Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 6)
        };

        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        stack.Children.Add(header);
        var title = Label("新建任务", 18, 0x6B83AC, true);
        header.Children.Add(title);
        var provider = Label("执行者：Codex", 12, 0x415472);
        provider.Margin = new Thickness(0, 2, 0, 8);
        header.Children.Add(provider);

        var form = new StackPanel();
        header.Children.Add(form);
        form.Children.Add(Label("项目目录", 12, 0x415472, true));
        var directoryRow = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
        var browse = Action("选择目录");
        DockPanel.SetDock(browse, Dock.Right);
        directoryRow.Children.Add(browse);
        var directory = new TextBox { MinHeight = 28, VerticalContentAlignment = VerticalAlignment.Center };
        directoryRow.Children.Add(directory);
        form.Children.Add(directoryRow);
        form.Children.Add(Label("任务原文", 12, 0x415472, true));
        var task = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 4, 0, 8)
        };
        form.Children.Add(task);
        var formError = Label("", 12, 0x9A5560);
        form.Children.Add(formError);
        var review = Action("查看将发送的内容");
        form.Children.Add(review);

        var confirm = new StackPanel { Visibility = Visibility.Collapsed };
        header.Children.Add(confirm);
        var confirmText = Label("", 12, 0x415472);
        confirm.Children.Add(confirmText);
        var confirmButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var start = Action("确认启动");
        var back = Action("返回修改");
        confirmButtons.Children.Add(start);
        confirmButtons.Children.Add(back);
        confirm.Children.Add(confirmButtons);

        var session = new StackPanel { Visibility = Visibility.Collapsed };
        header.Children.Add(session);
        var status = Label("", 13, 0x506098, true);
        session.Children.Add(status);
        var meta = Label("", 12, 0x415472);
        meta.Margin = new Thickness(0, 2, 0, 6);
        session.Children.Add(meta);

        var transcript = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = WorkBrush(0xFFFBF4),
            BorderBrush = WorkBrush(0xDDE7F7), FontSize = 12, Foreground = WorkBrush(0x415472)
        };
        stack.Children.Add(transcript);

        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        stack.Children.Add(footer);
        var askBox = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(askBox);
        var askText = Label("", 12, 0x8A7040);
        askBox.Children.Add(askText);
        var answer = new TextBox { MinHeight = 28, Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };
        askBox.Children.Add(answer);
        var askButtons = new WrapPanel();
        var decline = Action("拒绝，不放行");
        var reply = Action("发送回答");
        askButtons.Children.Add(decline);
        askButtons.Children.Add(reply);
        askBox.Children.Add(askButtons);

        var follow = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(follow);
        var append = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 54,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        follow.Children.Add(append);
        var followButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var sendAppend = Action("追加说明");
        var stop = Action("停止");
        var again = Action("新建任务");
        followButtons.Children.Add(sendAppend);
        followButtons.Children.Add(stop);
        followButtons.Children.Add(again);
        follow.Children.Add(followButtons);

        string pendingDirectory = "";
        string pendingTask = "";

        bool composing = false;
        void ShowForm()
        {
            composing = true;
            title.Text = "新建任务";
            form.Visibility = Visibility.Visible;
            confirm.Visibility = Visibility.Collapsed;
            session.Visibility = Visibility.Collapsed;
            follow.Visibility = Visibility.Collapsed;
            askBox.Visibility = Visibility.Collapsed;
            transcript.Text = "";
        }

        void Refresh()
        {
            if (controlRecord == null || composing) return;
            form.Visibility = Visibility.Collapsed;
            confirm.Visibility = Visibility.Collapsed;
            session.Visibility = Visibility.Visible;
            follow.Visibility = Visibility.Visible;
            title.Text = "Codex 任务";
            status.Text = ControlLabel(controlRecord.Status);
            meta.Text = "目录：" + controlRecord.Directory + (string.IsNullOrEmpty(controlRecord.ThreadId) ? "" : "\nthread：" + controlRecord.ThreadId);
            transcript.Text = LiveControlText();
            transcript.ScrollToEnd();
            bool active = controlRecord.Status is "running" or "waiting_user";
            stop.IsEnabled = active;
            bool live = codexControl != null && controlRecord.Status != "unknown";
            sendAppend.IsEnabled = live && controlRecord.Status is "running" or "waiting_user" or "completed" or "interrupted" or "failed";
            again.IsEnabled = controlRecord.Status is not ("running" or "waiting_user");
            again.Visibility = again.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (controlAsks.Count > 0)
            {
                var ask = controlAsks[0];
                askBox.Visibility = Visibility.Visible;
                askText.Text = DescribeAsk(ask);
                bool question = ask.Method == "item/tool/requestUserInput";
                answer.Visibility = question ? Visibility.Visible : Visibility.Collapsed;
                reply.Visibility = question ? Visibility.Visible : Visibility.Collapsed;
                decline.Content = question ? "不回答" : "拒绝，不放行";
            }
            else askBox.Visibility = Visibility.Collapsed;
        }

        refreshControlUi = Refresh;

        var create = Action("新建任务");
        toolbar.Children.Insert(0, create);
        create.Click += (_, _) =>
        {
            panel.Visibility = Visibility.Visible;
            try { Controls(); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { formError.Text = error.Message; }
            if (controlRecord == null)
            {
                var saved = controlStore?.Records.FirstOrDefault();
                if (saved != null) controlRecord = saved;
            }
            if (controlRecord != null && controlRecord.Status is "running" or "waiting_user") Refresh();
            else ShowForm();
        };

        browse.Click += (_, _) =>
        {
            using var dialog = new WinForms.FolderBrowserDialog { Description = "选择项目目录", UseDescriptionForTitle = true };
            if (dialog.ShowDialog() == WinForms.DialogResult.OK) directory.Text = dialog.SelectedPath;
        };

        review.Click += (_, _) =>
        {
            formError.Text = "";
            var path = directory.Text.Trim();
            var text = task.Text;
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) { formError.Text = "请选择存在的项目目录。"; return; }
            if (string.IsNullOrWhiteSpace(text)) { formError.Text = "请输入任务原文。"; return; }
            pendingDirectory = Path.GetFullPath(path);
            pendingTask = text;
            confirmText.Text = "将发送给 Codex 的内容如下，确认后才启动。\n\n目录：\n" + pendingDirectory +
                "\n\n任务原文：\n" + pendingTask +
                "\n\n限制：\n只使用 Codex。沙箱只读，只出计划，不改任何文件。不会自动提交、推送或发布。";
            form.Visibility = Visibility.Collapsed;
            confirm.Visibility = Visibility.Visible;
        };

        back.Click += (_, _) =>
        {
            confirm.Visibility = Visibility.Collapsed;
            form.Visibility = Visibility.Visible;
        };

        start.Click += async (_, _) =>
        {
            if (confirm.Visibility != Visibility.Visible) return;
            var directoryToSend = pendingDirectory;
            var taskToSend = pendingTask;
            pendingDirectory = "";
            pendingTask = "";
            confirm.Visibility = Visibility.Collapsed;
            composing = false;
            await StartCodexControl(directoryToSend, taskToSend);
            Refresh();
        };

        again.Click += (_, _) => ShowForm();
        void FitWindow()
        {
            var host = Window.GetWindow(panel);
            if (host == null) return;
            double extra = panel.Visibility == Visibility.Visible ? 340 : 0;
            host.Width = Math.Min(970 + extra, SystemParameters.WorkArea.Width - 32);
        }
        panel.IsVisibleChanged += (_, _) => FitWindow();
        panel.Loaded += (_, _) => FitWindow();

        sendAppend.Click += async (_, _) =>
        {
            var text = append.Text;
            if (string.IsNullOrWhiteSpace(text)) return;
            append.Text = "";
            await AppendCodexControl(text);
            Refresh();
        };
        stop.Click += async (_, _) => { await StopCodexControl(); Refresh(); };
        decline.Click += async (_, _) => { await ResolveAsk(false, ""); Refresh(); };
        reply.Click += async (_, _) =>
        {
            if (controlAsks.Count == 0 || controlAsks[0].Method != "item/tool/requestUserInput") return;
            var text = answer.Text;
            answer.Text = "";
            await ResolveAsk(true, text);
            Refresh();
        };

        try
        {
            Controls();
            var saved = controlStore?.Records.FirstOrDefault();
            if (saved != null)
            {
                controlRecord = saved;
                panel.Visibility = Visibility.Visible;
                Refresh();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}