// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>What happened to one ticked leftover.</summary>
internal sealed record RemovalOutcome(
    Leftover Item,
    bool Removed,
    string? BackupPath,
    string? Problem);

/// <summary>
/// Removing the leftovers somebody ticked, in a way that can be undone.
///
/// Every kind of leftover here has an undo, and the undo is arranged before the
/// removal rather than hoped for afterwards:
///
///   * Files and folders go to the Recycle Bin, through <c>SHFileOperation</c> with
///     <c>FOF_ALLOWUNDO</c>. They are not deleted. If this module gets a match
///     wrong — and the whole page is built on the assumption that one day it
///     will — what it cost the person is a trip to the Recycle Bin.
///   * A registry key is exported to a <c>.reg</c> file first. If the export fails,
///     the key is not removed. There is no Recycle Bin for the registry and a
///     missing key is not something a person can reconstruct.
///   * A scheduled task's definition is written out as XML first, on the same terms.
///   * A service is not removed at all.
///
/// The backups go in a folder of their own beside Islet's log, named for the
/// application and the time, and the page prints the path.
///
/// Everything is checked against the gate again here, immediately before it goes.
/// The scan happened minutes ago; a folder can have become a junction since, and
/// the check that matters is the one closest to the delete.
/// </summary>
internal static class LeftoverRemover
{
    /// <summary>Where this uninstall's backups go. Beside the log, in a folder per run.</summary>
    internal static string BackupFolderFor(string appName, DateTime when)
    {
        var stamp = when.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var safe = RegistryLeftovers.SafeFileName(appName ?? "app");

        return Path.Combine(Log.Directory, "uninstall-backups", $"{stamp}-{safe}");
    }

    /// <summary>
    /// Removes what was ticked and reports what actually happened, item by item.
    ///
    /// Files are sent to the Recycle Bin in one batch, so the shell asks at most
    /// one question; each one is then looked for again, and a file still on the
    /// disk is reported as still on the disk whatever the shell returned.
    /// </summary>
    internal static IReadOnlyList<RemovalOutcome> Remove(
        IReadOnlyList<Leftover> chosen,
        Allowlist gate,
        string backupFolder,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupFolder);

        var outcomes = new List<RemovalOutcome>();
        var toRecycle = new List<Leftover>();

        foreach (var item in chosen)
        {
            cancel.ThrowIfCancellationRequested();

            switch (item.Kind)
            {
                case LeftoverKind.Folder:
                case LeftoverKind.StartupShortcut:
                    {
                        var refusal = RefuseNow(item, gate);
                        if (refusal is not null)
                        {
                            outcomes.Add(new RemovalOutcome(item, false, null, refusal));
                            break;
                        }

                        toRecycle.Add(item);
                        break;
                    }

                case LeftoverKind.RegistryKey:
                    outcomes.Add(RemoveKey(item, backupFolder));
                    break;

                case LeftoverKind.RegistryValue:
                    outcomes.Add(RemoveValue(item, backupFolder));
                    break;

                case LeftoverKind.ScheduledTask:
                    outcomes.Add(RemoveTask(item, backupFolder));
                    break;

                case LeftoverKind.Service:
                    outcomes.Add(new RemovalOutcome(item, false, null,
                        "A service is removed with administrator rights, which Islet does not take. " +
                        "The command is on the row."));
                    break;

                default:
                    outcomes.Add(new RemovalOutcome(item, false, null, "Islet does not know how to remove this."));
                    break;
            }
        }

        if (toRecycle.Count > 0) outcomes.AddRange(Recycle(toRecycle));

