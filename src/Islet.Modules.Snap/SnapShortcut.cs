// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Windows.Input;

namespace Islet.Modules.Snap;

/// <summary>
/// One shortcut: a set of modifiers and a key.
///
/// Stored and shown as text ("Ctrl+Alt+Left"), because a settings file full of
/// virtual key codes is a settings file nobody can fix by hand. WPF's
/// <see cref="Key"/> enum is the vocabulary on both sides, so the recorder in the
/// settings page and the file on disk agree by construction.
/// </summary>
public readonly record struct SnapShortcut(ModifierKeys Modifiers, Key Key)
{
    /// <summary>Nothing bound. A position may legitimately have no shortcut.</summary>
    public static SnapShortcut None => new(ModifierKeys.None, Key.None);

    public bool IsBound => Key != Key.None;

    /// <summary>
    /// A bare key, or a key with Shift alone, would swallow that key for every
    /// application on the machine. RegisterHotKey is happy to do it; this module
    /// is not.
    /// </summary>
    public bool IsUsable =>
        IsBound && (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0;

    /// <summary>The flags RegisterHotKey wants, with auto-repeat suppressed.</summary>
    internal uint Win32Modifiers
    {
        get
        {
            var flags = NativeMethods.ModNoRepeat;

            if ((Modifiers & ModifierKeys.Alt) != 0) flags |= NativeMethods.ModAlt;
            if ((Modifiers & ModifierKeys.Control) != 0) flags |= NativeMethods.ModControl;
            if ((Modifiers & ModifierKeys.Shift) != 0) flags |= NativeMethods.ModShift;
            if ((Modifiers & ModifierKeys.Windows) != 0) flags |= NativeMethods.ModWin;

            return flags;
        }
    }

    internal uint Win32Key => (uint)KeyInterop.VirtualKeyFromKey(Key);

    public override string ToString()
    {
        if (!IsBound) return string.Empty;

        var parts = new List<string>(4);

        // Fixed order, so the same shortcut is always written the same way and the
        // settings file does not churn.
        if ((Modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((Modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((Modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((Modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");

        parts.Add(Key.ToString());

        return string.Join("+", parts);
    }

    /// <summary>The same thing, written the way a person reads it.</summary>
    public string ToDisplayString()
    {
        if (!IsBound) return "Not set";

        var text = ToString();

        // "D1" and "NumPad7" are enum spellings, not key-cap spellings.
        var key = Key.ToString();
        var shown = key switch
        {
            _ when key.Length == 2 && key[0] == 'D' && char.IsAsciiDigit(key[1]) => key[1..],
            _ when key.StartsWith("NumPad", StringComparison.Ordinal) => "Num " + key["NumPad".Length..],
            "Return" => "Enter",
            "Back" => "Backspace",
            "Oem3" => "`",
            _ => key,
        };

        return string.Concat(text.AsSpan(0, text.Length - key.Length), shown);
    }

    /// <summary>
    /// Reads "Ctrl+Alt+Left" back. Unknown text is a miss rather than a throw:
    /// the file can be hand-edited, and a typo should cost one shortcut, not the
    /// whole settings file.
    /// </summary>
    public static bool TryParse(string? text, out SnapShortcut shortcut)
    {
        shortcut = None;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var modifiers = ModifierKeys.None;
        var key = Key.None;

        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModifierKeys.Control;
                    continue;
                case "ALT":
                    modifiers |= ModifierKeys.Alt;
                    continue;
                case "SHIFT":
                    modifiers |= ModifierKeys.Shift;
                    continue;
                case "WIN":
                case "WINDOWS":
                    modifiers |= ModifierKeys.Windows;
                    continue;
            }

            if (key != Key.None) return false;
            if (!Enum.TryParse(raw, ignoreCase: true, out key) || key == Key.None) return false;
        }

        if (key == Key.None) return false;

        shortcut = new SnapShortcut(modifiers, key);
        return true;
    }

    /// <summary>
    /// What a key press in the settings recorder means. Returns false while only
    /// modifiers are down, which is every press on the way to a real shortcut.
    /// </summary>
    internal static bool FromKeyPress(Key pressed, ModifierKeys modifiers, [NotNullWhen(true)] out SnapShortcut? shortcut)
    {
        shortcut = null;

        // WPF reports Alt-combinations as Key.System with the real key in
        // SystemKey; the caller unwraps that before getting here.
        if (pressed is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin
            or Key.System or Key.None)
        {
            return false;
        }

        shortcut = new SnapShortcut(modifiers, pressed);
        return true;
    }
}
