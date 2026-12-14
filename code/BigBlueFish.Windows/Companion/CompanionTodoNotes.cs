using BigBlueFish.Todos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace BigBlueFish.Windows;

// Phase-one todo sticky notes. Separate from the task-end notice cards (notify_task, left top, click to dismiss)
// and from the memory database: the data lives in its own local file and survives restarts.
public partial class MainWindow : ICompanionTodoSnapHost
{
    private TodoStore? todoStore;
    private string todoStoreError = "";
    private readonly Dictionary<string, CompanionTodoNote> todoNotes = new();
    private bool todoRefreshQueued;
    private bool? todoNotesShown;
    private CompanionTodoSnapGuides? snapGuides;
    private CompanionTodoInbox? todoInbox;

    private void StartTodoNotes()
    {
        if (companionClosed) return;
        if (todoStore == null)
        {
            try
            {
                todoStore = new TodoStore(TodoStore.DefaultDirectory());
                todoStore.Changed += QueueTodoRefresh;
                StartTodoReminders(todoStore);
                if (todoStore.RecoveryMessage is { } message)
                    Dispatcher.BeginInvoke(() => ReportTodoProblem(message));
            }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
            {
                todoStoreError = "便签数据目录无法使用：" + error.Message;
                return;
            }
        }
        RefreshTodoNotes();
        StartTodoInbox();
    }

    private void StopTodoNotes()
    {
        StopTodoReminders();
        snapGuides?.HideGuides();
        if (snapGuides != null)
        {
            try { snapGuides.Close(); } catch { }
            snapGuides = null;
        }
        foreach (var note in todoNotes.Values.ToArray())
            try { note.Close(); } catch { }
        todoNotes.Clear();
        if (todoInbox != null)
        {
            try { todoInbox.CloseInbox(); } catch { }
            todoInbox = null;
        }
    }

    private void QueueTodoRefresh()
    {
        if (todoRefreshQueued) return;
        todoRefreshQueued = true;
        // Deferred so a note may finish its own click handler before it is re-rendered or closed.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { todoRefreshQueued = false; RefreshTodoNotes(); });
    }

    private TodoNoteAppearance TodoAppearance => new(preferences.TodoNotesTopmost, preferences.TodoNotesOpacity, preferences.TodoNotesFontSize, preferences.TodoNotesAppearance);

    private bool TodoNotesShouldShow(bool fullscreen) => preferences.TodoNotesVisible && (!fullscreen || preferences.TodoNotesShowOnFullscreen);

