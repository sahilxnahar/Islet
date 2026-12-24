// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Automations;

/// <summary>What is in <c>automations.json</c>.</summary>
internal sealed class SavedRules
{
    /// <summary>Each one on its own, so that one that cannot be read does not take the others with it.</summary>
    public List<JsonElement>? Rules { get; set; }

    /// <summary>Marks of what was allowed on this PC. Left out of a backup.</summary>
    public List<string>? Seen { get; set; }

    /// <summary>What the marks are made with, encrypted by Windows. Left out of a backup.</summary>
    public string? SeenKey { get; set; }
}

/// <summary>
/// The rules, in <c>automations.json</c>.
///
/// It also remembers which files and programs somebody has allowed on this PC. A rule written
/// here has been. One that came in a backup, or was changed in the file by something else, has
/// not, and does nothing until it is. The memory is a keyed hash of what a rule opens, and the
/// key can only be read by this Windows account on this computer, so no file can arrive
/// already allowed. The same way as the sets in the Layouts module.
/// </summary>
internal sealed class RuleStore
{
    private readonly List<Rule> _rules = [];
    private List<string> _seen = [];
    private string _seenKey = "";
    private byte[]? _key;

    /// <summary>The file is there and nothing here has read it, so it is moved aside before it is written over.</summary>
    private bool _unread;

    internal static string FilePath => Path.Combine(Log.Directory, "automations.json");

    /// <summary>Where a file that could not be read is kept.</summary>
    private static string Aside => FilePath + ".unreadable";

    internal IReadOnlyList<Rule> Rules => _rules;

    /// <summary>What went wrong with the file, for the page to say, or null.</summary>
    internal string? Trouble { get; private set; }

    internal bool SaveFailed { get; private set; }

    internal static RuleStore Load()
    {
        var store = new RuleStore();

        // Most of the time there is nothing, and then nothing here loads the JSON reader.
        if (!File.Exists(FilePath)) return store;

        string text;
        try
        {
            text = File.ReadAllText(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"automations: the rules could not be read ({ex.GetType().Name})");
            store._unread = true;
            store.Trouble = "Windows would not let Islet read the saved rules, so none are running. They are still in automations.json. " +
                            "If you add a rule now, that file is kept as automations.json.unreadable.";
            return store;
        }

        if (store.Fill(text, out var lost))
        {
            if (lost == 0) return store;

            KeepAside(move: false);
            store.Trouble = $"{(lost == 1 ? "One saved rule" : $"{lost} saved rules")} could not be read and {(lost == 1 ? "is" : "are")} not in this list. " +
                            "A copy of the file is kept as automations.json.unreadable.";
            return store;
        }

        store.Trouble = "The saved rules were damaged. The file is kept as automations.json.unreadable, and there are no rules here now.";
        store.UsePrevious();
        KeepAside(move: true);
        return store;
    }

    /// <summary>
    /// The copy AtomicFile leaves beside the file. One change out of date is far better than
    /// every rule gone, but that change may have been switching a rule off. So they are all off.
    /// </summary>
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

