// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Pomodoro;

/// <summary>
/// The lengths, in <c>%APPDATA%\Islet\pomodoro.json</c>.
///
/// Its own file rather than a corner of Islet.Core's shared settings, the same
/// reasoning the island's extras, the watches and the alerts all follow: these six
/// numbers belong to one module, and a person who wants their timer back to factory
/// should be able to delete exactly this and nothing else.
///
/// Nothing about a block in progress is written here. A timer that resumes a focus
/// block after the app was quit and reopened an hour later is a timer counting down
/// something nobody is doing; what the file holds is how long a block should be, not
/// where one got to.
/// </summary>
internal sealed class PomodoroOptions
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "pomodoro.json");

    /// <summary>How long a focus block is, in minutes.</summary>
    public int FocusMinutes { get; set; } = 25;

    /// <summary>How long the break after most focus blocks is, in minutes.</summary>
    public int ShortBreakMinutes { get; set; } = 5;

    /// <summary>How long the break after a run of them is, in minutes.</summary>
    public int LongBreakMinutes { get; set; } = 15;

    /// <summary>How many focus blocks before the long break. At least two.</summary>
    public int BlocksBeforeLongBreak { get; set; } = 4;

    /// <summary>
    /// Whether the break starts on its own when a focus block ends.
    ///
    /// On, because a break you have to press a button for is a break that does not
    /// happen — which is the one thing the whole technique exists to prevent.
    /// </summary>
    public bool AutoStartBreaks { get; set; } = true;

    /// <summary>
    /// Whether the next focus block starts on its own when a break ends.
    ///
    /// Off. Going back to work is a decision, and a timer that makes it for you is
    /// one you end up fighting. The island shows the next block held at its full
    /// length with a button on it, which is a prompt rather than a push.
    /// </summary>
    public bool AutoStartFocus { get; set; }

    /// <summary>
    /// Whether Windows' Do Not Disturb is on while a focus block counts down.
    ///
    /// On, because a focus timer that lets a chat message slide over the work is only
    /// counting. Nothing is lost by it: notifications wait in the notification centre.
    /// </summary>
    public bool SilenceNotifications { get; set; } = true;

    internal static PomodoroOptions Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new PomodoroOptions();

            var text = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<PomodoroOptions>(text, Json) ?? new PomodoroOptions();
            loaded.Clamp();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"pomodoro: settings unreadable ({ex.GetType().Name}), using defaults");
            return new PomodoroOptions();
        }
    }

    /// <summary>
    /// Keeps a hand-edited file from producing a timer that cannot work: a block of
    /// zero minutes ends on the tick it starts, and one before the long break makes
    /// every break the long one.
    /// </summary>
    internal void Clamp()
    {
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 180);
        ShortBreakMinutes = Math.Clamp(ShortBreakMinutes, 1, 60);
        LongBreakMinutes = Math.Clamp(LongBreakMinutes, 1, 120);
        BlocksBeforeLongBreak = Math.Clamp(BlocksBeforeLongBreak, 2, 12);
    }

    internal void Save()
    {
        try
        {
            Clamp();

            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"pomodoro: settings not saved ({ex.GetType().Name})");
        }
    }
}
