// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>
/// The sets, in <c>app-sets.json</c>. Reading it opens nothing and looks nothing up.
///
/// It also remembers which sets the user has seen the contents of. A set made on the page
/// has been; one that arrived in a backup, or was changed in the file by something else,
/// has not, and is not opened until it has. The memory is a keyed hash of what a set
/// opens, and the key can only be read by this Windows account on this computer, so a
/// file from anywhere else cannot arrive already approved.
/// </summary>
internal sealed class SetStore
{
    internal const int MostItems = 30;

    public List<AppSet> Sets { get; set; } = [];

    /// <summary>Hashes of the sets that have been looked at. Left out of a backup.</summary>
    public List<string> Seen { get; set; } = [];

    /// <summary>What the hashes are made with, encrypted by Windows. Left out of a backup.</summary>
    public string SeenKey { get; set; } = "";

    /// <summary>True when the file is there and could not be read. See <see cref="LayoutStore.WasUnreadable"/>.</summary>
    [JsonIgnore]
    public bool WasUnreadable { get; private set; }

    private byte[]? _key;

    internal static string FilePath => Path.Combine(Log.Directory, "app-sets.json");

    internal static SetStore Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new SetStore();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"layouts: the file of sets could not be read ({ex.GetType().Name}); starting with none");
            return new SetStore { WasUnreadable = true };
        }
    }

    internal static SetStore Parse(string json)
    {
        var store = JsonSerializer.Deserialize(json, SetJson.Default.SetStore) ?? new SetStore();
        store.Tidy();
        return store;
    }

    /// <summary>False when it could not be written, so that the page can say so.</summary>
    internal bool Save()
    {
        try
        {
            if (WasUnreadable && File.Exists(FilePath))
                File.Move(FilePath, FilePath + ".unreadable", overwrite: true);

            WasUnreadable = false;
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, SetJson.Default.SetStore));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"layouts: the sets were not saved ({ex.GetType().Name})");
            return false;
        }
    }

    /// <summary>JSON can put null anywhere, whatever the types say, and two sets cannot share an id.</summary>
    private void Tidy()
    {
        var kept = new List<AppSet>();
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var set in Sets ?? [])
        {
            if (set is null) continue;

            var id = set.Id;
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) ids.Add(id = LayoutStore.NewId());

            var name = LayoutStore.CleanName(set.Name);
            kept.Add(new AppSet
            {
                Id = id,
                Name = name.Length > 0 ? name : "Set",
                LayoutId = set.LayoutId ?? "",
                Items = [.. (set.Items ?? []).Where(i => i is not null).Take(MostItems)
                    .Select(i => i with { Target = i.Target ?? "", AppName = LayoutStore.CleanName(i.AppName) })],
            });
        }

        Sets = kept;
        Seen = [.. (Seen ?? []).Where(s => s is not null)];
        SeenKey ??= "";
    }

    internal AppSet? Find(string id) => Sets.Find(s => string.Equals(s.Id, id, StringComparison.Ordinal));

    internal AppSet? FindNamed(string name) =>
        Sets.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    // ---- what has been looked at ----

    /// <summary>A set with nothing in it has nothing to look at.</summary>
    internal bool HasBeenSeen(AppSet set) =>
        set.Items.Count == 0 || (Key(make: false) is { } key && Seen.Contains(MarkOf(set, key)));

    /// <summary>The user has this list in front of them and said it is right, or just wrote it.</summary>
    internal void MarkSeen(AppSet set)
    {
        var key = Key(make: true)!;
        var mark = MarkOf(set, key);
        if (!Seen.Contains(mark)) Seen.Add(mark);

        // Only for sets there are, or every version of every set would leave one behind.
        var marks = Sets.Select(s => MarkOf(s, key)).Append(mark).ToHashSet(StringComparer.Ordinal);
        Seen.RemoveAll(m => !marks.Contains(m));
    }

    /// <summary>Over what is opened and in which order, and nothing else: a new name opens nothing new.</summary>
    private static string MarkOf(AppSet set, byte[] key)
    {
        var text = new StringBuilder();
        foreach (var item in set.Items)
            text.Append((int)item.Kind).Append(':').Append(item.Target.Length).Append(':').Append(item.Target);

        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text.ToString())));
    }

    private byte[]? Key(bool make)
    {
        if (_key is not null) return _key;

        try
        {
            if (SeenKey.Length > 0)
                return _key = ProtectedData.Unprotect(Convert.FromBase64String(SeenKey), null, DataProtectionScope.CurrentUser);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Made by another account, or by hand. What it vouches for has not been seen here.
            Log.Write("layouts: the sets came from somewhere else, so they wait to be looked at");
        }

        if (!make) return null;

        _key = RandomNumberGenerator.GetBytes(32);
        SeenKey = Convert.ToBase64String(ProtectedData.Protect(_key, null, DataProtectionScope.CurrentUser));
        Seen.Clear();
        return _key;
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    UseStringEnumConverter = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SetStore))]
internal sealed partial class SetJson : JsonSerializerContext;
