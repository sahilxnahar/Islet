// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.FolderRules;

/// <summary>What is in <c>folder-rules.json</c>.</summary>
internal sealed class SavedRules
{
    /// <summary>Each one on its own, so that one that cannot be read does not take the others with it.</summary>
    public List<JsonElement>? Rules { get; set; }

    /// <summary>More files than this at once, and somebody is asked first.</summary>
    public int Limit { get; set; } = RuleStore.UsualLimit;

    /// <summary>Whether a notice says so each time files were tidied.</summary>
    public bool Tell { get; set; } = true;

    /// <summary>Marks of the rules that were switched on here. Left out of a backup.</summary>
    public List<string>? Seen { get; set; }

    /// <summary>What the marks are made with, encrypted by Windows. Left out of a backup.</summary>
    public string? SeenKey { get; set; }
}

/// <summary>
/// The rules, in <c>folder-rules.json</c>.
///
/// A rule moves files without being asked, so it only runs when somebody has seen on this PC what
/// it would do and switched it on. That is remembered as a keyed hash of everything the rule says,
/// and the key can only be read by this Windows account on this computer. A rule that came in a
/// backup, or that something else changed in the file, has no such mark and waits. The mark goes
/// when a rule is switched off, so that an old backup cannot switch it on again.
/// </summary>
internal sealed class RuleStore
{
    internal const int UsualLimit = 50;
    internal static readonly int[] Limits = [10, 25, 50, 100, 250];

    private readonly List<FolderRule> _rules = [];
    private List<string> _seen = [];
    private string _seenKey = "";
    private byte[]? _key;
    private bool _unread;

    internal static string FilePath => Path.Combine(Log.Directory, "folder-rules.json");

    private static string Aside => FilePath + ".unreadable";

    internal IReadOnlyList<FolderRule> Rules => _rules;

    internal int Limit { get; set; } = UsualLimit;

    internal bool Tell { get; set; } = true;

    /// <summary>What went wrong with the file, for the page to say, or null.</summary>
    internal string? Trouble { get; private set; }

    internal bool SaveFailed { get; private set; }

    internal static RuleStore Load()
    {
        var store = new RuleStore();
        if (!File.Exists(FilePath)) return store;

        string text;
        try
        {
            text = File.ReadAllText(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"folder rules: the rules could not be read ({ex.GetType().Name})");
            store._unread = true;
            store.Trouble = Tr("Windows would not let Islet read the saved rules, so none are running. If you add one now, the old file is kept as folder-rules.json.unreadable.");
            return store;
        }

        if (store.Fill(text, out var lost))
        {
            if (lost == 0) return store;
            KeepAside(move: false);
            store.Trouble = Plural(lost,
                $"{lost} saved rule could not be read and is not in this list. A copy of the file is kept as folder-rules.json.unreadable.",
                $"{lost} saved rules could not be read and are not in this list. A copy of the file is kept as folder-rules.json.unreadable.");
            return store;
        }

        store.Trouble = Tr("The saved rules were damaged. The file is kept as folder-rules.json.unreadable, and there are no rules here now.");
        store.UsePrevious();
        KeepAside(move: true);
        return store;
    }

