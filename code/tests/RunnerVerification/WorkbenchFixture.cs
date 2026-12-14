using BigBlueFish.Control;
using BigBlueFish.DesktopHooks;
using BigBlueFish.Todos;
using BigBlueFish.Windows;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;

// Only report_task_status is exposed. An external local MCP client can drive the real WPF handler.
internal static class WorkbenchFixture
{
    internal static int Run(string pipe, string directory)
    {
        var thread = new Thread(() =>
        {
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            var host = new MainWindow(new CompanionPreferences { McpEnabled = true, TodoNotesVisible = false }, new TodoStore(directory));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(MainWindow).GetField("taskNoticeStore",flags)!.SetValue(host,new TaskNoticeStore(Path.Combine(directory,"notices.json")));
            var execute = typeof(MainWindow).GetMethod("ExecuteMcp",flags)!.CreateDelegate<Func<string,JsonElement,CancellationToken,Task<object>>>(host);
            using var server = new ControlServer(execute,pipe,ControlTools.WorkbenchDefinitions);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(100) };
            timer.Tick += (_,_) => app.Shutdown();
            timer.Start();
            _ = Task.Run(() => { Console.ReadLine(); app.Dispatcher.BeginInvoke(() => app.Shutdown()); });
            Console.WriteLine("WORKBENCH-READY");
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }
}
