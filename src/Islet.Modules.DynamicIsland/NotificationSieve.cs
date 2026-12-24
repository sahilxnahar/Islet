// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.DynamicIsland;

/// <summary>A program whose notifications the island leaves out.</summary>
/// <param name="Id">What Windows calls it, which is what is matched.</param>
/// <param name="Name">What the settings page shows, so the list can be read without asking Windows.</param>
internal sealed record QuietApp(string Id, string Name);

/// <summary>One notification, as much of it as the island might show.</summary>
internal sealed record AppNotification(string AppId, string AppName, string Title, DateTimeOffset Created);

/// <summary>
/// Where notifications come from. A seam, so the rules are checked without a real
/// notification centre — and without the WinRT projection, which loads with the only
/// real implementation.
/// </summary>
internal interface INotificationSource
{
    /// <summary>Whether the person still allows this. Never asks them.</summary>
    bool IsAllowed();

    /// <summary>What is in the notification centre now.</summary>
    Task<IReadOnlyList<uint>> IdsAsync();

    /// <summary>One of the ones just listed, or null if it cannot be read.</summary>
    AppNotification? Read(uint id);
}

/// <summary>
/// Which notifications are new, and what the island says about them. No clock, no
/// Windows and no logging: what a notification says is somebody's private message, and
/// nothing in this file writes it anywhere.
/// </summary>
internal sealed class NotificationSieve
{
    /// <summary>
    /// More than the pill can show, and enough for the panel. Some programs put a
    /// whole message in the title.
    /// </summary>
    private const int LongestTitle = 120;

    private HashSet<uint>? _seen;

    /// <summary>False until it has seen what was there to begin with, and after <see cref="Forget"/>.</summary>
    internal bool HasBaseline => _seen is not null;

    /// <summary>
    /// Forgets what was there, so that the next look is a new starting point. What
    /// arrives while nothing may be shown is in the notification centre, and is not
    /// replayed the moment a film ends.
    /// </summary>
    internal void Forget() => _seen = null;

    /// <summary>The ones that were not there last time. Nothing, the first time.</summary>
    internal List<uint> Fresh(IReadOnlyList<uint> present)
    {
        var before = _seen;

        // Only what is present now is remembered, so this cannot grow past what is in
        // the notification centre.
        _seen = [.. present];

        return before is null ? [] : [.. present.Where(id => !before.Contains(id))];
    }

    /// <summary>
    /// One notice for everything that arrived since the last look, or null. The island
    /// shows one thing at a time, so a burst is the newest and a count.
    /// </summary>
    internal static IslandNotice? Say(
        IEnumerable<AppNotification> fresh, bool nameOnly, IReadOnlyList<QuietApp> leaveOut)
    {
        var wanted = fresh
            .Where(n => !IsIslet(n) && !leaveOut.Any(q => Same(q.Id, n.AppId)))
            .OrderBy(n => n.Created)
            .ToList();

        if (wanted.Count == 0) return null;

        var newest = wanted[^1];
        var title = nameOnly ? "" : OneLine(newest.Title);
        var others = wanted.Count - 1;
        var number = wanted.Count.ToString(CultureInfo.CurrentCulture);

        var detail = (title.Length > 0, others) switch
        {
            (true, 0) => title,
            (true, _) => $"{title} (and {others.ToString(CultureInfo.CurrentCulture)} more)",
            (false, 0) => "New notification",
            (false, _) when wanted.TrueForAll(n => Same(n.AppId, newest.AppId)) => $"{number} new notifications",
            (false, _) => $"New notification (and {others.ToString(CultureInfo.CurrentCulture)} more)",
        };

        var app = OneLine(newest.AppName);

        // Segoe's Ringer. Not the program's own icon: fetching that is a stream per
        // notification, for sixteen pixels beside the name it illustrates.
        return new IslandNotice("\uEA8F", app.Length > 0 ? app : "An app", detail);
    }

    /// <summary>Islet's own alerts come out of the tray. The island saying them again helps nobody.</summary>
    private static bool IsIslet(AppNotification n) => Same(n.AppName, "Islet");

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static string OneLine(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= LongestTitle) return line;

        // Not through the middle of an emoji, which is two characters and draws as a
        // box with either one missing.
        var end = char.IsHighSurrogate(line[LongestTitle - 1]) ? LongestTitle - 1 : LongestTitle;
        return line[..end] + "…";
    }
}
