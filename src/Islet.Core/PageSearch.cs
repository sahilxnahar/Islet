// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// Decides which pages the search box above the sidebar keeps.
///
/// Every word typed has to start a word somewhere in the page's name, description
/// or extra words. Prefixes rather than substrings, because "ram" should find
/// memory and not "program"; every word rather than any, because typing more should
/// narrow a list and never widen it.
/// </summary>
public static class PageSearch
{
    public static bool Matches(string? query, params string?[] texts)
    {
        ArgumentNullException.ThrowIfNull(texts);

        foreach (var wanted in Words(query))
        {
            var found = false;
            foreach (var text in texts)
            {
                foreach (var word in Words(text))
                {
                    if (!word.StartsWith(wanted, StringComparison.CurrentCultureIgnoreCase)) continue;
                    found = true;
                    break;
                }

                if (found) break;
            }

            if (!found) return false;
        }

        return true;
    }

    /// <summary>Runs of letters and digits, so "sign-in" is found by "sign" and by "in".</summary>
    private static IEnumerable<string> Words(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;

        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                if (start < 0) start = i;
            }
            else if (start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }
}