    private void RefreshTodoNotes(bool resetLayout = false)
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
        bool desktopOn = preferences.TodoNotesVisible;
        todoNotesShown = show;
        foreach (var item in todoStore.Items)
        {
            if (TodoStore.ShouldShowOnDesktop(item, desktopOn)) continue;
            if (todoNotes.TryGetValue(item.Id, out var hidden))
            {
                try { hidden.Close(); } catch { }
                todoNotes.Remove(item.Id);
            }
        }
        foreach (var item in todoStore.Items)
        {
            if (!TodoStore.ShouldShowOnDesktop(item, desktopOn)) continue;
            if (!todoNotes.TryGetValue(item.Id, out var note))
            {
                note = new CompanionTodoNote(todoStore, item, look, ReportTodoProblem, HideAllTodoNotes);
                todoNotes[item.Id] = note;
            }
            else note.Update(item, look);
            note.SnapHost = this;
            if (CompanionTodoSnap.HasPosition(item.Left, item.Top))
                ClampTodoNote(note, item);
        }
        var area = PrimaryWorkAreaLogical();
        var layout = new List<CompanionTodoSnap.LayoutItem>();
        foreach (var item in todoStore.Items)
        {
            if (!TodoStore.ShouldShowOnDesktop(item, desktopOn))
            {
                layout.Add(new CompanionTodoSnap.LayoutItem(item.Id, item.Left, item.Top, 0, 0, false));
                continue;
            }
            var note = todoNotes[item.Id];
            double width = note.ActualWidth >= 1 ? note.ActualWidth : CompanionTodoNote.WidthFor(preferences.TodoNotesFontSize);
            layout.Add(new CompanionTodoSnap.LayoutItem(item.Id, resetLayout ? null : item.Left, resetLayout ? null : item.Top, width, note.MeasurePlacementHeight(), true));
        }
        var placements = CompanionTodoSnap.PlaceUnpositioned(layout, ToScreenBox(area));
        try { todoStore.SetPositions(placements.Select(x => (x.Id, x.Left, x.Top))); }
        catch (System.IO.IOException error) { ReportTodoProblem(error.Message); placements = []; }
        foreach (var placed in placements)
        {
            if (!todoNotes.TryGetValue(placed.Id, out var note)) continue;
            note.Left = placed.Left;
            note.Top = placed.Top;
        }
        foreach (var item in todoStore.Items)
        {
            if (!todoNotes.TryGetValue(item.Id, out var note)) continue;
            if (show && !note.IsVisible) note.Show();
            else if (!show && note.IsVisible) note.Hide();
            if (show) note.Topmost = look.Topmost;
            note.SetClickThrough(preferences.TodoNotesClickThrough);
        }
        todoInbox?.Sync();
    }

    private void StartTodoInbox()
    {
        if (todoStore == null || companionClosed || todoInbox != null) return;
        todoInbox = new CompanionTodoInbox(
            todoStore, preferences, ReportTodoProblem, OpenTodoWindow, SaveCompanion,
            PrimaryWorkAreaLogical, VisibleDesktopNoteBoxes, TodoInboxShouldShow);
        todoInbox.Sync();
    }

    private bool TodoInboxShouldShow(bool fullscreen) => !fullscreen || preferences.TodoNotesShowOnFullscreen;

    // Per-tick check: only flips visibility, never rebuilds note content.
    private void SyncTodoNoteVisibility(bool fullscreen)
    {
        todoInbox?.SyncVisibility(fullscreen);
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

    private void ClampTodoNote(CompanionTodoNote note, TodoItem item)
    {
        var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        double width = CompanionTodoNote.WidthFor(preferences.TodoNotesFontSize);
        // Keep a remembered note reachable if a monitor was removed.
        note.Left = Math.Clamp(item.Left!.Value, virtualScreen.Left - width + 60, virtualScreen.Right - 60);
        note.Top = Math.Clamp(item.Top!.Value, virtualScreen.Top, virtualScreen.Bottom - 40);
    }

    void ICompanionTodoSnapHost.WhileDragging(CompanionTodoNote note, double left, double top, double width, double height, bool alt, out double snappedLeft, out double snappedTop)
    {
        var area = SnapWorkArea(note, left, top, width, height);
        var work = ToScreenBox(area);
        var targets = VisibleSnapTargets(note, work);
        var result = CompanionTodoSnap.Snap(left, top, width, height, targets, work, alt);
        snappedLeft = result.Left;
        snappedTop = result.Top;
        if (result.Guides.Count > 0)
        {
            snapGuides ??= new CompanionTodoSnapGuides();
            snapGuides.ShowGuides(area, result.Guides);
        }
        else snapGuides?.HideGuides();
    }

    void ICompanionTodoSnapHost.EndDrag(CompanionTodoNote note) => snapGuides?.HideGuides();

    private List<CompanionTodoSnap.NoteBox> VisibleSnapTargets(CompanionTodoNote except, CompanionTodoSnap.ScreenBox work)
    {
        var list = new List<CompanionTodoSnap.NoteBox>();
        if (todoStore == null) return list;
        foreach (var item in todoStore.Items)
        {
            if (item.Id == except.TodoId) continue;
            if (!TodoStore.ShouldShowOnDesktop(item, preferences.TodoNotesVisible)) continue;
            if (!todoNotes.TryGetValue(item.Id, out var n) || !n.IsVisible) continue;
            var box = BoxOf(n);
            if (CompanionTodoSnap.IsOnScreen(box, work))
                list.Add(box);
        }
        return list;
    }

    private CompanionTodoSnap.NoteBox BoxOf(CompanionTodoNote note)
    {
        double width = note.ActualWidth >= 1 ? note.ActualWidth : (note.Width > 0 ? note.Width : CompanionTodoNote.WidthFor(preferences.TodoNotesFontSize));
        double height = note.MeasurePlacementHeight();
        return new CompanionTodoSnap.NoteBox(note.Left, note.Top, width, height);
    }

    private IReadOnlyList<CompanionTodoSnap.NoteBox> VisibleDesktopNoteBoxes()
    {
        var list = new List<CompanionTodoSnap.NoteBox>();
        if (todoStore == null) return list;
        foreach (var item in todoStore.Items)
        {
            if (!TodoStore.ShouldShowOnDesktop(item, preferences.TodoNotesVisible)) continue;
            if (!todoNotes.TryGetValue(item.Id, out var note) || !note.IsVisible) continue;
            list.Add(BoxOf(note));
        }
        return list;
    }

    private Rect PrimaryWorkAreaLogical()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return CompanionNative.TryGetPrimaryMonitorWorkArea(out var primary)
            ? LogicalWorkArea(primary, dpi)
            : SystemParameters.WorkArea;
    }

    private Rect SnapWorkArea(CompanionTodoNote note, double left, double top, double width, double height)
    {
        var dpi = VisualTreeHelper.GetDpi(note);
        int px = (int)Math.Round((left + width / 2) * dpi.DpiScaleX);
        int py = (int)Math.Round((top + height / 2) * dpi.DpiScaleY);
        if (CompanionNative.TryGetMonitorWorkAreaFromPoint(px, py, out var work)
            || CompanionNative.TryGetMonitorWorkAreaFromWindow(new WindowInteropHelper(note).Handle, out work))
            return LogicalWorkArea(work, dpi);
        return PrimaryWorkAreaLogical();
    }

    private static Rect LogicalWorkArea(CompanionNative.Rect pixels, DpiScale dpi) =>
        new(pixels.Left / dpi.DpiScaleX, pixels.Top / dpi.DpiScaleY,
            (pixels.Right - pixels.Left) / dpi.DpiScaleX, (pixels.Bottom - pixels.Top) / dpi.DpiScaleY);

    private static CompanionTodoSnap.ScreenBox ToScreenBox(Rect area) =>
        new(area.Left, area.Top, area.Width, area.Height);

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
        if (todoStore == null) StartTodoNotes();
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
            box.Click += (_, _) => { change(box.IsChecked == true); SaveCompanion(); QueueTodoRefresh(); CheckTodoReminders(); };
            panel.Children.Add(box);
        }
        Toggle("显示待办便签", preferences.TodoNotesVisible, v => preferences.TodoNotesVisible = v);
        Toggle("便签置顶", preferences.TodoNotesTopmost, v => preferences.TodoNotesTopmost = v);
        Toggle("鼠标穿透", preferences.TodoNotesClickThrough, v => preferences.TodoNotesClickThrough = v);
        panel.Children.Add(new TextBlock
        {
            Text = "开启后点击会穿过全部桌面便签和待办收纳箱，落到下面的窗口，透明度不变。因为点不到便签本身，请用托盘「解除鼠标穿透」或下面的快捷键解锁。",
            Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
        });
        AddClickThroughHotkeySettings(panel);
        Toggle("其他应用全屏时显示便签", preferences.TodoNotesShowOnFullscreen, v => preferences.TodoNotesShowOnFullscreen = v);
        Toggle("新备忘录自动贴到桌面", preferences.AutoShowNewMemos, v => preferences.AutoShowNewMemos = v);
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            if (!companionClosed) { SaveCompanion(); QueueTodoRefresh(); }
        };
        Slider Range(string name, Func<double, string> format, double min, double max, double step, double value, Action<double> change)
        {
            var label = new TextBlock { Text = name + "：" + format(value), Margin = new Thickness(0, 12, 0, 4) };
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true };
            System.Windows.Automation.AutomationProperties.SetName(slider, name);
            slider.ValueChanged += (_, _) => { change(slider.Value); label.Text = name + "：" + format(slider.Value); debounce.Stop(); debounce.Start(); };
            panel.Children.Add(label); panel.Children.Add(slider);
            return slider;
        }
        panel.Children.Add(new TextBlock { Text = "便签外观", Margin = new Thickness(0, 12, 0, 4) });
        var appearanceRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        string currentLook = TodoNoteAppearancePreset.Normalize(preferences.TodoNotesAppearance);
        void AppearancePreset(string label, string value)
        {
            var radio = new RadioButton
            {
                Content = label,
                GroupName = "TodoNoteAppearance",
                IsChecked = currentLook == value,
                Margin = new Thickness(0, 0, 16, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            radio.Checked += (_, _) =>
            {
                if (radio.IsChecked != true) return;
                preferences.TodoNotesAppearance = value;
                SaveCompanion();
                RefreshTodoNotes();
            };
            appearanceRow.Children.Add(radio);
        }
        AppearancePreset("奶油纸", TodoNoteAppearancePreset.CreamPaper);
        AppearancePreset("透明底", TodoNoteAppearancePreset.Transparent);
        AppearancePreset("深色撞色", TodoNoteAppearancePreset.DarkContrast);
        panel.Children.Add(appearanceRow);
        panel.Children.Add(new TextBlock
        {
            Text = "只改变桌面便签的底色和字色；收纳箱仍是奶油底。透明底不会改「便签透明度」。",
            Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4)
        });
        Range("便签透明度", v => $"{v:P0}", .4, 1, .05, preferences.TodoNotesOpacity, v => preferences.TodoNotesOpacity = Math.Round(v, 2));
        Range("便签字号", v => $"{v:0}", 14, 28, 1, preferences.TodoNotesFontSize, v => preferences.TodoNotesFontSize = Math.Round(v));
        var open = todoStore?.Items.Count(i => !i.Completed) ?? 0;
        var total = todoStore?.Items.Count ?? 0;
        panel.Children.Add(new TextBlock
        {
            Text = todoStoreError.Length > 0 ? todoStoreError : todoStore?.RecoveryMessage ?? $"现有 {total} 张便签，其中 {open} 张未完成。右键便签可钉住、从桌面收起、折叠或删除；也可暂时藏起全部。",
            Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });
        var openTodo = new Button { Content = "打开待办管理", Padding = new Thickness(8), Margin = new Thickness(0, 8, 0, 4) };
        openTodo.Click += (_, _) => OpenTodoWindow();
        panel.Children.Add(openTodo);
        var reset = new Button { Content = "把便签排回屏幕右侧", Padding = new Thickness(8), Margin = new Thickness(0, 4, 0, 4) };
        reset.Click += (_, _) =>
        {
            if (todoStore == null) return;
            RefreshTodoNotes(true);
        };
        var folder = new Button { Content = "打开待办数据目录", Padding = new Thickness(8) };
        folder.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { TodoStore.DefaultDirectory() } }); }
            catch (System.ComponentModel.Win32Exception error) { ReportTodoProblem(error.Message); }
        };
        panel.Children.Add(folder);
        panel.Children.Add(new TextBlock { Text = "待办提醒", FontWeight = FontWeights.Bold, Margin = new Thickness(0,16,0,4) });
        Toggle("开启待办提醒", preferences.TodoReminders, v => preferences.TodoReminders = v);
        Toggle("到期时提醒", preferences.TodoAtDue, v => preferences.TodoAtDue = v);
        Toggle("提醒时播放鱼鱼动作", preferences.TodoAnimate, v => preferences.TodoAnimate = v);
        Toggle("安静时段延后提醒", preferences.TodoDeferQuiet, v => preferences.TodoDeferQuiet = v);
        Toggle("全屏时延后提醒", preferences.TodoDeferFullscreen, v => preferences.TodoDeferFullscreen = v);
        Toggle("启动时补发错过的提醒", preferences.TodoCatchUp, v => preferences.TodoCatchUp = v);
        void Minutes(string label, int[] choices, int current, Action<int> change)
        {
            panel.Children.Add(new TextBlock { Text = label });
            var pick = new ComboBox { ItemsSource = choices, SelectedItem = current, Margin = new Thickness(0,4,0,8) };
            pick.SelectionChanged += (_,_) => { change((int)pick.SelectedItem); SaveCompanion(); };
            panel.Children.Add(pick);
        }
        Minutes("默认提前分钟数（0 表示仅到期）", [0,10,30,60], preferences.TodoAdvance, v =>
        {
            preferences.TodoAdvance = v;
            if (todoStore != null) todoStore.DefaultAdvance = v;
        });
        Minutes("默认稍后提醒分钟数", [5,10,30], preferences.TodoSnooze, v => preferences.TodoSnooze = v);
        panel.Children.Add(new TextBlock { Text = "仅日期任务提醒时间（HH:mm）" });
        var dayTime = new TextBox { Text = preferences.TodoDayTime, MaxLength = 5 };
        dayTime.LostFocus += (_,_) =>
        {
            if (TimeOnly.TryParseExact(dayTime.Text,"HH:mm",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _))
            { preferences.TodoDayTime = dayTime.Text; SaveCompanion(); }
            else dayTime.Text = preferences.TodoDayTime;
        };
        panel.Children.Add(dayTime);
        panel.Children.Add(reset);
    }

    private void AddClickThroughHotkeySettings(StackPanel panel)
    {
        string Display() => string.IsNullOrEmpty(preferences.TodoNotesClickThroughHotkey)
            ? "未绑定"
            : preferences.TodoNotesClickThroughHotkey;
        var label = new TextBlock { Text = "鼠标穿透快捷键：" + Display(), Margin = new Thickness(0, 8, 0, 4) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var set = new Button { Content = "设置快捷键", Padding = new Thickness(8), Margin = new Thickness(0, 0, 8, 0) };
        var clear = new Button { Content = "清除", Padding = new Thickness(8) };
        bool listening = false;
        void StopListen()
        {
            listening = false;
            set.Content = "设置快捷键";
        }
        set.Click += (_, _) =>
        {
            listening = true;
            set.Content = "请按下组合键…";
            set.Focus();
        };
        set.PreviewKeyDown += (_, e) =>
        {
            if (!listening) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
                return;
            if (key == Key.Escape)
            {
                StopListen();
                return;
            }
            uint modifiers = 0;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= TodoClickThrough.ModControl;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= TodoClickThrough.ModAlt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= TodoClickThrough.ModShift;
            if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= TodoClickThrough.ModWin;
            uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
            if (!TodoClickThrough.TryFormat(modifiers, virtualKey, out var text)) return;
            preferences.TodoNotesClickThroughHotkey = text;
            label.Text = "鼠标穿透快捷键：" + text;
            StopListen();
            SaveCompanion();
            RegisterClickThroughHotkey();
        };
        set.LostKeyboardFocus += (_, _) => { if (listening) StopListen(); };
        clear.Click += (_, _) =>
        {
            preferences.TodoNotesClickThroughHotkey = null;
            label.Text = "鼠标穿透快捷键：未绑定";
            StopListen();
            SaveCompanion();
            RegisterClickThroughHotkey();
        };
        row.Children.Add(set);
        row.Children.Add(clear);
        panel.Children.Add(label);
        panel.Children.Add(row);
    }

    private void ApplyTodoClickThrough()
    {
        foreach (var note in todoNotes.Values)
            note.SetClickThrough(preferences.TodoNotesClickThrough);
        todoInbox?.ApplyClickThrough();
    }

    private void SetTodoClickThrough(bool enabled)
    {
        if (preferences.TodoNotesClickThrough == enabled)
        {
            ApplyTodoClickThrough();
            return;
        }
        preferences.TodoNotesClickThrough = enabled;
        SaveCompanion();
        ApplyTodoClickThrough();
        refreshCompanionSettings?.Invoke();
    }

    private void ToggleTodoClickThrough() => SetTodoClickThrough(!preferences.TodoNotesClickThrough);

    private void UnlockTodoClickThrough()
    {
        if (preferences.TodoNotesClickThrough) SetTodoClickThrough(false);
    }

    private bool clickThroughHotkeyRegistered;

    private void RegisterClickThroughHotkey()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        UnregisterClickThroughHotkey();
        if (!TodoClickThrough.TryParse(preferences.TodoNotesClickThroughHotkey, out var modifiers, out var virtualKey))
            return;
        if (!CompanionNative.RegisterHotKey(hwnd, TodoClickThrough.HotkeyId, modifiers | TodoClickThrough.ModNoRepeat, virtualKey))
        {
            ReportTodoProblem("鼠标穿透快捷键注册失败，可能已被其他程序占用。");
            return;
        }
        clickThroughHotkeyRegistered = true;
    }

    private void UnregisterClickThroughHotkey()
    {
        if (!clickThroughHotkeyRegistered) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            CompanionNative.UnregisterHotKey(hwnd, TodoClickThrough.HotkeyId);
        clickThroughHotkeyRegistered = false;
    }
}
