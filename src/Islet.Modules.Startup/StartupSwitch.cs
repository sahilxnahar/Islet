// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Security;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Startup;

internal sealed record SwitchResult(bool Worked, string Said);

/// <summary>
/// Switching one entry, by writing the same record the Settings app writes.
///
/// The entry itself is never edited or removed: the program stays registered, and the
/// record beside it tells Explorer whether to start it. Only the current user's part
/// of the registry is ever opened for writing.
/// </summary>
internal static class StartupSwitch
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    /// <summary>Where the on/off record for a kind of entry is kept, below its hive. Null when it has none.</summary>
    internal static string? RecordKey(StartupSource source) => source switch
    {
        StartupSource.UserRun or StartupSource.MachineRun => Approved + "Run",
        StartupSource.UserRun32 or StartupSource.MachineRun32 => Approved + "Run32",
        StartupSource.UserFolder or StartupSource.CommonFolder => Approved + "StartupFolder",
        _ => null,
    };

    internal static SwitchResult Set(StartupEntry entry, bool on)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (!entry.CanChange || RecordKey(entry.Source) is not { } path)
            return new SwitchResult(false, "Islet does not switch this one.");

        // The page may have been open for an hour. A record for something that is no
        // longer registered would be litter, and Windows would never clean it up.
        if (!StartupReader.IsStillRegistered(entry))
            return new SwitchResult(false, $"{entry.Name} is no longer registered. Press Check again.");

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
            var record = ApprovalRecord.Switched(key.GetValue(entry.Key) as byte[], on, DateTime.UtcNow);
            key.SetValue(entry.Key, record, RegistryValueKind.Binary);

            if (ApprovalRecord.IsOn(key.GetValue(entry.Key) as byte[]) != on)
                return new SwitchResult(false, $"Windows did not keep the change to {entry.Name}.");

            Log.Write($"startup: {entry.Source} entry switched {(on ? "on" : "off")}");
            return new SwitchResult(true, on
                ? $"{entry.Name} will start the next time you sign in."
                : $"{entry.Name} will not start the next time you sign in. If it is running now, it keeps running.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            Log.Write($"startup: the switch was refused: {ex.Message}");
            return new SwitchResult(false, $"Windows refused the change to {entry.Name}. Nothing was altered.");
        }
    }
}
