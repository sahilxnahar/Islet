// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// The checks need the versions of these methods that take a folder.
[assembly: InternalsVisibleTo("Islet.Core.Backup.Tests")]

namespace Islet.Core;

/// <summary>A settings file that did not go into a backup, and why.</summary>
public sealed record LeftOut(DataFile File, string Why);

/// <summary>What a backup would hold, before it is written anywhere.</summary>
public sealed record BackupDraft(string Text, IReadOnlyList<DataFile> Files, IReadOnlyList<LeftOut> LeftOut);

/// <summary>One file out of a backup that has been checked.</summary>
public sealed record BackupEntry(DataFile File, string Content);

/// <summary>A backup that has been checked from end to end. Nothing has been changed yet.</summary>
public sealed record RestorePlan(
    DateTime SavedUtc,
    Version Islet,
    IReadOnlyList<BackupEntry> Files,
    int NotUnderstood)
{
    /// <summary>The whole backup as it was read, which is what gets staged.</summary>
    internal string Source { get; init; } = "";

    public bool FromNewerIslet => Islet > Updater.Current;
}

/// <summary>Either a plan, or a sentence for the user saying why there is not one.</summary>
public sealed record BackupReading(RestorePlan? Plan, string? Problem);

/// <summary>How a restore went, in words for the user.</summary>
/// <param name="CopyFolder">Where the settings from before it are, if a copy was made.</param>
public sealed record RestoreOutcome(bool Restored, string Message, string? CopyFolder);

/// <summary>
/// Saves Islet's settings to one file and puts them back.
///
/// <para>
/// <b>Saving</b> takes the files <see cref="DataFiles.InBackup"/> names and nothing
/// else. The result is plain JSON rather than a zip: there is nothing to unpack, so
/// there is no archive entry to point outside the folder and no small file that
/// expands into a large one, and anyone can open it and see what they are carrying.
/// </para>
/// <para>
/// <b>Restoring takes two steps, on either side of a restart.</b> While Islet runs,
/// every module holds its settings in memory and writes them out when it likes; the
/// app itself saves settings.json as it exits. A file replaced under a running Islet
/// would be overwritten by the old values minutes later, or half would and half would
/// not. So <see cref="Stage"/> only leaves the checked backup in the data folder, and
/// <see cref="ApplyPending"/> puts it in place at the next start, before anything has
/// read a setting.
/// </para>
/// <para>
/// A restore either happens or does not. The current files are copied first, a marker
/// says where the copies are, and the marker is removed only once every file is in
/// place. Any failure puts the copies back, and so does the next start if the
/// computer lost power in the middle.
/// </para>
/// </summary>
public static partial class SettingsBackup
{
    /// <summary>Raised only when an older Islet could no longer read the file safely.</summary>
    public const int FormatVersion = 1;

    public const string Extension = ".islet-backup";

    internal const string PendingName = "restore-pending.json";
    internal const string MarkerName = "restore-running.json";
    internal const string CopiesName = "before-restore";

    /// <summary>A replacement list of 4 MB is around fifty thousand entries.</summary>
    internal const int MaxEntryBytes = 4 * 1024 * 1024;

    internal const int MaxBackupBytes = 32 * 1024 * 1024;

