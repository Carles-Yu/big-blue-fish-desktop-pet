using BigBlueFish.Todos;
using System;
using System.IO;
using System.Text.Json;

namespace BigBlueFish.Windows;
internal sealed record CompanionSettingsSnapshot(bool Enabled, bool Cloud, bool Gpu, bool Foreground,
    bool LocalBattery, bool CloudBattery, int Speech, int Animation, int Breakfast, int Lunch, int Dinner,
    double Scale, double BubbleScale, int Dwell)
{
    internal static CompanionSettingsSnapshot From(CompanionPreferences p) => new(p.ModelEnabled, p.CloudSelected,
        p.GpuEnabled, p.ForegroundEnabled, p.StopModelOnBattery, p.StopCloudOnBattery, p.SpeechMinMinutes,
        p.AnimationIntervalSeconds, p.BreakfastHour, p.LunchHour, p.DinnerHour, p.Scale, p.BubbleScale, p.BubbleDurationIndex);
    internal bool AllowsPower(bool onAC) => onAC || !(Cloud ? CloudBattery : LocalBattery);
    internal bool MustStop(CompanionSettingsSnapshot next, bool onAC, bool configChanged = false) =>
        Enabled && !next.Enabled || Cloud != next.Cloud || !next.Cloud && Gpu != next.Gpu
        || Foreground != next.Foreground || AllowsPower(onAC) && !next.AllowsPower(onAC)
        || next.Cloud && configChanged;
}