        for (var i = 0; i < _rules.Count; i++) _rules[i] = _rules[i] with { On = false };
        Log.Write("automations: used the previous copy of the rules, switched off");
        Trouble = "The saved rules were damaged, and the file is kept as automations.json.unreadable. These are from the copy before it. " +
                  "They are all switched off, because the last change to them is lost: look through them and switch on the ones you want.";
    }

    /// <summary>False when none of it makes sense.</summary>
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
            Log.Write("automations: the rules are damaged");
            return false;
        }

        if (saved is null) return false;

        var ids = new HashSet<Guid>();
        foreach (var element in saved.Rules ?? [])
        {
            Rule? rule = null;
            try
            {
                rule = element.Deserialize(RulesJson.Default.Rule)?.Tidied();
            }
            catch (JsonException)
            {
                // From a newer Islet, or changed by hand. Counted below.
            }

            if (rule is null || rule.Missing() is not null || _rules.Count == Rule.MostRules)
            {
                lost++;
                continue;
            }

            if (!ids.Add(rule.Id)) rule = rule with { Id = Guid.NewGuid() };
            ids.Add(rule.Id);
            _rules.Add(rule);
        }

        if (lost > 0) Log.Write($"automations: some of the saved rules could not be read, {lost} of them");
        _seen = [.. (saved.Seen ?? []).Where(s => s is not null)];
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
            Log.Write($"automations: the damaged rules could not be set aside ({ex.GetType().Name})");
        }
    }

    internal bool Save()
    {
        try
        {
            if (_unread && File.Exists(FilePath)) File.Move(FilePath, Aside, overwrite: true);
            _unread = false;

            var saved = new SavedRules
            {
                Rules = [.. _rules.Select(r => JsonSerializer.SerializeToElement(r, RulesJson.Default.Rule))],
                Seen = _seen,
                SeenKey = _seenKey,
            };
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(saved, RulesJson.Default.SavedRules));
            SaveFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"automations: the rules could not be saved ({ex.GetType().Name})");
            SaveFailed = true;
        }

        return !SaveFailed;
    }

    internal Rule? Find(Guid id) => _rules.Find(r => r.Id == id);

    /// <summary>In the place of the one with the same id, or at the end.</summary>
    internal void Put(Rule rule)
    {
        var at = _rules.FindIndex(r => r.Id == rule.Id);
        if (at >= 0) _rules[at] = rule;
        else if (_rules.Count < Rule.MostRules) _rules.Add(rule);
        Save();
    }

    internal void Remove(Guid id)
    {
        if (_rules.RemoveAll(r => r.Id == id) > 0) Save();
    }

    // ---- what was allowed on this PC ----

    /// <summary>Opens something, or switches a camera or a microphone on.</summary>
    internal static bool NeedsAllowing(Rule rule) => rule.Do.Any(Matters);

    private static bool Matters(Step step) =>
        step.Do == StepKind.Open || (step.Do == StepKind.Command && KnownCommands.WatchesOrListens(step.Command));

    internal bool IsAllowed(Rule rule) =>
        !NeedsAllowing(rule) || (Key(make: false) is { } key && _seen.Contains(MarkOf(rule, key)));

    /// <summary>
    /// Somebody has just written this rule, or was shown what it does and said yes. Not saved
    /// here: what follows always is.
    /// </summary>
    internal void Allow(Rule rule)
    {
        if (!NeedsAllowing(rule)) return;

        var key = Key(make: true)!;
        var mark = MarkOf(rule, key);
        if (!_seen.Contains(mark)) _seen.Add(mark);

        // Only for rules there are, or every version of every rule would leave one behind.
        var marks = _rules.Where(NeedsAllowing).Select(r => MarkOf(r, key)).Append(mark).ToHashSet(StringComparer.Ordinal);
        _seen.RemoveAll(m => !marks.Contains(m));
    }

    /// <summary>Over what is opened and in which order, and nothing else: another name or another time opens nothing new.</summary>
    private static string MarkOf(Rule rule, byte[] key)
    {
        var text = new StringBuilder();
        foreach (var what in rule.Do.Where(Matters).Select(s => s.Do == StepKind.Open ? "o" + s.Path : "c" + s.Command))
            text.Append(what.Length).Append(':').Append(what);

        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text.ToString())));
    }

    private byte[]? Key(bool make)
    {
        if (_key is not null) return _key;

        try
        {
            if (_seenKey.Length > 0)
                return _key = ProtectedData.Unprotect(Convert.FromBase64String(_seenKey), null, DataProtectionScope.CurrentUser);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Made by another account, or by hand. What it vouches for was not allowed here.
            Log.Write("automations: the rules came from somewhere else, so those that open something wait to be allowed");
        }

        if (!make) return null;

        _key = RandomNumberGenerator.GetBytes(32);
        _seenKey = Convert.ToBase64String(ProtectedData.Protect(_key, null, DataProtectionScope.CurrentUser));
        _seen.Clear();
        return _key;
    }
}

/// <summary>How a rule last went.</summary>
internal sealed record LastRun
{
    /// <summary>When something last happened, or null if it was only ever stopped.</summary>
    public DateTime? Utc { get; init; }

    /// <summary>In words made here. Never what a command said, which can have somebody's own words in it.</summary>
    public string What { get; init; } = "";

    public bool Failed { get; init; }

    /// <summary>Why it was stopped for going off too often, or empty.</summary>
    public string Stopped { get; init; } = "";
}

/// <summary>
/// When each rule last ran, in <c>automations-runs.json</c>. Not with the rules, because it is a
/// record of what was done on this PC, which has no place in a backup.
/// </summary>
internal sealed class RunLog
{
    private readonly Dictionary<Guid, LastRun> _runs;

    private RunLog(Dictionary<Guid, LastRun> runs) => _runs = runs;

    internal static string FilePath => Path.Combine(Log.Directory, "automations-runs.json");

    internal static RunLog Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize(File.ReadAllText(FilePath), RulesJson.Default.DictionaryGuidLastRun) is { } runs)
            {
                return new RunLog(runs.Where(r => r.Value is not null).ToDictionary(
                    r => r.Key, r => r.Value with { What = r.Value.What ?? "", Stopped = r.Value.Stopped ?? "" }));
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Nobody wrote any of it, so there is nothing to keep.
            Log.Write($"automations: when the rules last ran could not be read ({ex.GetType().Name})");
        }

        return new RunLog([]);
    }

    internal LastRun? Of(Guid rule) => _runs.GetValueOrDefault(rule);

    internal void Put(Guid rule, LastRun run)
    {
        _runs[rule] = run;
        Save();
    }

    internal void Forget(Guid rule)
    {
        if (_runs.Remove(rule)) Save();
    }

    private void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(_runs, RulesJson.Default.DictionaryGuidLastRun));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"automations: when the rules last ran could not be saved ({ex.GetType().Name})");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SavedRules))]
[JsonSerializable(typeof(Rule))]
[JsonSerializable(typeof(Dictionary<Guid, LastRun>))]
internal sealed partial class RulesJson : JsonSerializerContext;
