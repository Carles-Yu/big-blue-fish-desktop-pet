using System;

namespace BigBlueFish.Todos;

// Global desktop sticky-note look. Inbox keeps its own cream fill and ignores this.
// Color presets never touch Window.Opacity or click-through styles.
internal static class TodoNoteAppearancePreset
{
    public const string CreamPaper = "CreamPaper";
    public const string Transparent = "Transparent";
    public const string DarkContrast = "DarkContrast";

    // Inbox cream stays fixed even when desktop notes switch presets.
    public const uint InboxCardArgb = 0xFFFFFBF4;

    public static string Normalize(string? value) => value switch
    {
        Transparent or "透明底" => Transparent,
        DarkContrast or "深色撞色" => DarkContrast,
        CreamPaper or "奶油纸" => CreamPaper,
        _ => CreamPaper
    };

    public static string DisplayName(string? value) => Normalize(value) switch
    {
        Transparent => "透明底",
        DarkContrast => "深色撞色",
        _ => "奶油纸"
    };

    public static bool IsTransparent(string? value) => Normalize(value) == Transparent;
    public static bool IsDark(string? value) => Normalize(value) == DarkContrast;

    public static uint CardArgb(string? value) => Normalize(value) switch
    {
        Transparent => 0x00FFFBF4,
        DarkContrast => 0xFF1E2533,
        _ => 0xFFFFFBF4
    };

    public static uint InkArgb(string? value) => Normalize(value) switch
    {
        DarkContrast => 0xFFF2F5FA,
        _ => 0xFF506098
    };

    public static uint DoneInkArgb(string? value) => Normalize(value) switch
    {
        DarkContrast => 0xFF9AA3B5,
        _ => 0xFF96A0BA
    };

    public static uint BorderArgb(string? value) => Normalize(value) switch
    {
        Transparent => 0xA0506098,
        DarkContrast => 0xFF8FA0C8,
        _ => 0xFF506098
    };

    public static (byte a, byte r, byte g, byte b) Parts(uint argb) =>
        ((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}
