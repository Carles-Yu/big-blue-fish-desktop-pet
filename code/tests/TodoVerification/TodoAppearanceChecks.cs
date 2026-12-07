using BigBlueFish.Todos;

internal static class TodoAppearanceChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string label) { if (!condition) throw new Exception("Todo appearance verification failed: " + label); checks++; }

        Check(TodoNoteAppearancePreset.Normalize(null) == TodoNoteAppearancePreset.CreamPaper, "Missing preset defaults to cream paper");
        Check(TodoNoteAppearancePreset.Normalize("") == TodoNoteAppearancePreset.CreamPaper, "Blank preset defaults to cream paper");
        Check(TodoNoteAppearancePreset.Normalize("奶油纸") == TodoNoteAppearancePreset.CreamPaper, "Chinese cream label normalizes");
        Check(TodoNoteAppearancePreset.Normalize("透明底") == TodoNoteAppearancePreset.Transparent, "Chinese transparent label normalizes");
        Check(TodoNoteAppearancePreset.Normalize("深色撞色") == TodoNoteAppearancePreset.DarkContrast, "Chinese dark label normalizes");
        Check(TodoNoteAppearancePreset.Normalize("Transparent") == TodoNoteAppearancePreset.Transparent, "English transparent id persists");
        Check(TodoNoteAppearancePreset.Normalize("DarkContrast") == TodoNoteAppearancePreset.DarkContrast, "English dark id persists");
        Check(TodoNoteAppearancePreset.Normalize("liquid-glass") == TodoNoteAppearancePreset.CreamPaper, "Unknown presets fall back to cream paper");

        Check(TodoNoteAppearancePreset.CardArgb(TodoNoteAppearancePreset.CreamPaper) == 0xFFFFFBF4, "Cream paper card is #FFFBF4");
        Check(TodoNoteAppearancePreset.InkArgb(TodoNoteAppearancePreset.CreamPaper) == 0xFF506098, "Cream paper ink is hair blue");
        Check(TodoNoteAppearancePreset.CardArgb(TodoNoteAppearancePreset.Transparent) == 0x00FFFBF4, "Transparent card alpha is 0");
        Check(TodoNoteAppearancePreset.InkArgb(TodoNoteAppearancePreset.Transparent) == 0xFF506098, "Transparent mode keeps solid cream-paper ink");
        Check((TodoNoteAppearancePreset.BorderArgb(TodoNoteAppearancePreset.Transparent) >> 24) < 0xFF, "Transparent border is not fully opaque");
        Check(TodoNoteAppearancePreset.CardArgb(TodoNoteAppearancePreset.DarkContrast) == 0xFF1E2533, "Dark contrast card is #1E2533");
        Check(TodoNoteAppearancePreset.InkArgb(TodoNoteAppearancePreset.DarkContrast) == 0xFFF2F5FA, "Dark contrast ink is light");
        Check(TodoNoteAppearancePreset.DoneInkArgb(TodoNoteAppearancePreset.DarkContrast) == 0xFF9AA3B5, "Dark contrast done ink stays readable");

        Check(TodoNoteAppearancePreset.InboxCardArgb == 0xFFFFFBF4, "Inbox cream is independent of note presets");
        Check(TodoNoteAppearancePreset.InboxCardArgb == TodoNoteAppearancePreset.CardArgb(TodoNoteAppearancePreset.CreamPaper), "Inbox cream matches cream-paper card");
        Check(TodoNoteAppearancePreset.InboxCardArgb != TodoNoteAppearancePreset.CardArgb(TodoNoteAppearancePreset.Transparent), "Transparent notes do not change inbox cream");
        Check(TodoNoteAppearancePreset.InboxCardArgb != TodoNoteAppearancePreset.CardArgb(TodoNoteAppearancePreset.DarkContrast), "Dark notes do not change inbox cream");

        Check(TodoNoteAppearancePreset.DisplayName(TodoNoteAppearancePreset.CreamPaper) == "奶油纸", "Cream display name");
        Check(TodoNoteAppearancePreset.DisplayName(TodoNoteAppearancePreset.Transparent) == "透明底", "Transparent display name");
        Check(TodoNoteAppearancePreset.DisplayName(TodoNoteAppearancePreset.DarkContrast) == "深色撞色", "Dark display name");

        return checks;
    }
}
