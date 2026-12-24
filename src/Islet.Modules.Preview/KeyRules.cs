// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Preview;

/// <summary>What a key press asks for.</summary>
internal enum KeyAct
{
    Nothing,
    Show,
    Close,

    /// <summary>The files may have changed places under the preview.</summary>
    Follow,
}

/// <param name="Take">True when the key must not go on to File Explorer.</param>
internal readonly record struct KeyAnswer(KeyAct Act, bool Take = false);

/// <summary>
/// Which key presses are for the preview.
///
/// <para><b>Space is never taken away.</b> A file that is selected in File Explorer stays selected
/// when Space is pressed on it, and nothing else happens, so there is nothing to protect
/// Explorer from. That makes the worst mistake this class can make a window nobody asked for,
/// and never a space missing from somebody's file name.</para>
///
/// <para>Escape is taken, but only while a preview is open and the file list has the keyboard:
/// passed on, it would also call off a cut that somebody is halfway through.</para>
///
/// No clock and no windows in here, so that the rules can be checked.
/// </summary>
internal sealed class KeyRules
{
    internal const int Space = 0x20, Escape = 0x1B, Packet = 0xE7;

    /// <summary>
    /// Type a few letters in Explorer and it looks for a file that starts with them, and "my n"
    /// has a space in it. Explorer forgets the letters after about a second: measured. Twice
    /// that, because on a slow day a second here is not a second there.
    /// </summary>
    internal const long StillTypingMs = 2000;

    private long _typedAt = long.MinValue / 2;
    private bool _spaceIsDown, _tookEscape;

    /// <param name="withModifier">Ctrl, Alt, Shift or a Windows key is down.</param>
    /// <param name="inFileList">Asked only when the answer matters, because it is most of the work.</param>
    /// <param name="open">Whether a preview is on screen.</param>
    internal KeyAnswer Down(int key, bool withModifier, long now, Func<bool> inFileList, bool open)
    {
        if (key == Space)
        {
            // Held down, it repeats. Only the first one counts, or the window would flicker.
            if (_spaceIsDown) return default;
            _spaceIsDown = true;

            if (withModifier) return default;
            if (now - _typedAt < StillTypingMs)
            {
                _typedAt = now;
                return default;
            }

            return inFileList() ? new(open ? KeyAct.Close : KeyAct.Show) : default;
        }

        if (key == Escape)
        {
            _typedAt = long.MinValue / 2;
            if (!open || withModifier || !inFileList()) return default;
            _tookEscape = true;
            return new(KeyAct.Close, Take: true);
        }

        if (Moves(key))
        {
            _typedAt = long.MinValue / 2;
            return open ? new(KeyAct.Follow) : default;
        }

        // Shift is typing too. Ctrl and Alt are not, but counting them only makes Space wait.
        if (Types(key)) _typedAt = now;
        return default;
    }

    /// <summary>Whether to take the key coming up, which goes with having taken it going down.</summary>
    internal bool Up(int key)
    {
        if (key == Space) _spaceIsDown = false;
        if (key != Escape || !_tookEscape) return false;
        _tookEscape = false;
        return true;
    }

    /// <summary>Enter, Tab, and everything from Page Up to the arrows. Whatever was being typed is over.</summary>
    private static bool Moves(int key) => key is 0x0D or 0x09 or (>= 0x21 and <= 0x28);

    /// <summary>
    /// Anything that puts a character somewhere: digits, letters, the number pad, punctuation,
    /// what an input method makes of a key, and characters sent by another program.
    /// </summary>
    internal static bool Types(int key) =>
        key is (>= 0x30 and <= 0x5A) or (>= 0x60 and <= 0x6F) or (>= 0xBA and <= 0xE2) or 0xE5 or Packet or 0x08;
}
