// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Watch;

/// <summary>
/// Matching a saved watch to a window that exists now.
///
/// A window handle is worthless across a restart and nearly worthless across an
/// hour: close the build output and open it again and it is a different window with
/// the same title. So a watch is stored against the title, and the title is the
/// one thing about a window that changes while you look at it — "build.log" becomes
/// "*build.log" the moment something is written to it, and a browser tab's title is
/// whatever page is open.
///
/// Hence a pattern rather than a string. <c>*</c> stands for any run of characters,
/// <c>?</c> for exactly one, and everything else is literal. Case is ignored,
/// because window titles are prose and nobody types prose twice the same way.
///
/// Written out by hand rather than compiled to a regular expression: the patterns
/// are short, this runs on a timer for as long as the app is open, and a Regex
/// object per watch plus its compiled automaton is more memory than the whole
/// module is allowed to cost.
/// </summary>
internal static class WindowPattern
{
    /// <summary>
    /// Whether a window title matches a pattern. An empty pattern matches nothing,
    /// deliberately: a watch whose pattern was cleared should attach to no window at
    /// all rather than to the first one Windows happens to enumerate.
    /// </summary>
    public static bool Matches(string? pattern, string? title)
    {
        if (string.IsNullOrEmpty(pattern)) return false;
        title ??= string.Empty;

        return IsMatch(pattern, 0, title, 0);
    }

    /// <summary>
    /// The usual two-pointer glob walk, with the backtrack for <c>*</c> carried in
    /// locals rather than on the call stack, so a pattern of all stars against a
    /// long title cannot run the stack out.
    /// </summary>
    private static bool IsMatch(string pattern, int p, string text, int t)
    {
        var star = -1;
        var mark = 0;

        while (t < text.Length)
        {
            // The star is tested before the literal, and the order is not cosmetic.
            // A window title may itself contain an asterisk — a text editor marks
            // unsaved work with one, so "build.log - Notepad" becomes "*build.log -
            // Notepad" the moment you type — and with the literal test first that
            // asterisk in the title matched the pattern's star as an ordinary
            // character. The star was then never registered as a wildcard, and the
            // watch stopped matching the very window it was made for, as soon as that
            // window had unsaved changes.
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (p < pattern.Length && (pattern[p] == '?' || Same(pattern[p], text[t])))
            {
                p++;
                t++;
            }
            else if (star >= 0)
            {
                // The last star takes one more character and we try again from
                // just after it.
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }

    private static bool Same(char a, char b) =>
        char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

    /// <summary>
    /// The pattern to offer for a window somebody has just picked.
    ///
    /// Nearly every Windows title is "the document — the application": "build.log -
    /// Notepad", "Islet - Visual Studio Code". The part before the separator is the
    /// part that changes, so the suggestion keeps the tail and stars out the head.
    /// That is what makes a watch survive the file being saved, the tab being
    /// switched, or an asterisk appearing to mark unsaved work.
    ///
    /// A title with no separator is offered whole, since there is nothing to guess
    /// about. The user can edit either one; this only decides what is in the box
    /// when the picker opens.
    /// </summary>
    public static string Suggest(string? title)
    {
        title = title?.Trim();
        if (string.IsNullOrEmpty(title)) return "*";

        // Both the hyphen and the en dash are used as the separator in the wild,
        // and Windows' own apps are not consistent about which.
        var cut = LastSeparator(title);
        if (cut <= 0) return title;

        var tail = title[cut..];
        return "*" + tail;
    }

    private static int LastSeparator(string title)
    {
        var best = -1;

        foreach (var separator in Separators)
        {
            var at = title.LastIndexOf(separator, StringComparison.Ordinal);

            // A separator at the very start leaves nothing to keep, and one at the
            // very end leaves nothing to match on.
            if (at <= 0 || at + separator.Length >= title.Length) continue;
            if (at > best) best = at;
        }

        return best;
    }

    private static readonly string[] Separators = [" - ", " \u2014 ", " \u2013 ", " | "];
}
