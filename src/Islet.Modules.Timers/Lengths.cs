// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Islet.Modules.Timers;

/// <summary>Lengths of time as people type them, and as they are shown.</summary>
internal static partial class Lengths
{
    internal static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan Longest = TimeSpan.FromHours(100) - TimeSpan.FromSeconds(1);

    /// <summary>
    /// "1h 20m", "90s", "1 hour 20 minutes", "1h20", "1.5 hours", "2:30", "1:20:00", and a bare
    /// number, which is minutes. Null for anything else, rather than a guess: a timer that is
    /// wrong is worse than one that has to be typed again.
    /// </summary>
    internal static TimeSpan? Parse(string? typed)
    {
        var text = (typed ?? "").Trim().ToLowerInvariant();
        if (text.Length is 0 or > 60) return null;

        if (Clock().Match(text) is { Success: true } clock)
        {
            var first = Number(clock.Groups[1].Value);
            var second = Number(clock.Groups[2].Value);
            if (second >= 60) return null;
            if (!clock.Groups[3].Success) return Sane(first * 60 + second);

            var third = Number(clock.Groups[3].Value);
            return third >= 60 ? null : Sane(first * 3600 + second * 60 + third);
        }

        if (Bare().IsMatch(text)) return Sane(Number(text) * 60);

        if (!Words().IsMatch(text)) return null;

        double seconds = 0;
        double unit = double.MaxValue;
        foreach (Match part in Part().Matches(text))
        {
            var size = part.Groups[2].Value switch
            {
                ['h', ..] => 3600,
                ['m', ..] => 60,
                ['s', ..] => 1,
                // Nothing after it: "1h20" is an hour and twenty minutes.
                _ => unit / 60,
            };

            // Largest first and each once. "5m 1h" and "5m 5m" are slips, not lengths.
            if (size >= unit || size < 1) return null;
            unit = size;
            seconds += Number(part.Groups[1].Value) * size;
        }

        return Sane(seconds);
    }

    /// <summary>
    /// The length in "timer 5 min", "set a timer for 90s" or "20 minute timer". Null without the
    /// word, or with anything else there: it has to be certain.
    /// </summary>
    internal static TimeSpan? AskedFor(string? typed)
    {
        if (typed is null or { Length: > 80 } || Asked().Match(typed.Trim()) is not { Success: true } asked) return null;
        if (asked.Groups[1].Success) return Parse(asked.Groups[1].Value);

        // "20-minute timer", which is how it is written, and not "-5 timer".
        var before = asked.Groups[2].Value;
        return Parse(before[..1] + before[1..].Replace('-', ' '));
    }

    [GeneratedRegex(@"^(?:(?:start|set)\s+)?(?:an?\s+)?(?:(?:timer|countdown)\s+(?:for\s+|of\s+)?(.+)|(.+?)[\s-]+(?:timer|countdown))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Asked();

    private static TimeSpan? Sane(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds > Longest.TotalSeconds) return null;
        var length = TimeSpan.FromSeconds(Math.Round(seconds));
        return length < Shortest ? null : length;
    }

    /// <summary>Either mark for a fraction, whatever the computer's own is.</summary>
    private static double Number(string text) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : double.NaN;

    /// <summary>"1 hour 20 minutes". Also what a screen reader is given, because "1:20" is read as a time of day.</summary>
    internal static string Say(TimeSpan length)
    {
        var seconds = (long)Math.Max(0, Math.Ceiling(length.TotalSeconds));
        var parts = new List<string>(3);
        Add(seconds / 3600, "hour");
        Add(seconds / 60 % 60, "minute");
        Add(seconds % 60, "second");
        return parts.Count == 0 ? "0 seconds" : string.Join(' ', parts);

        void Add(long count, string unit)
        {
            if (count > 0) parts.Add(string.Create(CultureInfo.CurrentCulture, $"{count} {unit}{(count == 1 ? "" : "s")}"));
        }
    }

    /// <summary>To the minute, for something in the past or days away: "2 hours 20 minutes", "3 days".</summary>
    internal static string Roughly(TimeSpan length)
    {
        if (length.TotalMinutes < 1) return "less than a minute";
        if (length.TotalDays >= 2) return string.Create(CultureInfo.CurrentCulture, $"{(int)length.TotalDays} days");
        return Say(TimeSpan.FromMinutes(Math.Floor(length.TotalMinutes)));
    }

    /// <summary>What a timer with no name is called: "25-minute timer".</summary>
    internal static string NameFor(TimeSpan length)
    {
        var words = Say(length);
        return words.Count(c => c == ' ') == 1 ? $"{words.Replace(' ', '-').TrimEnd('s')} timer" : $"Timer for {words}";
    }

    /// <summary>Counting down: 0:00 only once it is over, so rounded up.</summary>
    internal static string CountingDown(TimeSpan left) =>
        Digits(TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(left.TotalSeconds))));

    /// <summary>Counting up, with tenths.</summary>
    internal static string CountingUp(TimeSpan passed)
    {
        var tenths = (long)(passed.TotalMilliseconds / 100);
        return string.Create(CultureInfo.CurrentCulture, $"{Digits(TimeSpan.FromSeconds(tenths / 10))}{CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}{tenths % 10}");
    }

    private static string Digits(TimeSpan time) => time.TotalHours >= 1
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}")
        : string.Create(CultureInfo.InvariantCulture, $"{time.Minutes}:{time.Seconds:00}");

    [GeneratedRegex(@"^(\d{1,3}):(\d{2})(?::(\d{2}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Clock();

    [GeneratedRegex(@"^\d{1,4}(?:[.,]\d{1,2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex Bare();

    private const string Piece = @"(\d{1,6}(?:[.,]\d{1,2})?)\s*(hours|hour|hrs|hr|h|minutes|minute|mins|min|m|seconds|second|secs|sec|s|(?=$))";

    [GeneratedRegex("^(?:" + Piece + @"[\s,]*(?:and\s+)?)+$", RegexOptions.CultureInvariant, 200)]
    private static partial Regex Words();

    [GeneratedRegex(Piece, RegexOptions.CultureInvariant)]
    private static partial Regex Part();
}
