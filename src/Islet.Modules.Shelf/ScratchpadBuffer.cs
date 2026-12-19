// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Islet.Core;

namespace Islet.Modules.Shelf;

/// <summary>
/// The scratchpad: one buffer of plain text, and the rule about when it is written.
///
/// There is no document, no file name and no Save. The value of the thing is
/// entirely that it is instant — a dialog asking where to put it would make it
/// slower than opening Notepad, and then there would be no reason for it to exist.
///
/// The debounce lives here rather than in the window, driven by a clock that is
/// handed in, so that the rule the checks exercise is the rule that ships. The
/// window owns a timer and does nothing but call <see cref="Tick"/> with the
/// current time.
/// </summary>
public sealed class ScratchpadBuffer
{
    /// <summary>
    /// How long typing has to stop before the note is written.
    ///
    /// Short enough that no realistic interruption loses more than a sentence, long
    /// enough that a paragraph typed at speed is one write rather than two hundred.
    /// </summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// A ceiling on the debounce. Someone typing steadily for ten minutes never
    /// stops for a second and a half, and without this their note would never be
    /// written at all. After this long with unsaved text it is written regardless.
    /// </summary>
    public static readonly TimeSpan MaxDeferral = TimeSpan.FromSeconds(15);

    private readonly string _path;
    private string _text = "";
    private string _saved = "";
    private DateTime _dirtySince;
    private DateTime _lastChange;
    private bool _dirty;

    /// <summary>
    /// A scratchpad reading and writing scratchpad.txt in
    /// <paramref name="directory"/>, or in %APPDATA%\Islet when that is null. The
    /// parameter exists for the checks, which must never touch the user's own note.
    /// </summary>
    public ScratchpadBuffer(string? directory = null) =>
        _path = Path.Combine(directory ?? Log.Directory, "scratchpad.txt");

    public string FilePath => _path;

    /// <summary>What is in the buffer right now.</summary>
    public string Text => _text;

    /// <summary>True while there is text that has not reached the disk.</summary>
    public bool IsDirty => _dirty;

    /// <summary>How many times the buffer has been written. For the checks.</summary>
    public int Writes { get; private set; }

    /// <summary>Reads the note off disk, replacing whatever is in the buffer.</summary>
    public void Load()
    {
        _text = ScratchpadFile.Read(_path);
        _saved = _text;
        _dirty = false;
    }

    /// <summary>
    /// Takes new text from the editor and restarts the debounce.
    ///
    /// Text identical to what is already there is not a change: WPF raises
    /// TextChanged for things that did not change the text, and each one would
    /// otherwise push the save further away.
    /// </summary>
    public void Set(string text, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (string.Equals(text, _text, StringComparison.Ordinal)) return;

        _text = text;
        _lastChange = nowUtc;

        if (!_dirty)
        {
            _dirty = true;
            _dirtySince = nowUtc;
        }
    }

    /// <summary>
    /// Whether the note is due to be written at <paramref name="nowUtc"/> — typing
    /// has been stopped for <see cref="SaveDelay"/>, or it has been unsaved for
    /// <see cref="MaxDeferral"/> whatever the typing is doing.
    /// </summary>
    public bool IsDue(DateTime nowUtc) =>
        _dirty && (nowUtc - _lastChange >= SaveDelay || nowUtc - _dirtySince >= MaxDeferral);

    /// <summary>
    /// Called on a timer. Writes the note if it is due and returns whether it did.
    /// </summary>
    public bool Tick(DateTime nowUtc) => IsDue(nowUtc) && Flush();

    /// <summary>
    /// Writes now if there is anything to write, debounce or no debounce. The
    /// window calls this when it closes and the module when it stops, which is the
    /// other half of never losing the buffer.
    /// </summary>
    public bool Flush()
    {
        if (!_dirty) return false;

        if (!ScratchpadFile.Write(_path, _text))
        {
            // Still dirty, so the next tick tries again. A full disk that clears
            // itself should not cost the user their note.
            return false;
        }

        _saved = _text;
        _dirty = false;
        Writes++;
        return true;
    }

    /// <summary>What was last written. For the checks.</summary>
    public string LastSaved => _saved;

    // ------------------------------------------------------------------

    /// <summary>
    /// Words, counted the way a person counts them: runs of non-whitespace.
    ///
    /// One pass, no allocation and no regular expression, because this runs on
    /// every keystroke and the buffer can be very large — a single pasted line of a
    /// few million characters should not make typing stutter.
    /// </summary>
    public static int CountWords(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        var words = 0;
        var inWord = false;

        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }

        return words;
    }

    /// <summary>
    /// The longest line, in characters. The window asks before it decides whether
    /// to wrap: WPF lays wrapped text out line by line, and wrapping a single line
    /// of a million characters takes long enough to look like a hang.
    /// </summary>
    public static int LongestLine(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        var longest = 0;
        var current = 0;

        foreach (var c in text)
        {
            if (c == '\n')
            {
                if (current > longest) longest = current;
                current = 0;
            }
            else if (c != '\r')
            {
                current++;
            }
        }

        return current > longest ? current : longest;
    }
}
