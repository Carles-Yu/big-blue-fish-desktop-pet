using BigBlueFish.Todos;

internal static class TodoClickThroughChecks
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string label) { if (!condition) throw new Exception("Todo click-through verification failed: " + label); checks++; }

        const long noActivateTool = 0x08000000L | 0x80L;
        const long layeredNoActivateTool = 0x00080000L | noActivateTool;

        Check(TodoClickThrough.WithClickThrough(layeredNoActivateTool, true) == (layeredNoActivateTool | 0x20L),
            "Enabling click-through sets WS_EX_TRANSPARENT and keeps layered, no-activate, and tool-window bits");
        Check(TodoClickThrough.WithClickThrough(layeredNoActivateTool | 0x20L, false) == layeredNoActivateTool,
            "Disabling click-through clears only WS_EX_TRANSPARENT");
        Check(TodoClickThrough.WithClickThrough(layeredNoActivateTool, false) == layeredNoActivateTool,
            "Disabling click-through on a window that is not penetrating leaves other bits unchanged");

        Check(!TodoClickThrough.TryParse(null, out _, out _) && !TodoClickThrough.TryParse("", out _, out _) && !TodoClickThrough.TryParse("  ", out _, out _),
            "A missing or blank hotkey stays unbound");
        Check(!TodoClickThrough.TryParse("F7", out _, out _) && !TodoClickThrough.TryParse("Shift+A", out _, out _),
            "A hotkey needs Ctrl, Alt, or Win in addition to a key");
        Check(!TodoClickThrough.TryParse("Ctrl+A+B", out _, out _) && !TodoClickThrough.TryParse("Ctrl+Foo", out _, out _),
            "Unknown or multiple non-modifier keys are rejected");

        Check(TodoClickThrough.TryParse("ctrl+shift+f7", out var modifiers, out var key) && key == 0x76 && modifiers == (TodoClickThrough.ModControl | TodoClickThrough.ModShift),
            "Ctrl+Shift+F7 parses case-insensitively");
        Check(TodoClickThrough.Normalize("ctrl+shift+f7") == "Ctrl+Shift+F7" && TodoClickThrough.Format(modifiers, key) == "Ctrl+Shift+F7",
            "Hotkeys normalize to a stable display form");
        Check(TodoClickThrough.TryParse("Win+Ctrl+X", out var winMods, out var winKey) && winKey == 0x58 && TodoClickThrough.Format(winMods, winKey) == "Win+Ctrl+X",
            "Win and Ctrl format in a stable order");
        Check(TodoClickThrough.Normalize("not a key") == null && TodoClickThrough.Normalize("  ") == null,
            "Invalid hotkeys normalize to unbound");
        Check(TodoClickThrough.TryFormat(TodoClickThrough.ModAlt | TodoClickThrough.ModShift, 0x0D, out var enter) && enter == "Alt+Shift+Enter",
            "Alt+Shift+Enter can be formatted from virtual-key codes");

        return checks;
    }
}
