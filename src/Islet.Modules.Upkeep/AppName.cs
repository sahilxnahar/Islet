// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;

namespace Islet.Modules.Upkeep;

/// <summary>
/// Turning an application's name into something that can be compared, and knowing
/// when not to compare it at all.
///
/// This is the part of the uninstaller that is a guess, and it is written to be a
/// guess that fails closed. A folder in <c>%APPDATA%</c> whose name matches an
/// app's name is <em>evidence</em> that the folder belonged to it. It is not proof,
/// and there are names for which it is not even evidence:
///
///   * A short name. Three letters match things by accident.
///   * A common word. An app called "Notes" does not own <c>%APPDATA%\Notes</c>
///     any more than an app called "Mail" owns <c>%APPDATA%\Mail</c> — and the
///     folder may hold the only copy of somebody's notes.
///   * A name that another installed application also answers to.
///
/// In all three cases name matching is switched off entirely for that app and only
/// evidence from a recorded path counts. The cost of being wrong here is somebody's
/// data, and there is no undo that makes up for it; the cost of being too strict is
/// a folder left behind, which the person can delete themselves.
///
/// Prefixes are never matched, in either direction. "Visual Studio" is not
/// "Visual Studio Code", and a rule that says otherwise uninstalls the wrong one.
/// </summary>
internal static class AppName
{
    /// <summary>
    /// Words that are names of applications and also names of folders people keep
    /// things in. An app whose whole name reduces to one of these cannot be matched
    /// by name at all.
    ///
    /// Only whole, single-word names are affected. "Notes" is here; "Simplenote"
    /// normalises to <c>simplenote</c>, is not here, and matches as normal.
    /// </summary>
    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "notes", "note", "code", "music", "photos", "photo", "pictures", "videos", "video",
        "mail", "email", "calendar", "chat", "files", "file", "audio", "sound", "browser",
        "player", "editor", "studio", "data", "cache", "temp", "tmp", "logs", "log",
        "backup", "backups", "settings", "config", "user", "users", "default", "common",
        "shared", "local", "roaming", "programs", "program", "app", "apps", "application",
        "applications", "tools", "tool", "update", "updates", "setup", "installer",
        "install", "system", "windows", "microsoft", "google", "apple", "adobe", "intel",
        "nvidia", "amd", "office", "teams", "store", "desktop", "documents", "downloads",
        "library", "games", "game", "media", "work", "home", "test", "demo", "sample",
        "main", "core", "base", "client", "server", "service", "services", "host",
        "manager", "viewer", "reader", "writer", "paint", "draw", "sync", "cloud",
        "drive", "mobile", "phone", "print", "scan", "security", "antivirus", "vpn",
        "net", "web", "internet", "search", "news", "weather", "maps", "clock", "camera",
        "contacts", "people", "tasks", "todo", "projects", "project", "archive",
    };

    /// <summary>
    /// Tokens that say something about how a thing was built rather than what it is.
    /// Dropped before comparison so that "Thing (User)" and "Thing" are one thing.
    /// </summary>
    private static readonly HashSet<string> NoiseTokens = new(StringComparer.Ordinal)
    {
        "user", "users", "machine", "x64", "x86", "win64", "win32", "64bit", "32bit",
        "bit", "amd64", "arm64", "setup", "installer", "edition", "version", "build",
    };

    /// <summary>
    /// Tokens that are company furniture rather than a company name.
    /// </summary>
    private static readonly HashSet<string> PublisherNoise = new(StringComparer.Ordinal)
    {
        "inc", "incorporated", "llc", "ltd", "limited", "corp", "corporation", "co",
        "company", "gmbh", "ag", "sa", "srl", "bv", "ab", "oy", "as", "plc", "pty",
        "software", "softwares", "technologies", "technology", "tech", "labs", "lab",
        "the", "and",
    };

    /// <summary>
    /// A name reduced to the letters and digits that identify it, in lower case.
    ///
    /// Punctuation and spacing go, because installers are not consistent about
    /// either: "Node.js", "Node JS" and "NodeJS" are one program. Version-shaped
    /// tokens go, because the folder an app leaves behind is almost never versioned
    /// even when the registry entry is. Everything else stays — in particular no
    /// word is dropped for being short or for looking generic, since a name is
    /// compared whole or not at all.
    /// </summary>
    internal static string Normalise(string? name) => Reduce(name, dropCompanyWords: false);

    /// <summary>The same, with company furniture taken out as well.</summary>
    internal static string NormalisePublisher(string? name) => Reduce(name, dropCompanyWords: true);

    private static string Reduce(string? name, bool dropCompanyWords)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;

        var tokens = new List<string>();
        var current = new StringBuilder();

        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                current.Append(char.ToLowerInvariant(c));
                continue;
            }

            if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
        }

        if (current.Length > 0) tokens.Add(current.ToString());

        var kept = new StringBuilder();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];

            // Digits after the first token are a version or a year: "Office 2019"
            // and "Office" are one program, and "Python 3.12" leaves "python"
            // behind. The first token keeps its digits, so "7-Zip" stays "7zip"
            // rather than collapsing to "zip" and answering to every archive tool
            // on the machine.
            if (i > 0 && token.All(char.IsAsciiDigit)) continue;

            if (NoiseTokens.Contains(token)) continue;
            if (dropCompanyWords && PublisherNoise.Contains(token)) continue;

            kept.Append(token);
        }

        return kept.ToString();
    }

    /// <summary>
    /// Whether a name may be used to match a folder at all.
    ///
    /// Four characters is the floor, and it is a floor rather than a rule about
    /// what the characters are: a three-letter name collides with something on
    /// almost any machine.
    /// </summary>
    internal static bool CanMatchByName(string? name)
    {
        var normalised = Normalise(name);

        if (normalised.Length < 4) return false;
        if (CommonWords.Contains(normalised)) return false;

        return true;
    }

    /// <summary>Why a name cannot be matched, for the row that explains it.</summary>
    internal static string? WhyNameCannotMatch(string? name)
    {
        var normalised = Normalise(name);

        if (normalised.Length == 0) return "It has no name Islet can compare.";
        if (normalised.Length < 4) return $"Its name is too short to match a folder by — \u201c{normalised}\u201d would hit things that have nothing to do with it.";
        if (CommonWords.Contains(normalised)) return $"\u201c{normalised}\u201d is an ordinary word. A folder with that name is as likely to be yours as its.";

        return null;
    }

    /// <summary>
    /// Exact equality on normalised names. The only name comparison in this module;
    /// there is deliberately no "starts with" and no "contains".
    /// </summary>
    internal static bool SameName(string? a, string? b)
    {
        var left = Normalise(a);
        if (left.Length == 0) return false;

        return left.Equals(Normalise(b), StringComparison.Ordinal);
    }

    /// <summary>Exact equality on normalised publishers.</summary>
    internal static bool SamePublisher(string? a, string? b)
    {
        var left = NormalisePublisher(a);
        if (left.Length == 0) return false;

        return left.Equals(NormalisePublisher(b), StringComparison.Ordinal);
    }

    /// <summary>A date as the page prints it, or a dash.</summary>
    internal static string Describe(DateOnly? date) =>
        date is null ? "\u2014" : date.Value.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
}
