// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.FolderRules;

internal enum EntryState
{
    /// <summary>Written down before it is done, so that after a power cut it is known what to look for.</summary>
    Planned,
    Done,
    NotDone,
    Undone,
}

/// <summary>One file in a run.</summary>
internal sealed record Entry
{
    public string From { get; init; } = "";

    /// <summary>Where it went. For the Recycle Bin, its place in there.</summary>
    public string To { get; init; } = "";

    /// <summary>The file's number on its drive, which stays the same when it is moved or renamed.</summary>
    public string File { get; init; } = "";

    public EntryState State { get; init; }
}

/// <summary>What one rule did at one moment.</summary>
internal sealed record Run
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid Rule { get; init; }
    public DateTime Utc { get; init; }
    public Deed Did { get; init; }

    /// <summary>Folders that were made for it, which go again with an undo if nothing else is in them.</summary>
    public IReadOnlyList<string> Made { get; init; } = [];

    public IReadOnlyList<Entry> Files { get; init; } = [];

    /// <summary>It was more than may be done without asking, and somebody was asked.</summary>
    public bool Asked { get; init; }

    [JsonIgnore]
    internal int Done => Files.Count(static f => f.State == EntryState.Done);
}

internal sealed class SavedHistory
{
    public List<Run>? Runs { get; set; }

    /// <summary>For each rule, the files it has dealt with. It leaves them alone from then on.</summary>
    public Dictionary<Guid, List<string>>? Handled { get; set; }
}

/// <summary>
/// What was done, in <c>folder-rules-history.json</c>, and what the undo goes by. A run is written
/// down before it begins, and if that cannot be written nothing is done.
///
/// Used from the thread that does the work and from the page, so everything here takes turns.
/// </summary>
internal sealed class History
{
    internal const int MostRuns = 200, MostEntries = 20_000, MostHandled = 20_000;
    internal static readonly TimeSpan Longest = TimeSpan.FromDays(90);

    private readonly Lock _turn = new();
    private readonly List<Run> _runs = [];
    private readonly Dictionary<Guid, List<string>> _order = [];
    private readonly Dictionary<Guid, HashSet<string>> _handled = [];

    internal static string FilePath => Path.Combine(Log.Directory, "folder-rules-history.json");

    /// <summary>It was there and could not be read. It is kept beside the new one.</summary>
    internal bool WasDamaged { get; private set; }

    internal static History Load()
    {
        var history = new History();
        if (!File.Exists(FilePath)) return history;

        try
        {
            var saved = JsonSerializer.Deserialize(File.ReadAllText(FilePath), HistoryJson.Default.SavedHistory);
            history._runs.AddRange((saved?.Runs ?? []).Where(static r => r is { Files: not null, Made: not null }).Select(static r => r with { Files = [.. r.Files.Where(static f => f is { From: not null, To: not null, File: not null })] }));
            foreach (var (rule, files) in saved?.Handled ?? [])
            {
                history._order[rule] = files ?? [];
                history._handled[rule] = [.. files ?? []];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write($"folder rules: the history could not be read ({ex.GetType().Name})");
            history._runs.Clear();
            history.WasDamaged = true;
            try { File.Copy(FilePath, FilePath + ".unreadable", overwrite: true); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
        }

        history.Settle();
        return history;
    }

    /// <summary>
    /// Islet was ended in the middle of a run. Each file is where it was or where it was going, and
    /// its number says which.
    /// </summary>
    private void Settle()
    {
        for (var i = 0; i < _runs.Count; i++)
        {
            if (!_runs[i].Files.Any(static f => f.State == EntryState.Planned)) continue;
            _runs[i] = _runs[i] with
            {
                Files = [.. _runs[i].Files.Select(static f => f.State != EntryState.Planned ? f : f with { State = f.To.Length > 0 && Disk.IdOf(f.To).ToString() == f.File ? EntryState.Done : EntryState.NotDone })],
            };
            foreach (var file in _runs[i].Files.Where(static f => f.State == EntryState.Done)) Note(_runs[i].Rule, file.File);
        }
    }

    internal IReadOnlyList<Run> Runs { get { lock (_turn) return [.. _runs]; } }

    internal Run? Find(Guid id) { lock (_turn) return _runs.Find(r => r.Id == id); }

    internal bool IsHandled(Guid rule, FileId file) { lock (_turn) return file.IsKnown && _handled.TryGetValue(rule, out var files) && files.Contains(file.ToString()); }

    /// <summary>From now on this rule leaves this file alone.</summary>
    internal void Handled(Guid rule, string file) { lock (_turn) Note(rule, file); }

    private void Note(Guid rule, string file)
    {
        if (file.Length == 0) return;
        if (!_handled.TryGetValue(rule, out var files))
        {
            files = _handled[rule] = [];
            _order[rule] = [];
        }

        if (!files.Add(file)) return;
        _order[rule].Add(file);
        if (_order[rule].Count <= MostHandled) return;
        files.Remove(_order[rule][0]);
        _order[rule].RemoveAt(0);
    }

    /// <summary>The rule is another one now, or gone. What it did can still be undone.</summary>
    internal void Forget(Guid rule)
    {
        lock (_turn)
        {
            _order.Remove(rule);
            if (_handled.Remove(rule)) Save();
        }
    }

    /// <summary>False when it could not be written down, and then the run must not go ahead.</summary>
    internal bool Put(Run run)
    {
        lock (_turn)
        {
            var at = _runs.FindIndex(r => r.Id == run.Id);
            if (at >= 0) _runs[at] = run;
            else _runs.Add(run);

            // The run that is being written is never what makes room.
            while (_runs.Count > 1 && _runs[0].Id != run.Id && (_runs.Count > MostRuns || _runs.Sum(static r => r.Files.Count) > MostEntries || run.Utc - _runs[0].Utc > Longest)) _runs.RemoveAt(0);
            return Save();
        }
    }

    /// <summary>Forgets what was done, not which files the rules leave alone.</summary>
    internal void Clear() { lock (_turn) { _runs.Clear(); Save(); } }

    internal bool Save()
    {
        lock (_turn)
        {
            try
            {
                AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(new SavedHistory { Runs = _runs, Handled = _order }, HistoryJson.Default.SavedHistory));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"folder rules: the history could not be saved ({ex.GetType().Name})");
                return false;
            }
        }
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SavedHistory))]
internal sealed partial class HistoryJson : JsonSerializerContext;
