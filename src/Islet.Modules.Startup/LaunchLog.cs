// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using Islet.Core;

namespace Islet.Modules.Startup;

/// <summary>One line of the shell's log: a startup command began, or finished, being started.</summary>
internal sealed record ShellEvent(DateTime Utc, bool IsStart, string Command, int ProcessId);

/// <summary>How long Windows took to start one command at one sign-in.</summary>
internal sealed record LaunchRecord(DateTime BeganUtc, DateTime EndedUtc, string Command, int ProcessId)
{
    internal TimeSpan Took => EndedUtc - BeganUtc;
}

/// <summary>
/// What Windows itself recorded about starting the Run entries.
///
/// The Windows shell starts them one after another, on one thread, and writes a line
/// before and after each to its own log, Microsoft-Windows-Shell-Core/Operational,
/// which anybody may read. The gap between the two is a real start-up cost, and the
/// only one on this page: until it ends, nothing later in the queue has begun.
///
/// What it is not: it is not all the program's own doing. It is a time by the clock,
/// so it includes waiting for a busy disk, a virus scan of the file, and everything
/// else that was going on. It also ends when the program is running, which is before
/// it is ready.
/// </summary>
internal static class LaunchLog
{
    private const string Log = "Microsoft-Windows-Shell-Core/Operational";
    private const int Began = 9707;
    private const int Finished = 9708;

    /// <summary>Match each finish to the start before it. A start with no finish is dropped.</summary>
    internal static List<LaunchRecord> Pair(IEnumerable<ShellEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var records = new List<LaunchRecord>();
        ShellEvent? open = null;

        // One thread, one at a time: a start followed by another start means the first
        // never reported back, and pairing it with a later finish would invent a time.
        foreach (var e in events.OrderBy(e => e.Utc))
        {
            if (e.IsStart)
            {
                open = e;
            }
            else
            {
                if (open is not null && open.Command == e.Command)
                {
                    records.Add(new LaunchRecord(open.Utc, e.Utc, e.Command, e.ProcessId));
                }

                open = null;
            }
        }

        return records;
    }

    /// <summary>
    /// Whether a logged command is this entry's. The log leaves the folder out:
    /// <c>"C:\Program Files\Everything\Everything.exe" -startup</c> is written as
    /// <c>Everything.exe" -startup</c>, so it is the end of the command that is compared.
    /// </summary>
    internal static bool IsFor(string logged, string command)
    {
        if (logged.Length == 0 || command.Length < logged.Length) return false;
        if (!command.EndsWith(logged, StringComparison.OrdinalIgnoreCase)) return false;

        var at = command.Length - logged.Length;
        return at == 0 || command[at - 1] is '\\' or '"' or '/';
    }

    /// <summary>
    /// The records belonging to one entry, oldest first. Empty when two entries have
    /// commands that end alike: the log cannot say which was which, so neither is told.
    /// </summary>
    internal static List<LaunchRecord> For(
        StartupEntry entry, IReadOnlyList<StartupEntry> all, IReadOnlyList<LaunchRecord> records)
    {
        if (!IsLogged(entry)) return [];

        var found = new List<LaunchRecord>();
        foreach (var record in records)
        {
            if (!IsFor(record.Command, entry.Command)) continue;
            if (all.Any(other => other.Id != entry.Id && IsLogged(other) && IsFor(record.Command, other.Command))) continue;
            found.Add(record);
        }

        return found;
    }

    /// <summary>Only the registry entries go through the queue that is logged.</summary>
    internal static bool IsLogged(StartupEntry entry) => entry.Source
        is StartupSource.UserRun or StartupSource.UserRun32 or StartupSource.UserRunOnce
        or StartupSource.MachineRun or StartupSource.MachineRun32 or StartupSource.MachineRunOnce
        or StartupSource.UserPolicyRun or StartupSource.MachinePolicyRun;

    /// <summary>Null when the log could not be read, which is different from it being empty.</summary>
    internal static List<ShellEvent>? Read(string userSid)
    {
        try
        {
            var query = new EventLogQuery(Log, PathType.LogName, string.Create(CultureInfo.InvariantCulture,
                $"*[System[(EventID={Began} or EventID={Finished}) and Security[@UserID='{userSid}']]]"));

            var events = new List<ShellEvent>();
            using var reader = new EventLogReader(query);

            while (reader.ReadEvent() is { } record)
            {
                using (record)
                {
                    if (record.TimeCreated is not { } when) continue;

                    // 9707 holds the command; 9708 holds the process number, then the command.
                    var values = record.Properties;
                    if (record.Id == Began && values.Count >= 1)
                    {
                        events.Add(new ShellEvent(when.ToUniversalTime(), true, Text(values[0].Value), 0));
                    }
                    else if (record.Id == Finished && values.Count >= 2)
                    {
                        events.Add(new ShellEvent(when.ToUniversalTime(), false, Text(values[1].Value),
                            Convert.ToInt32(values[0].Value, CultureInfo.InvariantCulture)));
                    }
                }
            }

            return events;
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException
                                       or InvalidOperationException or FormatException or OverflowException)
        {
            Core.Log.Write($"startup: the shell log could not be read: {ex.Message}");
            return null;
        }
    }

    private static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
}