    /// <summary>The copy AtomicFile leaves beside the file, all switched off: the change that is lost may have been switching one off.</summary>
    private void UsePrevious()
    {
        try
        {
            if (!File.Exists(FilePath + ".bak") || !Fill(File.ReadAllText(FilePath + ".bak"), out _)) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        AllOff();
        Trouble = Tr("The saved rules were damaged. These are from the copy before, all switched off, because the last change to them is lost.");
    }

    internal void AllOff()
    {
        for (var i = 0; i < _rules.Count; i++) _rules[i] = _rules[i] with { On = false };
        _seen.Clear();
    }

    /// <summary>What the rules had done is lost, and with it which files they must leave alone.</summary>
    internal void HistoryIsLost()
    {
        if (!_rules.Exists(static r => r.On)) return;
        AllOff();
        Trouble = Tr("The history of what the rules did is lost, and with it which files they had dealt with. They are all switched off, so that nothing is done twice.");
        Save();
    }

    private bool Fill(string text, out int lost)
    {
        lost = 0;
        SavedRules? saved;
        try
        {
            saved = JsonSerializer.Deserialize(text, RulesJson.Default.SavedRules);
        }
        catch (JsonException)
        {
            Log.Write("folder rules: the rules are damaged");
            return false;
        }

        if (saved is null) return false;

        var ids = new HashSet<Guid>();
        foreach (var element in saved.Rules ?? [])
        {
            FolderRule? rule = null;
            try
            {
                rule = element.Deserialize(RulesJson.Default.FolderRule)?.Tidied();
            }
            catch (JsonException)
            {
                // From a newer Islet, or changed by hand. Counted below.
            }

            if (rule is null || rule.Missing() is not null || _rules.Count == FolderRule.MostRules)
            {
                lost++;
                continue;
            }

            if (!ids.Add(rule.Id)) rule = rule with { Id = Guid.NewGuid() };
            ids.Add(rule.Id);
            _rules.Add(rule);
        }

        Limit = Limits.Contains(saved.Limit) ? saved.Limit : UsualLimit;
        Tell = saved.Tell;
        _seen = [.. (saved.Seen ?? []).Where(static s => s is not null)];
        _seenKey = saved.SeenKey ?? "";
        return true;
    }

    private static void KeepAside(bool move)
    {
        try
        {
            if (move) File.Move(FilePath, Aside, overwrite: true);
            else File.Copy(FilePath, Aside, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"folder rules: the damaged rules could not be set aside ({ex.GetType().Name})");
        }
    }

    internal bool Save()
    {
        try
        {
            if (_unread && File.Exists(FilePath)) File.Move(FilePath, Aside, overwrite: true);
            _unread = false;
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(new SavedRules
            {
                Rules = [.. _rules.Select(static r => JsonSerializer.SerializeToElement(r, RulesJson.Default.FolderRule))],
                Limit = Limit,
                Tell = Tell,
                Seen = _seen,
                SeenKey = _seenKey,
            }, RulesJson.Default.SavedRules));
            SaveFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"folder rules: the rules could not be saved ({ex.GetType().Name})");
            SaveFailed = true;
        }

        return !SaveFailed;
    }

    internal FolderRule? Find(Guid id) => _rules.Find(r => r.Id == id);

    /// <summary>Those that run: switched on, and switched on here.</summary>
    internal IReadOnlyList<FolderRule> Active() => [.. _rules.Where(r => r.On && IsSeen(r))];

    /// <summary>In the place of the one with the same id, or at the end.</summary>
    internal void Put(FolderRule rule)
    {
        var at = _rules.FindIndex(r => r.Id == rule.Id);
        if (at >= 0) _rules[at] = rule;
        else if (_rules.Count < FolderRule.MostRules) _rules.Add(rule);
        Prune();
        Save();
    }

    internal void Remove(Guid id)
    {
        if (_rules.RemoveAll(r => r.Id == id) == 0) return;
        Prune();
        Save();
    }

    internal void Swap(Guid id, int by)
    {
        var at = _rules.FindIndex(r => r.Id == id);
        if (at < 0 || at + by < 0 || at + by >= _rules.Count) return;
        (_rules[at], _rules[at + by]) = (_rules[at + by], _rules[at]);
        Save();
    }

    // ---- what was agreed to on this PC ----

    internal bool IsSeen(FolderRule rule) => Key(make: false) is { } key && _seen.Contains(MarkOf(rule, key));

    /// <summary>Somebody has looked at what the rule would do and switched it on. Not saved here: what follows always is.</summary>
    internal void See(FolderRule rule)
    {
        var mark = MarkOf(rule, Key(make: true)!);
        if (!_seen.Contains(mark)) _seen.Add(mark);
    }

    /// <summary>Only the marks of rules that are on. A rule that was switched off has to be looked at again.</summary>
    private void Prune()
    {
        if (Key(make: false) is not { } key) return;
        var marks = _rules.Where(static r => r.On).Select(r => MarkOf(r, key)).ToHashSet(StringComparer.Ordinal);
        _seen.RemoveAll(m => !marks.Contains(m));
    }

    private static string MarkOf(FolderRule rule, byte[] key) => Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(rule.Id.ToString("N") + rule.Substance)));

    private byte[]? Key(bool make)
    {
        if (_key is not null) return _key;

        try
        {
            if (_seenKey.Length > 0) return _key = ProtectedData.Unprotect(Convert.FromBase64String(_seenKey), null, DataProtectionScope.CurrentUser);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Made by another account, or by hand. What it vouches for was not agreed to here.
            Log.Write("folder rules: the rules came from somewhere else, so they wait to be looked at");
        }

        if (!make) return null;
        _key = RandomNumberGenerator.GetBytes(32);
        _seenKey = Convert.ToBase64String(ProtectedData.Protect(_key, null, DataProtectionScope.CurrentUser));
        _seen.Clear();
        return _key;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SavedRules))]
[JsonSerializable(typeof(FolderRule))]
internal sealed partial class RulesJson : JsonSerializerContext;
