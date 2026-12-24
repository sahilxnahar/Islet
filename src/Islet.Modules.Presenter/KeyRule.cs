// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Presenter;

/// <summary>What only Windows can say about a key.</summary>
internal interface IKeyFacts
{
    /// <summary>Whether a key is down at this moment.</summary>
    bool IsHeld(int key);

    /// <summary>
    /// Whether Ctrl and Alt with this key write a character, on the keyboard the person has. On a
    /// German one Ctrl+Alt+Q is @.
    /// </summary>
    bool Writes(int key, int scan, bool shift);
}

/// <summary>
/// Decides which presses may be shown: only a key together with Ctrl, Alt or Win, and never one
/// that writes something. When in doubt it is not shown. A shortcut that is missed is a small
/// thing, and a letter of somebody's password on a shared screen is not.
/// </summary>
internal sealed class KeyRule(IKeyFacts facts)
{
    private const int Shift = 0x10, Control = 0x11, Alt = 0x12, LeftWin = 0x5B, RightWin = 0x5C;

    private bool _leftControl, _rightControl, _leftAlt, _rightAlt, _shift, _leftWin, _rightWin;

    /// <summary>The shortcut to show, or null.</summary>
    /// <param name="extended">One of the keys that were added to the first keyboards: the right Ctrl and Alt, the arrows.</param>
    internal string? Heard(int key, int scan, bool extended, bool down)
    {
        switch (key)
        {
            case Shift or 0xA0 or 0xA1: _shift = down; return null;
            case Control when extended: case 0xA3: _rightControl = down; return null;
            case Control or 0xA2: _leftControl = down; return null;
            case Alt when extended: case 0xA5: _rightAlt = down; return null;
            case Alt or 0xA4: _leftAlt = down; return null;
            case LeftWin: _leftWin = down; return null;
            case RightWin: _rightWin = down; return null;
        }

        if (!down) return null;

        // The right Alt key is how half the world's keyboards write @, € and ż. No telling which.
        if (_rightAlt || facts.IsHeld(0xA5)) return null;

        // Let go while a program run as administrator was in front, which nobody is told about.
        // Believed as long as both agree; otherwise plain typing would look like Ctrl with it.
        var control = Both(ref _leftControl, 0xA2) | Both(ref _rightControl, 0xA3);
        var alt = Both(ref _leftAlt, 0xA4);
        var win = Both(ref _leftWin, LeftWin) | Both(ref _rightWin, RightWin);
        if (!control && !alt && !win) return null;

        if (alt && IsOnNumberPad(key, extended)) return null;
        if (control && alt && facts.Writes(key, scan, _shift)) return null;

        return NameOf(key, control, alt, _shift && facts.IsHeld(Shift), win);
    }

    private bool Both(ref bool heard, int key) => heard &= facts.IsHeld(key);

    /// <summary>Alt and a number on the pad writes a character by its number. Without Num Lock they are arrows.</summary>
    private static bool IsOnNumberPad(int key, bool extended) =>
        key is >= 0x60 and <= 0x6F || (!extended && key is 0x0C or (>= 0x21 and <= 0x28) or 0x2D or 0x2E);

    private static string? NameOf(int key, bool control, bool alt, bool shift, bool win)
    {
        // Sent by a program that types, not by a key.
        if (key is <= 0x07 or 0xE5 or 0xE7 or 0xFF) return null;

        var with = (control ? HotKeyModifiers.Control : 0) | (alt ? HotKeyModifiers.Alt : 0) |
                   (shift ? HotKeyModifiers.Shift : 0) | (win ? HotKeyModifiers.Windows : 0);

        // Key names are what is printed on the keys. Not translated.
        var name = new HotKey(with, (uint)key).ToString();
        var last = name[(name.LastIndexOf('+') + 1)..];
        return last.StartsWith("Key", StringComparison.Ordinal) ? null : name;
    }
}
