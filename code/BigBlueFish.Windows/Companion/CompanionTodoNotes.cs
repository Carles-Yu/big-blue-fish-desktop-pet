using BigBlueFish.Todos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BigBlueFish.Windows;

// Phase-one todo sticky notes. Separate from the task-end notice cards (notify_task, left top, click to dismiss)
// and from the memory database: the data lives in its own local file and survives restarts.
public partial class MainWindow
{
    private TodoStore? todoStore;
    private string todoStoreError = "";
    private readonly Dictionary<string, CompanionTodoNote> todoNotes = new();
    private bool todoRefreshQueued;
    private bool? todoNotesShown;

    private void StartTodoNotes()
    {
        if (todoStore != null || companionClosed) return;
        try
        {
            todoStore = new TodoStore(TodoStore.DefaultDirectory());
            todoStore.Changed += QueueTodoRefresh;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            todoStoreError = "便签数据目录无法使用：" + error.Message;
            return;
        }
        RefreshTodoNotes();
    }

    private void StopTodoNotes()
    {
        foreach (var note in todoNotes.Values.ToArray())
            try { note.Close(); } catch { }
        todoNotes.Clear();
    }

    private void QueueTodoRefresh()
    {
        if (todoRefreshQueued) return;
        todoRefreshQueued = true;
        // Deferred so a note may finish its own click handler before it is re-rendered or closed.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { todoRefreshQueued = false; RefreshTodoNotes(); });
    }

    private TodoNoteAppearance TodoAppearance => new(preferences.TodoNotesTopmost, preferences.TodoNotesOpacity, preferences.TodoNotesFontSize);

    private bool TodoNotesShouldShow(bool fullscreen) => preferences.TodoNotesVisible && (!fullscreen || preferences.TodoNotesShowOnFullscreen);

    private void RefreshTodoNotes()
    {
        if (todoStore == null || companionClosed) return;
        var look = TodoAppearance;
        var live = todoStore.Items.Select(i => i.Id).ToHashSet();
        foreach (var gone in todoNotes.Keys.Where(id => !live.Contains(id)).ToArray())
        {
            try { todoNotes[gone].Close(); } catch { }
            todoNotes.Remove(gone);
        }
        bool show = TodoNotesShouldShow(CompanionNative.IsFullscreen());
        todoNotesShown = show;
        foreach (var item in todoStore.Items)
        {
            if (!TodoStore.ShouldShowOnDesktop(item))
            {
                if (todoNotes.TryGetValue(item.Id, out var hidden))
                {
                    try { hidden.Close(); } catch { }
                    todoNotes.Remove(item.Id);
                }
                continue;
            }
            if (!todoNotes.TryGetValue(item.Id, out var note))
            {
                note = new CompanionTodoNote(todoStore, item, look, ReportTodoProblem, HideAllTodoNotes);
                todoNotes[item.Id] = note;
            }
            else note.Update(item, look);
            PlaceTodoNote(note, item);
            if (show && !note.IsVisible) note.Show();
            else if (!show && note.IsVisible) note.Hide();
            if (show) note.Topmost = look.Topmost;
        }
    }

    // Per-tick check: only flips visibility, never rebuilds note content.
    private void SyncTodoNoteVisibility(bool fullscreen)
    {
        if (todoStore == null || todoNotes.Count == 0) return;
        bool show = TodoNotesShouldShow(fullscreen);
        if (todoNotesShown == show) return;
        todoNotesShown = show;
        foreach (var note in todoNotes.Values)
        {
            if (show) { note.Show(); note.Topmost = preferences.TodoNotesTopmost; }
            else note.Hide();
        }
    }

    private void PlaceTodoNote(CompanionTodoNote note, TodoItem item)
    {
        var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        double width = CompanionTodoNote.WidthFor(preferences.TodoNotesFontSize);
        if (item.Left is double left && item.Top is double top && double.IsFinite(left) && double.IsFinite(top))
        {
            // Keep a remembered note reachable if a monitor was removed.
            note.Left = Math.Clamp(left, virtualScreen.Left - width + 60, virtualScreen.Right - 60);
            note.Top = Math.Clamp(top, virtualScreen.Top, virtualScreen.Bottom - 40);
            return;
        }
        // New notes land on the right of the primary work area, away from the left-top task cards, gently staggered.
        var dpi = VisualTreeHelper.GetDpi(this);
        Rect area = CompanionNative.TryGetPrimaryMonitorWorkArea(out var primary)
            ? new Rect(primary.Left / dpi.DpiScaleX, primary.Top / dpi.DpiScaleY, (primary.Right - primary.Left) / dpi.DpiScaleX, (primary.Bottom - primary.Top) / dpi.DpiScaleY)
            : SystemParameters.WorkArea;
        int slot = Math.Max(0, todoStore!.Items.ToList().IndexOf(item)) % 24;
        int column = slot / 8, row = slot % 8;
        note.Left = Math.Max(area.Left, area.Right - width - 12 - column * 28 - row * 10);
        note.Top = Math.Min(area.Top + 12 + row * 44 + column * 18, Math.Max(area.Top, area.Bottom - 120));
        try { todoStore!.SetPosition(item.Id, note.Left, note.Top); }
        catch (Exception error) when (error is System.IO.IOException or ArgumentException) { }
    }

