// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Usage;

internal sealed class ProgramTime
{
    public string Name { get; set; } = "";

    public double Seconds { get; set; }

    [JsonIgnore]
    internal TimeSpan Time => TimeSpan.FromSeconds(Seconds);
}

/// <summary>One day: programs, and how long each was in front. Not when, and nothing about what was in them.</summary>
internal sealed class DayRecord
{
    /// <summary>By file name.</summary>
    public Dictionary<string, ProgramTime> Programs { get; set; } = [];

    /// <summary>Whose limit was mentioned already, so that it is mentioned once a day.</summary>
    public HashSet<string> Told { get; set; } = [];

    internal void Add(ProgramId program, TimeSpan time)
    {
        if (!Programs.TryGetValue(program.Key, out var entry)) Programs[program.Key] = entry = new ProgramTime();
        entry.Name = program.Name;
        entry.Seconds += time.TotalSeconds;
    }

    internal void Add(DayRecord other)
    {
        foreach (var (key, entry) in other.Programs) Add(new ProgramId(key, entry.Name), entry.Time);
        Told.UnionWith(other.Told);
    }

    internal bool Remove(string key) => Programs.Remove(key) | Told.Remove(key);

    internal TimeSpan Total => TimeSpan.FromSeconds(Programs.Values.Sum(p => p.Seconds));
}

/// <summary>Programs somebody named. As private as the record, since one of the lists says what they want kept out of it.</summary>
internal sealed class Choices
{
    /// <summary>File name to the name shown.</summary>
    public SortedDictionary<string, string> LeftOut { get; set; } = new(StringComparer.Ordinal);

    /// <summary>File name to minutes a day.</summary>
    public SortedDictionary<string, int> Limits { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// The record, in the <c>usage</c> folder: a small file for each day, and one for the lists.
///
/// Encrypted by Windows for this account (DPAPI), the way the clipboard history is. A backup
/// program, a synced folder, another account or a disk taken out of the laptop does not get
/// to read it. A program running as the same person could ask Windows to decrypt it too, and
/// nothing an ordinary app stores can be kept from that.
/// </summary>
internal static class UsageStore
{
    private const string DayExtension = ".day";
    private const string DateFormat = "yyyy-MM-dd";

    private static ReadOnlySpan<byte> Mark => "ISLET-DPAPI-1\n"u8;

    internal static string Folder => Path.Combine(Log.Directory, "usage");

    private static string ChoicesPath => Path.Combine(Folder, "choices.dat");

    internal static string PathOf(DateOnly day) =>
        Path.Combine(Folder, day.ToString(DateFormat, CultureInfo.InvariantCulture) + DayExtension);

    // ---- days ----

    /// <summary>False when there is a file and it cannot be opened just now, so that nobody writes over it.</summary>
    internal static bool TryLoad(DateOnly day, out DayRecord record)
    {
        record = new DayRecord();
        var path = PathOf(day);
        try
        {
            if (File.Exists(path)) record = Read<DayRecord>(path);
            foreach (var key in record.Programs.Where(p => p.Value is null || !double.IsFinite(p.Value.Seconds) || p.Value.Seconds < 0).Select(p => p.Key).ToArray())
                record.Programs.Remove(key);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            // Damaged, or from another account. Set aside, and deleted along with that day.
            Log.Write($"usage: a day could not be read ({ex.GetType().Name})");
            return Try(() => File.Move(path, path + ".unreadable", overwrite: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool Save(DateOnly day, DayRecord record) => Try(() => Write(PathOf(day), record));

    /// <summary>The days there is anything about, oldest first.</summary>
    internal static List<DateOnly> Days() =>
        [.. Files().Where(f => f.EndsWith(DayExtension, StringComparison.Ordinal)).Select(DayOf).OfType<DateOnly>().Order()];

    /// <summary>Deletes every day before this one, whatever state its file is in.</summary>
    internal static void Prune(DateOnly oldest)
    {
        foreach (var file in Files().Where(f => DayOf(f) < oldest)) Try(() => File.Delete(file));
    }

    /// <summary>Takes one program out of every day kept.</summary>
    internal static bool Remove(string key)
    {
        var all = true;
        foreach (var day in Days())
        {
            if (!TryLoad(day, out var record)) all = false;
            else if (record.Remove(key)) all &= Save(day, record);
        }

        return all;
    }

    /// <summary>
    /// Every file but the lists of programs, which are choices: without the list of what to
    /// leave out, those programs would begin to be written down.
    /// </summary>
    internal static bool DeleteDays()
    {
        var all = true;
        foreach (var file in Files().Where(f => !f.Equals(ChoicesPath, StringComparison.OrdinalIgnoreCase)))
            all &= Try(() => File.Delete(file));
        return all;
    }

    // ---- the lists ----

    /// <summary>Null when they are there and cannot be read.</summary>
    internal static Choices? LoadChoices()
    {
        try
        {
            return File.Exists(ChoicesPath) ? Read<Choices>(ChoicesPath) : new Choices();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"usage: the lists of programs could not be read ({ex.GetType().Name})");
            return null;
        }
    }

    internal static bool Save(Choices choices) => Try(() => Write(ChoicesPath, choices));

    // ---- files ----

    private static string[] Files()
    {
        try
        {
            return Directory.Exists(Folder) ? Directory.GetFiles(Folder) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static DateOnly? DayOf(string path)
    {
        var name = Path.GetFileName(path);
        return name.Length > DateFormat.Length &&
               DateOnly.TryParseExact(name[..DateFormat.Length], DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;
    }

    private static T Read<T>(string path) where T : new()
    {
        var stored = File.ReadAllBytes(path);
        if (!stored.AsSpan().StartsWith(Mark)) throw new CryptographicException("Not one of this module's files.");
        return JsonSerializer.Deserialize<T>(ProtectedData.Unprotect(stored[Mark.Length..], null, DataProtectionScope.CurrentUser)) ?? new T();
    }

    /// <summary>
    /// Beside the target and then moved over it, so a crash cannot leave half a file. Not
    /// Core's AtomicFile, which keeps the version before: deleted has to mean deleted.
    /// </summary>
    private static void Write<T>(string path, T what)
    {
        Directory.CreateDirectory(Folder);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, [.. Mark, .. ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(what), null, DataProtectionScope.CurrentUser)]);
        File.Move(temp, path, overwrite: true);
    }

    private static bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Write($"usage: a file could not be written or deleted ({ex.GetType().Name})");
            return false;
        }
    }
}
