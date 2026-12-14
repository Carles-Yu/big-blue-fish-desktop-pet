using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BigBlueFish.Windows;

internal static class AgentUiVerification
{
    internal static int Run(string directory)
    {
        int result = 1;
        var thread = new Thread(() =>
        {
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var windows = new List<Window>();
            int checks = 0;
            void Check(bool value, string name) { if (!value) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
            void Pump()
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start(); Dispatcher.PushFrame(frame);
            }
            IEnumerable<T> Children<T>(DependencyObject node) where T : DependencyObject
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    if (child is T value) yield return value;
                    foreach (var nested in Children<T>(child)) yield return nested;
                }
            }
            try
            {
                Directory.CreateDirectory(directory);
                var type = typeof(MainWindow).Assembly.GetType("BigBlueFish.Windows.CompanionAgentPrompt", true)!;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                Window Open(string[] options)
                {
                    var window = (Window)Activator.CreateInstance(type, flags, null,
                        new object[] { "蓝色大肥鱼 · 需要你决定", "修复已完成。接下来想怎么处理？\n请选择一项，或写下你的要求。", options }, null)!;
                    windows.Add(window); window.Show(); Pump(); return window;
                }
                Task Answer(Window window) => (Task)type.GetProperty("Answer", flags)!.GetValue(window)!;
                JsonElement Value(Task task) => JsonSerializer.SerializeToElement(task.GetType().GetProperty("Result")!.GetValue(task));
                System.Windows.Controls.Button Submit(Window w) => Children<System.Windows.Controls.Button>(w).Single(b => AutomationProperties.GetAutomationId(b) == "agent-answer-submit");
                var choice = Open(["先查看修改", "继续运行测试"]);
                var pending = Answer(choice);
                Check(!Submit(choice).IsEnabled && !pending.IsCompleted, "No default choice or automatic consent");
                var radios = Children<System.Windows.Controls.RadioButton>(choice).ToArray();
                radios[1].IsChecked = true; Pump();
                Check(Submit(choice).IsEnabled, "Selecting an option enables submission");
                var input = Children<System.Windows.Controls.TextBox>(choice).Single();
                input.Text = "只跑相关测试，完成后提醒我。\n原文 <> &"; Pump();
                FrameworkElement content = choice;
                var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                var drawing = new DrawingVisual();
                using (var context = drawing.RenderOpen()) context.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
                bitmap.Render(drawing); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(Path.Combine(directory, "agent-question.png"))) encoder.Save(stream);
                Submit(choice).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Pump();
                var answer = Value(pending);
                Check(answer.GetProperty("status").GetString() == "submitted", "Explicit submission succeeds");
                Check(answer.GetProperty("selectedIndex").GetInt32() == 1 && answer.GetProperty("selectedLabel").GetString() == "继续运行测试", "Selected option identity returned");
                Check(answer.GetProperty("text").GetString() == input.Text, "Literal multiline answer preserved");
                var cancelled = Open(["继续", "停止"]); var cancelTask = Answer(cancelled);
                cancelled.Close(); Pump();
                var cancellation = Value(cancelTask);
                Check(cancellation.GetProperty("status").GetString() == "cancelled" && cancellation.GetProperty("selectedIndex").ValueKind == JsonValueKind.Null,
                    "Closing never becomes approval");
                var free = Open([]); var freeTask = Answer(free);
                var text = Children<System.Windows.Controls.TextBox>(free).Single();
                text.Text = "  \n"; Pump(); Check(!Submit(free).IsEnabled, "Whitespace-only input cannot submit");
                text.Text = "请把按钮放在右边"; Pump();
                Submit(free).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Pump();
                var freeAnswer = Value(freeTask);
                Check(freeAnswer.GetProperty("status").GetString() == "submitted" && freeAnswer.GetProperty("selectedIndex").ValueKind == JsonValueKind.Null
                    && freeAnswer.GetProperty("text").GetString() == text.Text, "Free-form answer works without options");
                var testDir = Path.Combine(directory, Guid.NewGuid().ToString("N"));
                var todos = new BigBlueFish.Todos.TodoStore(testDir);
                Directory.SetCurrentDirectory(testDir);
                var settings = new CompanionPreferences { TodoDeferFullscreen = false, TodoNotesVisible = false };
                settings.TodoInboxLeft = SystemParameters.WorkArea.Left;
                settings.TodoInboxTop = SystemParameters.WorkArea.Top + 180;
                settings.TodoNotesShowOnFullscreen = true;
                var host = new MainWindow(settings, todos) { Left = 80, Top = 90 };
                void Invoke(string name) => typeof(MainWindow).GetMethod(name, flags)!.Invoke(host, null);
                Window? WindowField(string name) => typeof(MainWindow).GetField(name, flags)!.GetValue(host) as Window;
                var example = todos.AddTodo("示例提醒", due:"2020-01-01");
                Pump();
                var alert = WindowField("reminderPopup")!;
                Check(alert.IsVisible && !alert.ShowActivated && Children<TextBlock>(alert).Any(x => x.Text == example.Title), "Reminder card is nonactivating");
                Children<System.Windows.Controls.Button>(alert).Single(b => Equals(b.Content,"分钟后提醒"))
                    .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Pump();
                Check(!alert.IsVisible && example.SnoozeUntil != null, "Snooze persists and hides the reminder");
                Invoke("OpenTodoWindow");
                Pump();
                var editor = WindowField("todoWindow")!;
                Check(Children<System.Windows.Controls.Button>(editor).Any(b => b.Content?.ToString() == "逾期 1"), "Overdue count in WPF");
                editor.Close();
                settings.TodoNotesVisible = true;
                Invoke("StartTodoNotes");
                Pump();
                var note = app.Windows.OfType<CompanionTodoNote>().Single();
                Check(note.IsVisible && example.Left != null, "Note is positioned");
                note.SetClickThrough(true);
                var hwnd = new System.Windows.Interop.WindowInteropHelper(note).Handle;
                Check((CompanionNative.GetStyle(hwnd,-20).ToInt64() & 32) != 0, "Click-through enabled");
                note.SetClickThrough(false);
                Check((CompanionNative.GetStyle(hwnd,-20).ToInt64() & 32) == 0, "Click-through disabled");
                var dock = app.Windows.OfType<CompanionTodoInbox>().Single();
                Check(dock.Width == BigBlueFish.Todos.TodoInboxDock.TabWidth, "Saved dock edge opens as tab");
                var handle = new System.Windows.Interop.WindowInteropHelper(host).EnsureHandle();
                settings.TodoNotesClickThroughHotkey = "Ctrl+Shift+F24";
                Invoke("InstallCompanionHook");
                try
                {
                    Check((bool)typeof(MainWindow).GetField("clickThroughHotkeyRegistered",flags)!.GetValue(host)!, "Test hotkey registers");
                    for (int i=0;i<2;i++)
                    {
                        typeof(MainWindow).GetMethod("CompanionWndProc",flags)!.Invoke(host,
                            [handle,BigBlueFish.Todos.TodoClickThrough.WmHotkey,new IntPtr(BigBlueFish.Todos.TodoClickThrough.HotkeyId),IntPtr.Zero,false]);
                        Pump();
                        Check(settings.TodoNotesClickThrough == (i==0), "Hotkey message toggles click-through");
                    }
                }
                finally { Invoke("UnregisterClickThroughHotkey"); }
                var reloaded = new BigBlueFish.Todos.TodoStore(testDir).Find(example.Id);
                Check(reloaded.Left == example.Left && reloaded.Top == example.Top, "Position reloads from file");
                todos.SetCompleted(example.Id,true);
                Pump();
                Check(!note.IsVisible && !alert.IsVisible, "Completing hides both surfaces");
                settings.TodoNotesVisible = false;
                settings.QuietUntilUtc = DateTimeOffset.UtcNow.AddMinutes(1);
                for (int i=0;i<4;i++) todos.AddTodo("合并提醒"+i,due:"2020-01-01");
                Pump();
                Check(!alert.IsVisible,"Quiet period holds overdue reminders");
                settings.QuietUntilUtc = null;
                Invoke("CheckTodoReminders");
                Pump();
                Check(Children<TextBlock>(alert).Any(x => x.Text.Contains("4 条待办")), "Deferred reminders combine into one card");
                Children<System.Windows.Controls.Button>(alert).Single(b => Equals(b.Content,"关闭"))
                    .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                Check(!alert.IsVisible && todos.Items.Count(t=>!t.Completed)==4, "Dismiss does not complete reminders");
                var inbox = new BigBlueFish.DesktopHooks.TaskNoticeStore(Path.Combine(testDir,"notices.json"));
                typeof(MainWindow).GetField("taskNoticeStore",flags)!.SetValue(host,inbox);
                void Report(string status) => typeof(MainWindow).GetMethod("ReportAgentStatus",flags)!.Invoke(host,
                    [JsonSerializer.SerializeToElement(new { source="Codex",task_id="one",title="检查任务",status })]);
                Report("running");
                Invoke("OpenWorkbench");
                Pump();
                var board = WindowField("workbench")!;
                Check(Children<TextBlock>(board).Any(x => AutomationProperties.GetName(x) == "运行中 1"), "workbench shows running task");
                var cards = Children<System.Windows.Controls.ListBox>(board).Single();
                Check(cards.Items.Count == 1 && cards.Items.Groups?.Count == 1, "workbench groups active tasks into cards");
                Report("waiting_user"); Pump();
                Check(Children<TextBlock>(board).Any(x => AutomationProperties.GetName(x) == "等待确认 1"), "workbench shows waiting task");
                Report("completed"); Report("running"); Pump();
                Check(Children<TextBlock>(board).Any(x => AutomationProperties.GetName(x) == "今日完成 1"), "workbench shows terminal history");
                Check(cards.Items.Count == 1 && cards.Items.Groups?.Count == 1, "workbench moves completed task to history group");
                Check(((System.Windows.Data.CollectionViewGroup)cards.Items.Groups![0]).Name?.ToString() == "最近任务", "workbench names the history group");
                var workbenchSources = Children<System.Windows.Controls.ComboBox>(board).First();
                Check(workbenchSources.Items.Cast<string>().Contains("Codex"), "workbench keeps source filter");
                foreach (var demo in new[]
                {
                    new { source="Codex", task_id="demo-run", title="核对 Windows 安装包", status="running", project="桌面宠物（示例）" },
                    new { source="Gemini", task_id="demo-wait", title="确认演示文案", status="waiting_user", project="桌面宠物（示例）" },
                    new { source="Cursor", task_id="demo-done", title="检查启动日志", status="completed", project="桌面宠物（示例）" }
                })
                    typeof(MainWindow).GetMethod("ReportAgentStatus",flags)!.Invoke(host, [JsonSerializer.SerializeToElement(demo)]);
                Pump();
                Check(cards.Items.Groups?.Count == 2, "workbench shows active and history sections together");
                var drawingBoard = new DrawingVisual();
                using (var dc = drawingBoard.RenderOpen())
                    dc.DrawRectangle(new VisualBrush(board), null, new Rect(0, 0, board.ActualWidth, board.ActualHeight));
                var boardBitmap = new RenderTargetBitmap((int)Math.Ceiling(board.ActualWidth), (int)Math.Ceiling(board.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                boardBitmap.Render(drawingBoard);
                var boardEncoder = new PngBitmapEncoder();
                boardEncoder.Frames.Add(BitmapFrame.Create(boardBitmap));
                using (var stream = File.Create(Path.Combine(directory, "agent-workbench.png"))) boardEncoder.Save(stream);
                board.Close();
                Invoke("StopTodoNotes");
                host.Close();
                Console.WriteLine("AGENT-UI-OK " + checks); result = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally { foreach (var w in windows) w.Close(); app.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); return result;
    }
}

