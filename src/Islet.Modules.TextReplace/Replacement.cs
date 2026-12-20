// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.TextReplace;

/// <summary>
/// One row of the list: "Replace" becomes "With", plus the rules that decide when
/// it is allowed to fire.
///
/// Immutable. Editing a replacement produces a new one and the store swaps it in,
/// which removes a whole class of bug where a list row and the matcher's index
/// disagreed about what a trigger expanded to.
///
/// Every rule past the first two is optional and defaults to the behaviour the
/// module had before they existed, so a two-column list keeps working untouched
/// and an old CSV still loads.
/// </summary>
/// <param name="Trigger">What the user types.</param>
/// <param name="Expansion">What it becomes.</param>
/// <param name="Enabled">Off keeps the row but stops it firing.</param>
/// <param name="Case">Per-entry case handling; null follows the global setting.</param>
/// <param name="Mode">When the entry is allowed to fire.</param>
/// <param name="OnlyInApps">Semicolon-separated process names; null means everywhere.</param>
/// <param name="NeverInApps">Semicolon-separated process names to stay out of.</param>
public sealed record Replacement(
    string Trigger,
    string Expansion,
    bool Enabled = true,
    CaseMode? Case = null,
    TriggerMode Mode = TriggerMode.WordBoundary,
    string? OnlyInApps = null,
    string? NeverInApps = null)
{
    /// <summary>
    /// True when the entry uses nothing but the first two columns. The CSV writer
    /// asks, so a plain list stays a plain two-column file that opens cleanly in a
    /// spreadsheet instead of growing five columns of defaults nobody set.
    /// </summary>
    public bool IsPlain =>
        Enabled
        && Case is null
        && Mode == TriggerMode.WordBoundary
        && string.IsNullOrWhiteSpace(OnlyInApps)
        && string.IsNullOrWhiteSpace(NeverInApps);

    /// <summary>
    /// The expansion on one line, for the list. Line breaks and tabs are shown as
    /// glyphs rather than collapsed, so a multi-line entry is recognisable at a
    /// glance instead of looking like a run-on sentence.
    /// </summary>
    public string Preview
    {
        get
        {
            var text = Expansion.Replace("\r\n", " ⏎ ", StringComparison.Ordinal)
                                .Replace("\n", " ⏎ ", StringComparison.Ordinal)
                                .Replace("\t", " → ", StringComparison.Ordinal);
            return text.Length <= 160 ? text : string.Concat(text.AsSpan(0, 159), "…");
        }
    }

    /// <summary>
    /// The row as a sentence, for somebody arrowing down the list with a screen
    /// reader.
    ///
    /// Without a name of its own a ListBoxItem falls back to the item's
    /// <c>ToString</c>, and for a record that is the compiler's: every field, its
    /// name and the whole expansion, read out for every row. <see cref="Preview"/>
    /// is no better here — its ⏎ and → are a shrug out loud.
    /// </summary>
    public string Spoken
    {
        get
        {
            var text = Expansion.Replace("\r\n", ", new line, ", StringComparison.Ordinal)
                                .Replace("\n", ", new line, ", StringComparison.Ordinal)
                                .Replace("\t", ", tab, ", StringComparison.Ordinal);

            if (text.Length > 160) text = string.Concat(text.AsSpan(0, 160), ", and more");

            var said = $"{Trigger}, expands to {text}";
            return RuleSummary.Length == 0 ? said : $"{said}. {RuleSummary}";
        }
    }

    /// <summary>
    /// A short description of the rules for the list row, or an empty string when
    /// the entry is plain. Keeps the rules visible without opening each entry.
    /// </summary>
    public string RuleSummary
    {
        get
        {
            var parts = new List<string>();

            if (!Enabled) parts.Add("off");

            if (Mode == TriggerMode.Immediate) parts.Add("instant");
            else if (Mode == TriggerMode.Anywhere) parts.Add("anywhere");

            if (Case == CaseMode.Verbatim) parts.Add("verbatim");
            else if (Case == CaseMode.ExactOnly) parts.Add("exact case");
            else if (Case == CaseMode.SmartCase) parts.Add("smart case");

            if (!string.IsNullOrWhiteSpace(OnlyInApps)) parts.Add("only in " + OnlyInApps);
            if (!string.IsNullOrWhiteSpace(NeverInApps)) parts.Add("not in " + NeverInApps);

            return string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// Whether this entry may fire in the process named <paramref name="processName"/>
    /// (without the .exe). An unknown foreground process fails an "only in" rule and
    /// passes a "never in" one: the restrictive reading is the safe one when we
    /// cannot tell where the text would land.
    /// </summary>
    public bool AllowedIn(string? processName)
    {
        if (!string.IsNullOrWhiteSpace(OnlyInApps) && !Mentions(OnlyInApps, processName)) return false;
        if (!string.IsNullOrWhiteSpace(NeverInApps) && Mentions(NeverInApps, processName)) return false;

        return true;
    }

    /// <summary>Splits a semicolon- or comma-separated app list, dropping any .exe.</summary>
    public static IEnumerable<string> SplitApps(string? list)
    {
        if (string.IsNullOrWhiteSpace(list)) yield break;

        foreach (var raw in list.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? raw[..^4] : raw;
            if (name.Length > 0) yield return name;
        }
    }

    private static bool Mentions(string? list, string? processName)
    {
        if (string.IsNullOrEmpty(processName)) return false;

        foreach (var name in SplitApps(list))
        {
            if (string.Equals(name, processName, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}

/// <summary>When an entry is allowed to fire.</summary>
public enum TriggerMode
{
    /// <summary>
    /// The trigger must start at a word boundary and is completed by a boundary key
    /// — space, Return, punctuation. The macOS behaviour, and the default.
    /// </summary>
    WordBoundary = 0,

    /// <summary>
    /// Fires the moment the last character of the trigger is typed, with no boundary
    /// key. Still has to start at a word boundary. For arrows and symbols, where
    /// waiting for a space would be wrong.
    /// </summary>
    Immediate = 1,

    /// <summary>
    /// Fires immediately and does not care what precedes it, so it also fires in the
    /// middle of a word. The loosest rule: useful for "(c)", easy to surprise
    /// yourself with.
    /// </summary>
    Anywhere = 2,
}

/// <summary>How the casing of what was typed affects what is inserted.</summary>
public enum CaseMode
{
    /// <summary>OMW gives ON MY WAY!, Omw gives On my way!. Default.</summary>
    SmartCase = 0,

    /// <summary>Always insert the expansion exactly as stored. True macOS behaviour.</summary>
    Verbatim = 1,

    /// <summary>Only an exact-case match of the trigger fires at all.</summary>
    ExactOnly = 2,
}

/// <summary>How the expansion gets into the other application.</summary>
public enum InjectionMode
{
    /// <summary>Set the clipboard, send Ctrl+V, put the clipboard back. Default.</summary>
    ClipboardPaste = 0,

    /// <summary>One synthetic key event per character. Fallback for apps that block Ctrl+V.</summary>
    Keystrokes = 1,
}
