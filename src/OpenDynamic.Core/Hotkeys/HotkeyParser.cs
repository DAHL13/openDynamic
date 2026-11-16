namespace OpenDynamic.Core.Hotkeys;

/// <summary>
/// Parser and validator for hotkey string representations (e.g. "Win+Ctrl+I", "Ctrl+Alt+Space").
/// </summary>
public static class HotkeyParser
{
    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Space", 0x20 },
        { "PageUp", 0x21 },
        { "Prior", 0x21 },
        { "PageDown", 0x22 },
        { "Next", 0x22 },
        { "End", 0x23 },
        { "Home", 0x24 },
        { "Left", 0x25 },
        { "Up", 0x26 },
        { "Right", 0x27 },
        { "Down", 0x28 },
        { "Insert", 0x2D },
        { "Delete", 0x2E },
        { "Del", 0x2E },
        { "Backspace", 0x08 },
        { "Back", 0x08 },
        { "Tab", 0x09 },
        { "Enter", 0x0D },
        { "Return", 0x0D },
        { "Escape", 0x1B },
        { "Esc", 0x1B },
        { "MediaPlayPause", 0xB3 },
        { "MediaNextTrack", 0xB0 },
        { "MediaPrevTrack", 0xB1 },
        { "MediaStop", 0xB2 },
        { "VolumeMute", 0xAD },
        { "VolumeDown", 0xAE },
        { "VolumeUp", 0xAF }
    };

    static HotkeyParser()
    {
        // Add Function keys F1 - F24 (0x70 to 0x87)
        for (int i = 1; i <= 24; i++)
        {
            NamedKeys[$"F{i}"] = (uint)(0x70 + (i - 1));
        }

        // Add Number keys 0 - 9 (0x30 to 0x39)
        for (int i = 0; i <= 9; i++)
        {
            NamedKeys[i.ToString()] = (uint)(0x30 + i);
        }

        // Add Alphabetic keys A - Z (0x41 to 0x5A)
        for (char c = 'A'; c <= 'Z'; c++)
        {
            NamedKeys[c.ToString()] = c;
        }
    }

    /// <summary>
    /// Attempts to parse a hotkey specification string into a <see cref="HotkeyDefinition"/>.
    /// </summary>
    /// <param name="input">The hotkey string (e.g. "Win+Ctrl+I").</param>
    /// <param name="definition">The parsed hotkey definition, if successful.</param>
    /// <param name="errorMessage">Detailed error message if parsing fails.</param>
    /// <returns>True if successfully parsed; otherwise false.</returns>
    public static bool TryParse(string? input, out HotkeyDefinition? definition, out string? errorMessage)
    {
        definition = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(input))
        {
            errorMessage = "Hotkey string cannot be empty.";
            return false;
        }

        var parts = input.Split(['+', '-'], StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Any(string.IsNullOrEmpty))
        {
            errorMessage = "Hotkey string contains empty key segments.";
            return false;
        }

        HotkeyModifiers modifiers = HotkeyModifiers.None;
        string? primaryKeyToken = null;

        foreach (var part in parts)
        {
            if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Windows", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Super", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & HotkeyModifiers.Windows) != 0)
                {
                    errorMessage = "Duplicate modifier 'Win'.";
                    return false;
                }
                modifiers |= HotkeyModifiers.Windows;
            }
            else if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                     part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & HotkeyModifiers.Control) != 0)
                {
                    errorMessage = "Duplicate modifier 'Ctrl'.";
                    return false;
                }
                modifiers |= HotkeyModifiers.Control;
            }
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & HotkeyModifiers.Alt) != 0)
                {
                    errorMessage = "Duplicate modifier 'Alt'.";
                    return false;
                }
                modifiers |= HotkeyModifiers.Alt;
            }
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                if ((modifiers & HotkeyModifiers.Shift) != 0)
                {
                    errorMessage = "Duplicate modifier 'Shift'.";
                    return false;
                }
                modifiers |= HotkeyModifiers.Shift;
            }
            else
            {
                if (primaryKeyToken != null)
                {
                    errorMessage = $"Multiple primary keys specified: '{primaryKeyToken}' and '{part}'.";
                    return false;
                }
                primaryKeyToken = part;
            }
        }

        if (modifiers == HotkeyModifiers.None)
        {
            errorMessage = "Global hotkey requires at least one modifier key (Win, Ctrl, Alt, or Shift).";
            return false;
        }

        if (primaryKeyToken == null)
        {
            errorMessage = "Missing primary key in hotkey specification.";
            return false;
        }

        if (!NamedKeys.TryGetValue(primaryKeyToken, out uint vk))
        {
            errorMessage = $"Unrecognized key '{primaryKeyToken}'.";
            return false;
        }

        // Always add NoRepeat to prevent duplicate events on key hold
        modifiers |= HotkeyModifiers.NoRepeat;

        // Build normalized representation
        var normalizedParts = new List<string>();
        if ((modifiers & HotkeyModifiers.Windows) != 0) normalizedParts.Add("Win");
        if ((modifiers & HotkeyModifiers.Control) != 0) normalizedParts.Add("Ctrl");
        if ((modifiers & HotkeyModifiers.Alt) != 0) normalizedParts.Add("Alt");
        if ((modifiers & HotkeyModifiers.Shift) != 0) normalizedParts.Add("Shift");

        // Format primary key cleanly (initial uppercase + lowercase tail gives e.g. F1..F24, Del, Space)
        string normalizedKey = primaryKeyToken.Length == 1
            ? primaryKeyToken.ToUpperInvariant()
            : char.ToUpperInvariant(primaryKeyToken[0]) + primaryKeyToken[1..].ToLowerInvariant();

        normalizedParts.Add(normalizedKey);
        string normalizedString = string.Join("+", normalizedParts);

        definition = new HotkeyDefinition(modifiers, vk, normalizedString);
        return true;
    }
}