internal sealed class CompanionPreferences
{
    public string? ModelMode { get; set; }
    public bool StopCloudOnBattery { get; set; }
    public DateTimeOffset? QuietUntilUtc { get; set; }
    internal bool CloudSelected => ModelMode == "Cloud";
    internal bool MigrateMode(bool hasCloudKey)
    {
        if (ModelMode is "Local" or "Cloud") return false;
        ModelMode = hasCloudKey ? "Cloud" : "Local";
        return true;
    }
    private static CompanionPreferences Initialize(CompanionPreferences value)
    {
        if (value.MigrateMode(CompanionCloud.TryLoad() != null))
        {
            try { value.Save(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return value;
    }
    public bool ModelEnabled { get; set; } = true;
    public bool GpuEnabled { get; set; } = true;
    public bool PublicInfo { get; set; } = true;
    public bool ForegroundEnabled { get; set; } = true;
    public bool StopModelOnBattery { get; set; } = true;
    public bool HideOnFullscreen { get; set; } = true;
    public bool ShowTaskCardsOnFullscreen { get; set; }
    public bool CursorTaskNotices { get; set; } = true;
    public bool CodexTaskNotices { get; set; } = true;
    public bool GeminiTaskNotices { get; set; } = true;
    public bool AgentWorkbenchEnabled { get; set; } = true;
    public bool AgentAnimations { get; set; } = true;
    public bool SaveTaskSummaries { get; set; }
    public bool McpTaskNotices { get; set; } = true;
    public DateTimeOffset? TaskNoticeMuteUntilUtc { get; set; }

    internal bool TaskNoticeEnabled(string tool) => tool switch
    {
        "Cursor" => CursorTaskNotices,
        "Codex" => CodexTaskNotices,
        "Gemini" => GeminiTaskNotices,
#if !COMPANION_LINUX
        BigBlueFish.DesktopHooks.TaskNoticeStore.McpTool => McpTaskNotices,
#endif
        _ => false
    };

    internal bool TaskNoticesMuted(DateTimeOffset now) => TaskNoticeMuteUntilUtc is { } until && until > now;
    // Todo sticky notes: appearance is the user's choice only, deliberately absent from MCP SettingNames.
    public bool TodoReminders { get; set; } = true;
    public bool TodoAtDue { get; set; } = true;
    public bool TodoAnimate { get; set; } = true;
    public bool TodoDeferQuiet { get; set; } = true;
    public bool TodoDeferFullscreen { get; set; } = true;
    public bool TodoCatchUp { get; set; } = true;
    public int TodoAdvance { get; set; } = 30;
    public int TodoSnooze { get; set; } = 10;
    public string TodoDayTime { get; set; } = "09:00";
    public bool TodoNotesVisible { get; set; } = true;
    public bool TodoNotesTopmost { get; set; } = true;
    public double TodoNotesOpacity { get; set; } = .95;
    public string TodoNotesAppearance { get; set; } = TodoNoteAppearancePreset.CreamPaper;
    public double TodoNotesFontSize { get; set; } = 18;
    public bool TodoNotesShowOnFullscreen { get; set; }
    public bool TodoNotesClickThrough { get; set; }
    public string? TodoNotesClickThroughHotkey { get; set; }
    public bool AutoShowNewMemos { get; set; } = true;
    public double? TodoInboxLeft { get; set; }
    public double? TodoInboxTop { get; set; }
    public bool TodoInboxExpanded { get; set; }
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool McpEnabled { get; set; }
    public bool PuppetMode { get; set; }
    public bool McpChatEnabled { get; set; }
    public bool ChatWebSearchEnabled { get; set; }
    public bool MemoryEnabled { get; set; }
    public bool SyncEnabled { get; set; }
    public string? SyncServerUrl { get; set; }
    public string WeatherRegionCode { get; set; } = CompanionRegions.DefaultCode;
    public double Scale { get; set; } = 1;
    public double BubbleScale { get; set; } = 1;
    public int SpeechMinMinutes { get; set; } = 10;
    internal static readonly (int Min, int Max)[] SpeechRanges = [(2, 3), (3, 5), (5, 8), (10, 16), (15, 23), (20, 30)];
    internal int SpeechRangeIndex => Array.FindIndex(SpeechRanges, r => r.Min == NormalizeSpeechMinimum(SpeechMinMinutes));
    internal static int NormalizeSpeechMinimum(int value) => value switch
    {
        2 or 3 or 5 or 10 or 15 or 20 => value,
        <= 2 => 2,
        <= 4 => 3,
        <= 6 => 5,
        <= 12 => 10,
        <= 17 => 15,
        _ => 20
    };
    internal TimeSpan NextSpeechDelay(Random random)
    {
        var range = SpeechRanges[SpeechRangeIndex];
        return TimeSpan.FromMinutes(range.Min + random.NextDouble() * (range.Max - range.Min));
    }
    public int BubbleDurationIndex { get; set; } = 3;
    public int AnimationIntervalSeconds { get; set; } = 40;
    public int BreakfastHour { get; set; } = 8;
    public int LunchHour { get; set; } = 12;
    public int DinnerHour { get; set; } = 18;
    public string? LastBrushDate { get; set; }

    internal static readonly int[] BubbleDurations =
    {
        5,
        10,
        15,
        30,
        60,
        120,
        180,
        0
    };
    internal static readonly string[] BubbleDurationLabels =
    {
        "5秒",
        "10秒",
        "15秒",
        "30秒",
        "1分钟",
        "2分钟",
        "3分钟",
        "直至下一句"
    };
    public double? Left { get; set; }
    public double? Top { get; set; }

    public static CompanionPreferences Read()
    {
        foreach (var p in new[]
        {
            "preferences.json",
            "preferences.json.bak"
        }

        )
            try
            {
                var s = JsonSerializer.Deserialize<CompanionPreferences>(File.ReadAllText(p));
                if (s != null)
                {
#if COMPANION_SAFE
                    s.McpEnabled = false;
                    s.PuppetMode = false;
                    s.McpChatEnabled = false;
#endif
                    if (!s.McpEnabled) s.PuppetMode = false;
                    s.Scale = Math.Clamp(s.Scale, .5, 2.0);
                    s.BubbleScale = double.IsFinite(s.BubbleScale) ? Math.Clamp(s.BubbleScale, .5, 2.0) : 1;
                    s.AnimationIntervalSeconds = Math.Clamp(s.AnimationIntervalSeconds, 30, 300);
                    s.BreakfastHour = Math.Clamp(s.BreakfastHour, 0, 23);
                    s.LunchHour = Math.Clamp(s.LunchHour, 0, 23);
                    s.DinnerHour = Math.Clamp(s.DinnerHour, 0, 23);
                    s.SpeechMinMinutes = NormalizeSpeechMinimum(s.SpeechMinMinutes);
                    s.BubbleDurationIndex = Math.Clamp(s.BubbleDurationIndex, 0, BubbleDurations.Length - 1);
                    s.WeatherRegionCode = CompanionRegions.District(s.WeatherRegionCode).Code;
                    if (s.TodoAdvance is not (0 or 10 or 30 or 60)) s.TodoAdvance = 30;
                    if (s.TodoSnooze is not (5 or 10 or 30)) s.TodoSnooze = 10;
                    if (!TimeOnly.TryParseExact(s.TodoDayTime, "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)) s.TodoDayTime = "09:00";
                    s.TodoNotesOpacity = double.IsFinite(s.TodoNotesOpacity) ? Math.Clamp(s.TodoNotesOpacity, .4, 1) : .95;
                    s.TodoNotesAppearance = TodoNoteAppearancePreset.Normalize(s.TodoNotesAppearance);
                    s.TodoNotesFontSize = double.IsFinite(s.TodoNotesFontSize) ? Math.Clamp(s.TodoNotesFontSize, 14, 28) : 18;
                    s.TodoNotesClickThroughHotkey = TodoClickThrough.Normalize(s.TodoNotesClickThroughHotkey);
                    return Initialize(s);
                }
            }
            catch
            {
            }

        return Initialize(new());
    }

    public void Save()
    {
        var t = "preferences.json.tmp";
        File.WriteAllText(t, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        if (File.Exists("preferences.json"))
            File.Replace(t, "preferences.json", "preferences.json.bak");
        else
            File.Move(t, "preferences.json");
    }
}

// UTC deadline survives restarts. Inject a clock in verification rather than waiting an hour.
internal sealed class CompanionQuietHours(CompanionPreferences preferences, Func<DateTimeOffset>? clock = null)
{
    private DateTimeOffset Now => (clock ?? (() => DateTimeOffset.UtcNow))();
    internal bool Active => preferences.QuietUntilUtc is { } until && until > Now;
    internal string MenuLabel => Active ? $"恢复主动发言（安静至 {preferences.QuietUntilUtc!.Value.ToLocalTime():HH:mm}）" : "安静一小时";
    internal void Start() => preferences.QuietUntilUtc = Now.AddHours(1);
    internal void Resume() => preferences.QuietUntilUtc = null;
    internal bool Expire()
    {
        if (preferences.QuietUntilUtc == null || Active) return false;
        Resume(); return true;
    }
}
