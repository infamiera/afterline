// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows.Input;
namespace Afterline.Studio;
public partial class StudioWorkspace
{
    private static bool ShortcutMatchesCanaryV3(string? shortcut, KeyEventArgs e)
    {
        if (!TryParseShortcutCanaryV3(shortcut, out Key key, out ModifierKeys modifiers))
            return false;
        Key eventKey = e.Key == Key.System ? e.SystemKey : e.Key;
        return eventKey == key && Keyboard.Modifiers == modifiers;
    }

    private static bool TryParseShortcutCanaryV3(string? shortcut, out Key key, out ModifierKeys modifiers)
    {
        key = Key.None;
        modifiers = ModifierKeys.None;
        if (string.IsNullOrWhiteSpace(shortcut)) return false;

        string[] parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModifierKeys.Control;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModifierKeys.Shift;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModifierKeys.Alt;
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) || part.Equals("Windows", StringComparison.OrdinalIgnoreCase))
                modifiers |= ModifierKeys.Windows;
            else
            {
                string keyName = part.Equals("Enter", StringComparison.OrdinalIgnoreCase) ? nameof(Key.Return)
                    : part.Equals("Esc", StringComparison.OrdinalIgnoreCase) ? nameof(Key.Escape)
                    : part;
                if (!Enum.TryParse(keyName, true, out key))
                    return false;
            }
        }
        return key != Key.None;
    }

    private static bool IsModifierKeyCanaryV3(Key key)
        => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    private static string FormatShortcutCanaryV3(Key key, ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(key switch
        {
            Key.Return => "Enter",
            Key.Escape => "Esc",
            _ => key.ToString()
        });
        return string.Join('+', parts);
    }

}