    private void LocateTodoNote(string id)
    {
        StartTodoNotes();
        if (todoStore == null) return;
        if (!preferences.TodoNotesVisible)
        {
            preferences.TodoNotesVisible = true;
            SaveCompanion();
            refreshCompanionSettings?.Invoke();
        }
        try
        {
            var item = todoStore.Find(id);
            if (item.DismissedFromDesktop && !item.Pinned)
                todoStore.SetDismissedFromDesktop(id, false);
        }
        catch (Exception error) when (error is System.IO.IOException or ArgumentException)
        {
            ReportTodoProblem(error.Message);
            return;
        }
        RefreshTodoNotes();
        if (todoNotes.TryGetValue(id, out var note))
        {
            if (!note.IsVisible) note.Show();
            note.Topmost = true;
            note.Topmost = preferences.TodoNotesTopmost;
            note.FlashLocate();
        }
    }

    private void HideAllTodoNotes()
    {
        preferences.TodoNotesVisible = false;
        SaveCompanion();
        RefreshTodoNotes();
        refreshCompanionSettings?.Invoke();
    }

    private void ReportTodoProblem(string message)
    {
        try { notifyIcon?.ShowBalloonTip(6000, "待办便签", message, System.Windows.Forms.ToolTipIcon.Warning); } catch { }
    }

    // Shared by the MCP executor. Returns plain objects; the caller wraps them in an MCP result.
    private object ExecuteTodoTool(string name, JsonElement args, string? client)
    {
        StartTodoNotes();
        var store = todoStore ?? throw new InvalidOperationException(todoStoreError.Length > 0 ? todoStoreError : "待办便签尚未就绪。");
        switch (name)
        {
            case "add_todo":
                var added = store.Add(args, client);
                return new { id = added.Id, saved = true, notesVisible = preferences.TodoNotesVisible, todo = store.Describe(added) };
            case "update_todo":
                var updated = store.Update(args);
                return new { id = updated.Id, saved = true, todo = store.Describe(updated) };
            case "complete_todo":
                var completed = store.Complete(args);
                return new { id = completed.Id, saved = true, todo = store.Describe(completed) };
            case "list_todos":
                var list = store.List(args);
                return new { count = list.Count, timeZone = store.TimeZone.Id, todos = list.Select(store.Describe).ToArray() };
            default:
                throw new ArgumentException("未知待办工具。");
        }
    }

    private void AddTodoNoteSettings(StackPanel panel)
    {
        panel.Children.Add(new TextBlock { Text = "待办便签", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 6) });
        panel.Children.Add(new TextBlock
        {
            Text = "待办可在这里打开待办界面手动新建、修改与勾选，智能体也可经 MCP 的 add_todo 写入；备忘录可在「鱼鱼的聊天角落」里用口令记下。未完成的待办默认贴在桌面，勾完后会收起，也可钉住或再贴回；备忘录是否自动贴出可在下面选择。便签数据只存在本机，和鱼鱼的记忆分开，关掉记忆也不影响；可拖动、可勾选，重启后还在。外观只在这里调整。",
            Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap
        });
        void Toggle(string label, bool value, Action<bool> change)
        {
            var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 7, 0, 7) };
            box.Click += (_, _) => { change(box.IsChecked == true); SaveCompanion(); RefreshTodoNotes(); };
            panel.Children.Add(box);
        }
        Toggle("显示待办便签", preferences.TodoNotesVisible, v => preferences.TodoNotesVisible = v);
        Toggle("便签置顶", preferences.TodoNotesTopmost, v => preferences.TodoNotesTopmost = v);
        Toggle("其他应用全屏时显示便签", preferences.TodoNotesShowOnFullscreen, v => preferences.TodoNotesShowOnFullscreen = v);
        Toggle("新备忘录自动贴到桌面", preferences.AutoShowNewMemos, v => preferences.AutoShowNewMemos = v);
        Slider Range(string name, Func<double, string> format, double min, double max, double step, double value, Action<double> change)
        {
            var label = new TextBlock { Text = name + "：" + format(value), Margin = new Thickness(0, 12, 0, 4) };
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true };
            System.Windows.Automation.AutomationProperties.SetName(slider, name);
            slider.ValueChanged += (_, _) => { change(slider.Value); label.Text = name + "：" + format(slider.Value); SaveCompanion(); RefreshTodoNotes(); };
            panel.Children.Add(label); panel.Children.Add(slider);
            return slider;
        }
        Range("便签透明度", v => $"{v:P0}", .4, 1, .05, preferences.TodoNotesOpacity, v => preferences.TodoNotesOpacity = Math.Round(v, 2));
        Range("便签字号", v => $"{v:0}", 14, 28, 1, preferences.TodoNotesFontSize, v => preferences.TodoNotesFontSize = Math.Round(v));
        var open = todoStore?.Items.Count(i => !i.Completed) ?? 0;
        var total = todoStore?.Items.Count ?? 0;
        panel.Children.Add(new TextBlock
        {
            Text = todoStoreError.Length > 0 ? todoStoreError : $"现有 {total} 张便签，其中 {open} 张未完成。右键便签可钉住、从桌面收起、折叠或删除；也可暂时藏起全部。",
            Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });
        var openTodo = new Button { Content = "打开待办管理", Padding = new Thickness(8), Margin = new Thickness(0, 8, 0, 4) };
        openTodo.Click += (_, _) => OpenTodoWindow();
        panel.Children.Add(openTodo);
        var reset = new Button { Content = "把便签排回屏幕右侧", Padding = new Thickness(8), Margin = new Thickness(0, 4, 0, 4) };
        reset.Click += (_, _) =>
        {
            if (todoStore == null) return;
            foreach (var note in todoNotes.Values) note.Hide();
            try { todoStore.ResetPositions(); }
            catch (System.IO.IOException error) { ReportTodoProblem(error.Message); }
            RefreshTodoNotes();
        };
        panel.Children.Add(reset);
    }
}
