using System.Windows;

namespace BigBlueFish.Windows;

// CompanionWindow owns the application lifecycle and native window behavior.
public partial class MainWindow : Window
{
    internal CompanionTrayIcon notifyIcon = null!;
    // Isolated WPF host for UI verification, without the production tray, hooks or single-instance lock.
    internal MainWindow(CompanionPreferences settings, Todos.TodoStore store)
    {
        preferences = settings;
        quietHours = new CompanionQuietHours(settings);
        todoStore = store;
        todoStore.Changed += QueueTodoRefresh;
        StartTodoReminders(store);
    }

    public MainWindow() => InitializeCompanion();
}