        return outcomes;
    }

    private static List<RemovalOutcome> Recycle(List<Leftover> items)
    {
        var paths = items.Select(i => i.Target).ToList();

        var accepted = Recycler.SendToRecycleBin(paths);
        if (!accepted) Log.Write($"upkeep: the shell refused or stopped a recycle batch of {paths.Count} leftovers");

        var outcomes = new List<RemovalOutcome>();

        // The shell's answer is about the batch. Whether one thing went is
        // answered by looking for it, which is the only answer worth printing.
        foreach (var item in items)
        {
            var gone = !Directory.Exists(item.Target) && !File.Exists(item.Target);

            outcomes.Add(new RemovalOutcome(
                item,
                gone,
                gone ? "the Recycle Bin" : null,
                gone
                    ? null
                    : accepted
                        ? "It is still there. Something has it open, most likely."
                        : "The Recycle Bin would not take it, so it was left where it is."));
        }

        return outcomes;
    }

    private static RemovalOutcome RemoveKey(Leftover item, string backupFolder)
    {
        if (!RegistryGate.IsAllowedKey(item.Target))
        {
            return new RemovalOutcome(item, false, null, "Refused by Islet's registry rules.");
        }

        var backup = RegistryLeftovers.Export(item.Target, backupFolder);
        if (backup is null)
        {
            return new RemovalOutcome(item, false, null,
                "The key could not be exported, so it was not removed. A registry key has no Recycle Bin; " +
                "without the export there would be no way back.");
        }

        var removed = RegistryLeftovers.DeleteKey(item.Target);

        return new RemovalOutcome(
            item,
            removed,
            backup,
            removed ? null : "Windows would not remove the key. The export is still there.");
    }

    private static RemovalOutcome RemoveValue(Leftover item, string backupFolder)
    {
        var (key, value) = SplitValueTarget(item.Target);
        if (key is null || value is null)
        {
            return new RemovalOutcome(item, false, null, "Islet could not read which value this is.");
        }

        if (!RegistryGate.IsAllowedValueKey(key))
        {
            return new RemovalOutcome(item, false, null, "Refused by Islet's registry rules.");
        }

        // The whole key is exported, not the one value: that is what reg.exe
        // writes, and importing it back puts the value back.
        var backup = RegistryLeftovers.Export(key, backupFolder);
        if (backup is null)
        {
            return new RemovalOutcome(item, false, null,
                "The key could not be exported, so the value was not removed.");
        }

        var removed = RegistryLeftovers.DeleteValue(key, value);

        return new RemovalOutcome(
            item,
            removed,
            backup,
            removed ? null : "Windows would not remove the value. The export is still there.");
    }

    private static RemovalOutcome RemoveTask(Leftover item, string backupFolder)
    {
        var backup = ScheduledTaskLeftovers.Export(item.Target, backupFolder);
        if (backup is null)
        {
            return new RemovalOutcome(item, false, null,
                "The task's definition could not be written out, so the task was not removed.");
        }

        var removed = ScheduledTaskLeftovers.Delete(item.Target);

        return new RemovalOutcome(
            item,
            removed,
            backup,
            removed
                ? null
                : "Windows would not remove the task \u2014 usually because it was made by an " +
                  "administrator. The XML is still there, and the command is on the row.");
    }

    /// <summary>
    /// The last gate, run immediately before the delete.
    ///
    /// Everything here was checked when it was found. It is checked again because
    /// the disk is not frozen in between: a folder can be replaced by a junction,
    /// a shortcut by a link, in the minutes a person spends reading the list.
    /// </summary>
    internal static string? RefuseNow(Leftover item, Allowlist gate)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(gate);

        if (item.RefusedReason is not null) return item.RefusedReason;

        if (LeftoverHunt.IsALink(item.Target))
        {
            return "It is a junction or a symbolic link now, whatever it was when the list was made. Left alone.";
        }

        if (item.Kind == LeftoverKind.StartupShortcut)
        {
            return Allowlist.IsAllowedStartupShortcut(item.Target)
                ? null
                : "Refused by Islet's allowlist at the moment of deleting.";
        }

        return gate.IsAllowed(item.Target)
            ? null
            : "Refused by Islet's allowlist at the moment of deleting.";
    }

    /// <summary>Splits "KEY→value" back into its two halves.</summary>
    internal static (string? Key, string? Value) SplitValueTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return (null, null);

        var at = target.IndexOf('\u2192', StringComparison.Ordinal);
        if (at <= 0 || at == target.Length - 1) return (null, null);

        return (target[..at], target[(at + 1)..]);
    }
}
