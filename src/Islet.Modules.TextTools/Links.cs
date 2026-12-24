// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.RegularExpressions;

namespace Islet.Modules.TextTools;

/// <summary>Finding an address in the text, and making the ones that are handed to the browser or the mail program.</summary>
internal static partial class Links
{
    /// <summary>What a browser and a search page take without cutting it off.</summary>
    internal const int LongestSearch = 400;

    /// <summary>Longer than any link. Beyond it nobody has selected "a link".</summary>
    private const int LongestLooked = 4000;

    /// <summary>
    /// The one link in the text, or null when there is none or more than one. Only pages of
    /// the web: a link that starts a program is not opened because it was selected.
    /// </summary>
    internal static string? Page(string text)
    {
        if (text.Length > LongestLooked) return null;

        string? found = null;
        foreach (var match in Found(Address(), text))
        {
            var link = Trimmed(match);
            if (!link.Contains("://", StringComparison.Ordinal)) link = "https://" + link;
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0) continue;

            // A name and password in front of the host is how a link is made to look like another.
            if (uri.UserInfo.Length > 0) continue;
            if (found is not null && found != uri.AbsoluteUri) return null;
            found = uri.AbsoluteUri;
        }

        return found;
    }

    private static List<string> Found(Regex pattern, string text)
    {
        try
        {
            return [.. pattern.Matches(text).Select(static m => m.Value)];
        }
        catch (RegexMatchTimeoutException)
        {
            // Text made to be slow to look through. It has no link that anybody needs.
            return [];
        }
    }

    /// <summary>A bracket or a full stop at the end belongs to the sentence, unless it was opened inside.</summary>
    private static string Trimmed(string link)
    {
        while (link.Length > 0)
        {
            var last = link[^1];
            if (last is '.' or ',' or ';' or ':' or '!' or '?' or '"' or '\'' or '”' or '’' or '»' or '।'
                || (last == ')' && link.Count(static c => c == ')') > link.Count(static c => c == '('))
                || (last == ']' && link.Count(static c => c == ']') > link.Count(static c => c == '['))) link = link[..^1];
            else break;
        }

        return link;
    }

    /// <summary>The one email address in the text, or null.</summary>
    internal static string? Email(string text)
    {
        if (text.Length > LongestLooked) return null;

        string? found = null;
        foreach (var match in Found(Mail(), text))
        {
            if (found is not null && !found.Equals(match, StringComparison.OrdinalIgnoreCase)) return null;
            found = match;
        }

        return found;
    }

    internal static string MailTo(string email) => "mailto:" + Uri.EscapeDataString(email).Replace("%40", "@", StringComparison.Ordinal);

    // Not translated: these are what they call themselves.
    internal static readonly (string Id, string Name, string Address)[] Engines =
    [
        ("google", "Google", "https://www.google.com/search?q="),
        ("bing", "Bing", "https://www.bing.com/search?q="),
        ("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q="),
        ("wikipedia", "Wikipedia", "https://www.wikipedia.org/w/index.php?search="),
    ];

    internal static string Search(string text, string engine)
    {
        var words = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Length > LongestSearch)
        {
            var cut = words.LastIndexOf(' ', LongestSearch);
            words = words[..(cut > 0 ? cut : LongestSearch)];
            if (char.IsHighSurrogate(words[^1])) words = words[..^1];
        }

        var chosen = Array.Find(Engines, e => e.Id == engine);
        return (chosen.Address ?? Engines[0].Address) + Uri.EscapeDataString(words);
    }

    // The bare form needs an ending people use, or "end.Then" and "notes.txt" would be links.
    [GeneratedRegex(@"(?<![\w@./-])(?:https?://[^\s<>""]+|www\.[^\s<>""]+|(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:com|org|net|edu|gov|info|io|dev|app|ai|co|in|uk|us|eu|de|fr|ca|au|me|tv)(?::\d{2,5})?(?:/[^\s<>""]*)?(?![\w@]))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 200)]
    private static partial Regex Address();

    [GeneratedRegex(@"(?<![\w.+@-])[a-z0-9][\w.+-]{0,63}@(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,24}(?![\w@-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 200)]
    private static partial Regex Mail();
}
