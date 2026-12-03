using System;
using System.Collections.Generic;
using System.Globalization;

namespace BigBlueFish.Todos;

// Click-through is WS_EX_TRANSPARENT (0x20) on already-layered note and inbox
// windows. Opacity stays on the existing 便签透明度 setting and is never
// derived from this flag. An empty hotkey means unbound.
internal static class TodoClickThrough
{
    public const long TransparentExStyle = 0x20L;
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;
    public const int HotkeyId = 0xBF01;
    public const int WmHotkey = 0x0312;

    public static long WithClickThrough(long exStyle, bool enabled) =>
        enabled ? exStyle | TransparentExStyle : exStyle & ~TransparentExStyle;

    public static string? Normalize(string? text) =>
        TryParse(text, out var modifiers, out var key) ? Format(modifiers, key) : null;

    public static bool TryParse(string? text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        uint key = 0;
        foreach (var part in parts)
        {
            if (TryModifier(part, out var mod))
            {
                modifiers |= mod;
                continue;
            }
            if (key != 0 || !TryKey(part, out key)) return false;
        }
        if (key == 0 || (modifiers & (ModControl | ModAlt | ModWin)) == 0) return false;
        virtualKey = key;
        return true;
    }

    public static string Format(uint modifiers, uint virtualKey)
    {
        var parts = new List<string>();
        if ((modifiers & ModWin) != 0) parts.Add("Win");
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        parts.Add(KeyName(virtualKey) ?? ("Vk" + virtualKey.ToString("X", CultureInfo.InvariantCulture)));
        return string.Join("+", parts);
    }

    public static bool TryFormat(uint modifiers, uint virtualKey, out string text)
    {
        text = "";
        if ((modifiers & (ModControl | ModAlt | ModWin)) == 0 || KeyName(virtualKey) == null) return false;
        text = Format(modifiers, virtualKey);
        return true;
    }

    private static bool TryModifier(string part, out uint modifier)
    {
        modifier = part.ToLowerInvariant() switch
        {
            "ctrl" or "control" => ModControl,
            "alt" => ModAlt,
            "shift" => ModShift,
            "win" or "windows" or "cmd" => ModWin,
            _ => 0
        };
        return modifier != 0;
    }

    private static bool TryKey(string part, out uint virtualKey)
    {
        virtualKey = 0;
        var name = part.Trim();
        if (name.Length == 1)
        {
            char ch = char.ToUpperInvariant(name[0]);
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = ch;
                return true;
            }
            return false;
        }
        if (name.Length >= 2 && (name[0] is 'F' or 'f') && int.TryParse(name[1..], out int function) && function is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + function - 1);
            return true;
        }
        virtualKey = name.ToLowerInvariant() switch
        {
            "space" => 0x20,
            "tab" => 0x09,
            "enter" or "return" => 0x0D,
            "esc" or "escape" => 0x1B,
            "backspace" or "bksp" => 0x08,
            "insert" or "ins" => 0x2D,
            "delete" or "del" => 0x2E,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "left" => 0x25,
            "up" => 0x26,
            "right" => 0x27,
            "down" => 0x28,
            "plus" or "oemplus" => 0xBB,
            "minus" or "oemminus" => 0xBD,
            "comma" or "oemcomma" => 0xBC,
            "period" or "oemperiod" => 0xBE,
            "slash" or "oem2" => 0xBF,
            "tilde" or "oem3" => 0xC0,
            "leftbracket" or "oem4" => 0xDB,
            "backslash" or "oem5" => 0xDC,
            "rightbracket" or "oem6" => 0xDD,
            "quote" or "oem7" => 0xDE,
            "semicolon" or "oem1" => 0xBA,
            _ => 0
        };
        return virtualKey != 0;
    }

    private static string? KeyName(uint virtualKey) => virtualKey switch
    {
        >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
        >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
        >= 0x70 and <= 0x87 => "F" + (virtualKey - 0x70 + 1).ToString(CultureInfo.InvariantCulture),
        0x20 => "Space",
        0x09 => "Tab",
        0x0D => "Enter",
        0x1B => "Escape",
        0x08 => "Backspace",
        0x2D => "Insert",
        0x2E => "Delete",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0xBB => "Plus",
        0xBD => "Minus",
        0xBC => "Comma",
        0xBE => "Period",
        0xBF => "Slash",
        0xC0 => "Tilde",
        0xDB => "LeftBracket",
        0xDC => "Backslash",
        0xDD => "RightBracket",
        0xDE => "Quote",
        0xBA => "Semicolon",
        _ => null
    };
}