    private const int CopiesKept = 3;
    private const string Kind = "islet-settings-backup";
    private const string ProfileToken = "%USERPROFILE%";

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The modules let these files be edited by hand, so comments are not damage.</summary>
    private static readonly JsonDocumentOptions Lenient = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        AllowDuplicateProperties = false,
    };

    private static readonly JsonDocumentOptions Exact = new() { AllowDuplicateProperties = false };

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,

        // The default escapes every letter outside ASCII, which would make a list of
        // Hindi replacements unreadable in a file whose point is that it can be read.
        // This is never put in a web page, which is what the default guards against.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ------------------------------------------------------------------
    // Saving
    // ------------------------------------------------------------------

    public static string SuggestedFileName(DateTime now) =>
        "Islet settings " + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + Extension;

    /// <summary>Gathers the settings as they are on disk. Writes nothing.</summary>
    public static BackupDraft Create() => Create(Log.Directory, Profile);

    internal static BackupDraft Create(string folder, string profile)
    {
        var entries = new JsonArray();
        var included = new List<DataFile>();
        var leftOut = new List<LeftOut>();

        foreach (var file in DataFiles.InBackup)
        {
            var path = Path.Combine(folder, file.Name);
            if (!File.Exists(path)) continue;

            string content;
            try
            {
                if (new FileInfo(path).Length > MaxEntryBytes)
                {
                    leftOut.Add(new LeftOut(file, "it is too large"));
                    continue;
                }

                content = Portable(file, ReadStrict(path, MaxEntryBytes), profile);
                if (Encoding.UTF8.GetByteCount(content) > MaxEntryBytes)
                {
                    leftOut.Add(new LeftOut(file, "it is too large"));
                    continue;
                }
            }
            catch (Exception ex) when (ex is JsonException or DecoderFallbackException or InvalidDataException
                                           or InvalidOperationException)
            {
                // Reported rather than carried: a damaged file would be refused on
                // the way back in, and take the rest of the backup with it.
                leftOut.Add(new LeftOut(file, "it is damaged"));
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                leftOut.Add(new LeftOut(file, "it could not be read"));
                continue;
            }

            entries.Add(new JsonObject
            {
                ["name"] = file.Name,
                ["sha256"] = Hash(content),
                ["content"] = content,
            });
            included.Add(file);
        }

        var document = new JsonObject
        {
            ["kind"] = Kind,
            ["format"] = FormatVersion,
            ["note"] = "Islet settings. Not encrypted: anyone who opens this file can read every text replacement in it.",
            ["islet"] = Updater.Current.ToString(3),
            ["savedUtc"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["files"] = entries,
        };

        return new BackupDraft(document.ToJsonString(Pretty), included, leftOut);
    }

    /// <summary>
    /// Writes the backup and reads it back, so "saved" means "saved and would restore".
    /// Null when it worked, otherwise a sentence for the user.
    /// </summary>
    public static string? Save(BackupDraft draft, string path)
    {
        ArgumentNullException.ThrowIfNull(draft);

        if (draft.Files.Count == 0) return "There are no settings to save yet.";

        // Not AtomicFile: that keeps the version it replaced as "….bak" beside the
        // file, which is right in Islet's own folder and wrong in somebody's
        // Documents, where it would be a second readable copy they never asked for.
        var temporary = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";

        try
        {
            WriteFlushed(temporary, Strict.GetBytes(draft.Text));

            if (Read(temporary).Problem is { } problem) return problem;

            File.Move(temporary, path, overwrite: true);
            Log.Write($"backup: saved {draft.Files.Count} settings files, left out {draft.LeftOut.Count}");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Write($"backup: could not save ({ex.GetType().Name})");
            return "The backup could not be saved there. Nothing was written. Try another folder.";
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    // ------------------------------------------------------------------
    // Reading and checking
    // ------------------------------------------------------------------

    /// <summary>Reads and checks a whole backup. Changes nothing, whatever the file holds.</summary>
    public static BackupReading Read(string path)
    {
        string text;
        try
        {
            text = ReadStrict(path, MaxBackupBytes);
        }
        catch (InvalidDataException)
        {
            return Bad("That file is far larger than an Islet backup. Nothing was changed.");
        }
        catch (DecoderFallbackException)
        {
            return Bad("That is not an Islet backup, or it is damaged. Nothing was changed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Bad("That file could not be opened. Nothing was changed.");
        }

        try
        {
            return Parse(text, Updater.Current);
        }
        catch (InvalidOperationException)
        {
            // Valid JSON can still escape half a character, which is refused only when
            // the string is asked for.
            return Bad("That is not an Islet backup, or it is damaged. Nothing was changed.");
        }
    }

    internal static BackupReading Parse(string text, Version running)
    {
        const string damaged = "That is not an Islet backup, or it is damaged. Nothing was changed.";

        JsonObject? document;
        try
        {
            document = JsonNode.Parse(text, documentOptions: Exact) as JsonObject;
        }
        catch (JsonException)
        {
            return Bad(damaged);
        }

        if (document is null || TextOf(document["kind"]) != Kind) return Bad(damaged);
        if (document["format"] is not JsonValue number || !number.TryGetValue<int>(out var format) || format < 1)
            return Bad(damaged);

        if (format > FormatVersion)
        {
            return Bad("That backup was saved by a newer version of Islet, which this one cannot read. "
                       + "Update Islet, then try again. Nothing was changed.");
        }

        if (!Version.TryParse(TextOf(document["islet"]), out var madeBy)) return Bad(damaged);
        madeBy = Updater.Normalise(madeBy);

        if (!DateTime.TryParse(TextOf(document["savedUtc"]), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var saved))
        {
            return Bad(damaged);
        }

        if (document["files"] is not JsonArray files) return Bad(damaged);

        var found = new List<BackupEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notUnderstood = 0;

        foreach (var item in files)
        {
            if (item is not JsonObject entry
                || TextOf(entry["name"]) is not { } name
                || TextOf(entry["sha256"]) is not { } hash
                || TextOf(entry["content"]) is not { } content)
            {
                return Bad(damaged);
            }

            // First, and whatever version wrote it. Only names from our own list are
            // ever turned into a path, so this could not escape the folder anyway; a
            // file that tries is not a backup, and none of it should be trusted.
            if (!IsPlainName(name))
                return Bad("That file names a place outside Islet's own folder, so it has not been used. Nothing was changed.");

            if (!seen.Add(name)) return Bad(damaged);

            if (Encoding.UTF8.GetByteCount(content) > MaxEntryBytes)
                return Bad("That file holds a setting far larger than Islet would save. Nothing was changed.");

            if (!string.Equals(hash, Hash(content), StringComparison.OrdinalIgnoreCase))
                return Bad("That backup is damaged, or has been changed since it was saved. Nothing was changed.");

            var known = DataFiles.Find(name);

            if (known is null && madeBy > Updater.Normalise(running))
            {
                // A module this version does not have. Skipped and counted, so that a
                // newer backup is still worth something here.
                notUnderstood++;
                continue;
            }

            // Known but not InBackup covers clipboard.dat and the recovery markers: a
            // file that wants to plant one of those did not come from Save.
            if (known is not { InBackup: true })
                return Bad("That file holds something Islet does not put in a backup, so it has not been used. Nothing was changed.");

            if (!IsUsable(known, content))
                return Bad("Some of the settings in that backup cannot be read. Nothing was changed.");

            found.Add(new BackupEntry(known, content));
        }

        if (found.Count == 0) return Bad("That backup holds no settings this version of Islet can use. Nothing was changed.");

        return new BackupReading(new RestorePlan(saved, madeBy, found, notUnderstood) { Source = text }, null);
    }

    private static BackupReading Bad(string why) => new(null, why);

    private static string? TextOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    internal static bool IsPlainName(string name) =>
        name.Length is > 0 and <= 100
        && name.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
        && !name.Contains("..", StringComparison.Ordinal)
        && name[0] != '.' && name[^1] != '.';

    /// <summary>
    /// Whether the owner of the file could read this. Core knows two of the types and
    /// checks them properly; for a module's own file it can say only that it is JSON
    /// of the right outline, and the module's loader has the last word.
    /// </summary>
    private static bool IsUsable(DataFile file, string content)
    {
        if (file.Format == DataFormat.Csv) return !content.Contains('\0', StringComparison.Ordinal);

        try
        {
            if (JsonNode.Parse(content, documentOptions: Lenient) is not JsonObject) return false;

            if (file.Name == "settings.json")
                return JsonSerializer.Deserialize(content, SettingsJson.Default.Settings) is { Modules: not null };

            if (file.Name == "shortcuts.json")
                return JsonSerializer.Deserialize(content, ShortcutJson.Default.ShortcutStore) is { Overrides: not null };

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------
    // Between computers
    // ------------------------------------------------------------------

    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>A file as it goes into a backup: without what belongs to this computer.</summary>
    private static string Portable(DataFile file, string content, string profile)
    {
        if (file.Format != DataFormat.Json)
            return IsUsable(file, content) ? content : throw new JsonException();

        if (JsonNode.Parse(content, documentOptions: Lenient) is not JsonObject settings) throw new JsonException();

        foreach (var name in file.StaysHere) Take(settings, name);
        ChangePaths(settings, file.Paths, path => Shorten(path, profile));

        var portable = settings.ToJsonString(Pretty);
        return IsUsable(file, portable) ? portable : throw new JsonException();
    }

    /// <summary>
    /// A file as it goes back onto a computer: with that computer's own values where
    /// the backup has no business having any. A backup that holds them anyway — an
    /// edited one — does not get to set them.
    /// </summary>
    internal static string Localise(DataFile file, string content, string? current, string profile)
    {
        if (file.Format != DataFormat.Json || (file.StaysHere.Count == 0 && file.Paths.Count == 0)) return content;

        var settings = (JsonObject)JsonNode.Parse(content, documentOptions: Lenient)!;

        JsonObject? here = null;
        try
        {
            if (current is not null) here = JsonNode.Parse(current, documentOptions: Lenient) as JsonObject;
        }
        catch (JsonException)
        {
            // What is there now is damaged, so there is nothing in it to keep.
        }

        foreach (var name in file.StaysHere)
        {
            Take(settings, name);
            if (here is not null && Take(here, name) is { } kept) Put(settings, name, kept);
        }

        ChangePaths(settings, file.Paths, path => Lengthen(path, profile));
        return settings.ToJsonString(Pretty);
    }

    /// <summary>
    /// Removes a property and returns it, ignoring case: some modules write camelCase
    /// and some do not, and a module that changes its mind must not leak the value.
    /// </summary>
    private static (string Name, JsonNode? Value)? Take(JsonObject from, string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0) return Inside(from, name[..dot]) is { } inner ? Take(inner, name[(dot + 1)..]) : null;

        (string, JsonNode?)? taken = null;

        foreach (var key in from.Select(static p => p.Key).ToArray())
        {
            if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) continue;

            var value = from[key];
            from.Remove(key);
            taken = (key, value);
        }

        return taken;
    }

    /// <summary>
    /// Puts back what <see cref="Take"/> returned. A list the backup does not have is not
    /// made for it: everything in it is then at its default, and so is this.
    /// </summary>
    private static void Put(JsonObject into, string name, (string Name, JsonNode? Value) kept)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0) into[kept.Name] = kept.Value;
        else if (Inside(into, name[..dot]) is { } inner) Put(inner, name[(dot + 1)..], kept);
    }

    private static JsonObject? Inside(JsonObject from, string name) =>
        from.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value as JsonObject;

    private static void ChangePaths(JsonObject settings, IReadOnlyList<string> names, Func<string, string> change)
    {
        foreach (var name in names)
        {
            foreach (var key in settings.Select(static p => p.Key).ToArray())
            {
                if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) continue;

                if (settings[key] is JsonArray list)
                {
                    for (var i = 0; i < list.Count; i++)
                        if (TextOf(list[i]) is { } item) list[i] = change(item);
                }
                else if (TextOf(settings[key]) is { } path)
                {
                    settings[key] = change(path);
                }
            }
        }
    }

    private static string Shorten(string path, string profile) =>
        profile.Length > 0 && path.StartsWith(profile, StringComparison.OrdinalIgnoreCase)
                           && (path.Length == profile.Length || path[profile.Length] == '\\')
            ? ProfileToken + path[profile.Length..]
            : path;

    /// <summary>Only our own token, only at the front. Not the general expansion of any variable.</summary>
    private static string Lengthen(string path, string profile) =>
        profile.Length > 0 && path.StartsWith(ProfileToken, StringComparison.OrdinalIgnoreCase)
            ? profile + path[ProfileToken.Length..]
            : path;

    // ------------------------------------------------------------------
    // Restoring
    // ------------------------------------------------------------------

    /// <summary>
    /// Leaves a checked backup for the next start to put in place. True if it is there.
    /// </summary>
    public static bool Stage(RestorePlan plan) => Stage(plan, Log.Directory);

    internal static bool Stage(RestorePlan plan, string folder)
    {
        ArgumentNullException.ThrowIfNull(plan);

        try
        {
            AtomicFile.WriteAllText(Path.Combine(folder, PendingName), plan.Source);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"backup: could not prepare the restore ({ex.GetType().Name})");
            return false;
        }
    }

    /// <summary>What <see cref="ApplyPending"/> did in this run of Islet, for the settings page to say.</summary>
    public static RestoreOutcome? LastOutcome { get; private set; }

    /// <summary>
    /// Puts a staged restore in place, or undoes one that was interrupted. Call it
    /// once, after the single-instance check and before anything reads a setting.
    ///
    /// Costs two File.Exists calls on every ordinary start, and never throws: a
    /// restore that goes wrong must not be the reason Islet does not open.
    /// </summary>
    public static RestoreOutcome? ApplyPending() => LastOutcome = ApplyPending(Log.Directory, Profile, null);

    /// <param name="beforeEach">Runs before each file is replaced. The checks throw from it.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Anything thrown here would stop Islet from starting, and the files must be put back whatever it was.")]
    internal static RestoreOutcome? ApplyPending(string folder, string profile, Action<string>? beforeEach)
    {
        var pending = Path.Combine(folder, PendingName);
        var marker = Path.Combine(folder, MarkerName);

        if (File.Exists(marker))
        {
            // The last attempt did not finish. Back to how things were, and no second
            // try: whatever stopped it the first time may well be the restore itself.
            var undone = UndoFromMarker(folder, marker);
            TryDelete(pending);
            Log.Write(undone ? "backup: an interrupted restore was undone" : "backup: could not undo an interrupted restore");

            return new RestoreOutcome(false, undone
                ? "The last restore was interrupted, so your settings were put back as they were before it."
                : "The last restore was interrupted, and some settings could not be put back. "
                  + "Islet will try again the next time it starts. The originals are in the folder below.",
                Path.Combine(folder, CopiesName));
        }

        if (!File.Exists(pending)) return null;

        string? copy = null;
        try
        {
            var reading = Read(pending);
            if (reading.Plan is not { } plan)
            {
                TryDelete(pending);
                Log.Write("backup: the waiting restore was refused");
                return new RestoreOutcome(false, reading.Problem!, null);
            }

            copy = CopyCurrent(folder, profile);

            // Everything is worked out before anything is replaced, so that a file
            // that cannot be read or merged stops the restore while it is still free.
            var ready = new List<(DataFile File, string Text)>();
            foreach (var entry in plan.Files)
            {
                var target = Path.Combine(folder, entry.File.Name);
                string? current = null;
                try
                {
                    if (entry.File.StaysHere.Count > 0 && File.Exists(target)) current = ReadStrict(target, MaxBackupBytes);
                }
                catch (Exception ex) when (ex is DecoderFallbackException or InvalidDataException)
                {
                    // Damaged already. The restore is the repair.
                }

                ready.Add((entry.File, Localise(entry.File, entry.Content, current, profile)));
            }

            WriteMarker(folder, marker, copy, plan.Files);

            foreach (var (file, text) in ready)
            {
                beforeEach?.Invoke(file.Name);

                // The byte order mark on the replacement list is deliberate, and is
                // how that module writes it: Excel guesses the encoding without one.
                AtomicFile.WriteAllText(Path.Combine(folder, file.Name), text,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: file.Format == DataFormat.Csv));
            }

            // The moment it becomes final. In this order, because losing power after
            // this line repeats a finished restore, and the other way round undoes one.
            File.Delete(marker);
            TryDelete(pending);
            RemoveOldCopies(folder, copy);

            Log.Write($"backup: restored {ready.Count} settings files");
            return new RestoreOutcome(true,
                "Your settings were restored. The ones you had before are in the folder below.", copy);
        }
        catch (Exception ex)
        {
            Log.Write($"backup: the restore failed ({ex.GetType().Name})");

            var undone = !File.Exists(marker) || UndoFromMarker(folder, marker);
            TryDelete(pending);

            return new RestoreOutcome(false, undone
                ? "The backup could not be restored, so nothing was changed."
                : "The backup could not be restored, and some settings could not be put back. "
                  + "Islet will try again the next time it starts. The originals are in the folder below.",
                undone ? null : copy);
        }
    }

    /// <summary>
    /// Copies every settings file as it is, byte for byte, and also saves them as a
    /// backup, so that undoing a restore is another restore rather than a job for
    /// File Explorer. Returns the folder.
    /// </summary>
    private static string CopyCurrent(string folder, string profile)
    {
        var when = DateTime.Now;
        string copy;
        do
        {
            copy = Path.Combine(folder, CopiesName, when.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture));
            when = when.AddMilliseconds(1);
        }
        while (Directory.Exists(copy));

        Directory.CreateDirectory(copy);

        foreach (var file in DataFiles.InBackup)
        {
            var source = Path.Combine(folder, file.Name);
            if (File.Exists(source)) WriteFlushed(Path.Combine(copy, file.Name), File.ReadAllBytes(source));
        }

        WriteFlushed(Path.Combine(copy, "Settings before the restore" + Extension),
            Strict.GetBytes(Create(folder, profile).Text));

        return copy;
    }

    private static void WriteMarker(string folder, string marker, string copy, IReadOnlyList<BackupEntry> files)
    {
        var names = new JsonArray();
        foreach (var entry in files)
        {
            names.Add(new JsonObject
            {
                ["name"] = entry.File.Name,
                ["existed"] = File.Exists(Path.Combine(folder, entry.File.Name)),
            });
        }

        AtomicFile.WriteAllText(marker,
            new JsonObject { ["copy"] = Path.GetFileName(copy), ["files"] = names }.ToJsonString(Pretty));
    }

    /// <summary>
    /// Puts back what the marker says was there. The marker goes only when every file
    /// is back, so a file that is in use now is tried again at the next start.
    /// </summary>
    private static bool UndoFromMarker(string folder, string marker)
    {
        try
        {
            var note = JsonNode.Parse(File.ReadAllText(marker)) as JsonObject;
            var name = TextOf(note?["copy"]);

            if (name is null || !CopyName().IsMatch(name) || note!["files"] is not JsonArray files
                || !Directory.Exists(Path.Combine(folder, CopiesName, name)))
            {
                // The marker is written whole or not at all, so somebody has been in
                // here. There is nothing left to undo with, and it must not come back
                // at every start for ever.
                Log.Write("backup: the note about an interrupted restore is unreadable");
                TryDelete(marker);
                return false;
            }

            var copy = Path.Combine(folder, CopiesName, name);
            var all = true;

            foreach (var item in files)
            {
                if (DataFiles.Find(TextOf(item?["name"])) is not { InBackup: true } file) continue;

                var target = Path.Combine(folder, file.Name);
                TryDelete(target + ".tmp");

                try
                {
                    if (item!["existed"]?.GetValue<bool>() == true)
                    {
                        var original = File.ReadAllBytes(Path.Combine(copy, file.Name));

                        // A file the restore never reached is already right, and may
                        // be the very one that is locked.
                        if (File.Exists(target) && IsSame(target, original)) continue;

                        WriteFlushed(target + ".tmp", original);
                        File.Move(target + ".tmp", target, overwrite: true);
                    }
                    else if (File.Exists(target))
                    {
                        File.Delete(target);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Write($"backup: could not put a settings file back ({ex.GetType().Name})");
                    all = false;
                }
            }

            if (all) File.Delete(marker);
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Log.Write($"backup: could not read the note about an interrupted restore ({ex.GetType().Name})");
            if (ex is JsonException or InvalidOperationException) TryDelete(marker);
            return false;
        }
    }

    private static bool IsSame(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length != bytes.Length) return false;

        var there = new byte[bytes.Length];
        stream.ReadExactly(there);
        return there.AsSpan().SequenceEqual(bytes);
    }

    private static void RemoveOldCopies(string folder, string newest)
    {
        try
        {
            // These hold text replacements in readable form, so they are not kept for ever.
            var old = Directory.GetDirectories(Path.Combine(folder, CopiesName))
                .Where(d => CopyName().IsMatch(Path.GetFileName(d)) && d != newest)
                .OrderByDescending(static d => d, StringComparer.Ordinal)
                .Skip(CopiesKept - 1);

            foreach (var copy in old) Directory.Delete(copy, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"backup: could not remove an old copy ({ex.GetType().Name})");
        }
    }

    [GeneratedRegex(@"^\d{8}-\d{9}\z")]
    private static partial Regex CopyName();

    // ------------------------------------------------------------------

    private static string Hash(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    /// <summary>
    /// Reads UTF-8 or throws. The ordinary readers replace what they cannot decode,
    /// which would turn a damaged list into a quietly wrong one.
    /// </summary>
    private static string ReadStrict(string path, int limit)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > limit) throw new InvalidDataException();

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);

        var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        return Strict.GetString(bytes, start, bytes.Length - start);
    }

    private static void WriteFlushed(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
