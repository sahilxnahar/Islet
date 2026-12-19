// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;
using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>
/// The list of replacements plus the lookup structures the matcher needs.
///
/// Persisted as CSV, so the stored file and the exchange format are the same thing:
/// the user can open %APPDATA%\Islet\replacements.csv in a spreadsheet and the app
/// will read back what they saved.
/// </summary>
public sealed class ReplacementStore
{
    private readonly List<Replacement> _items = [];

    /// <summary>
    /// Trigger to every replacement that matches it ignoring case. An
    /// ordinal-ignore-case dictionary rather than a hand-folded key: folding a
    /// string by hand is where "I" in a Turkish locale, and the German sharp s,
    /// go wrong.
    /// </summary>
    private readonly Dictionary<string, List<Replacement>> _byTrigger = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The same index, restricted to entries that fire without waiting for a
    /// boundary key. Kept apart because it is consulted on every single keystroke,
    /// and the overwhelmingly common case is that it is empty.
    /// </summary>
    private readonly Dictionary<string, List<Replacement>> _instantByTrigger = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Span views of the two indexes. The matcher looks a trigger up on every space
    /// the user types; without these it has to cut a string out of the keystroke
    /// buffer first, and that allocation lands on the thread that owns the keyboard
    /// hook. The structs stay valid because the dictionaries are cleared and
    /// refilled, never replaced.
    /// </summary>
    private Dictionary<string, List<Replacement>>.AlternateLookup<ReadOnlySpan<char>> _byTriggerSpan;
    private Dictionary<string, List<Replacement>>.AlternateLookup<ReadOnlySpan<char>> _instantByTriggerSpan;

    public ReplacementStore()
    {
        _byTriggerSpan = _byTrigger.GetAlternateLookup<ReadOnlySpan<char>>();
        _instantByTriggerSpan = _instantByTrigger.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public event EventHandler? Changed;

    /// <summary>
    /// This module's own list. Never the standalone app's file under
    /// %APPDATA%\TextReplacements: that app may still be running and still owns it.
    ///
    /// ISLET_TEXTREPLACE_LIST points this somewhere else, and exists for one
    /// reason: the live harness starts a real module, so without it the harness
    /// drives the user's own list. That is not just a test that cannot pass — a
    /// test trigger that happens to collide with a real one (addr, say) would type
    /// the user's home address into Notepad and copy it into a results file. The
    /// shipped app never sets this.
    /// </summary>
    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("ISLET_TEXTREPLACE_LIST") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Log.Directory, "replacements.csv");

    public IReadOnlyList<Replacement> Items => _items;

    public int Count => _items.Count;

    /// <summary>Longest trigger, in characters. Bounds how far back the matcher looks.</summary>
    public int MaxTriggerLength { get; private set; }

    public void Load()
    {
        _items.Clear();

        try
        {
            if (File.Exists(DefaultPath))
            {
                var loaded = CsvFile.ReadFile(DefaultPath, out var skipped);
                _items.AddRange(loaded);
                if (skipped > 0) Log.Write($"text-replace: skipped {skipped} malformed row(s) on load");
            }
        }
        catch (Exception ex)
        {
            Log.Write($"text-replace: could not read the list: {ex.Message}");
        }

        Reindex();
    }

    public void Save()
    {
        Directory.CreateDirectory(Log.Directory);
        AtomicFile.WriteAllText(DefaultPath, CsvFile.Write(_items));
    }

    public void SetAll(IEnumerable<Replacement> items)
    {
        _items.Clear();
        _items.AddRange(items);
        Reindex();
    }

    public void Add(Replacement item)
    {
        _items.Add(item);
        Reindex();
    }

    /// <summary>Swaps one entry for another, in place, keeping the list order.</summary>
    public void Replace(Replacement existing, Replacement updated)
    {
        var index = IndexOfSame(existing);
        if (index < 0) return;

        _items[index] = updated;
        Reindex();
    }

    public void Remove(Replacement item)
    {
        var index = IndexOfSame(item);
        if (index < 0) return;

        _items.RemoveAt(index);
        Reindex();
    }

    /// <summary>
    /// Merges imported rows. The counts come back so the UI can say what actually
    /// happened rather than "done".
    /// </summary>
    public void Merge(IEnumerable<Replacement> incoming, bool overwriteExisting,
                      out int added, out int updated, out int unchanged)
    {
        ArgumentNullException.ThrowIfNull(incoming);

        added = 0;
        updated = 0;
        unchanged = 0;

        foreach (var item in incoming)
        {
            var index = _items.FindIndex(e => string.Equals(e.Trigger, item.Trigger, StringComparison.Ordinal));

            if (index < 0)
            {
                _items.Add(item);
                added++;
            }
            else if (_items[index] == item)
            {
                unchanged++;
            }
            else if (overwriteExisting)
            {
                _items[index] = item;
                updated++;
            }
            else
            {
                unchanged++;
            }
        }

        Reindex();
    }

    public bool TriggerExists(string trigger, Replacement? ignoring)
    {
        foreach (var item in _items)
        {
            if (ignoring is not null && ReferenceEquals(item, ignoring)) continue;
            if (string.Equals(item.Trigger, trigger, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>
    /// Triggers differing only by case. Worth warning about: in SmartCase mode one
    /// of them shadows the other's casing behaviour.
    /// </summary>
    public List<string> FindCaseCollisions()
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var collisions = new List<string>();

        foreach (var item in _items)
        {
            if (seen.TryGetValue(item.Trigger, out var first))
            {
                if (!string.Equals(first, item.Trigger, StringComparison.Ordinal))
                    collisions.Add($"{first} / {item.Trigger}");
            }
            else
            {
                seen[item.Trigger] = item.Trigger;
            }
        }

        return collisions;
    }
    /// <summary>
    /// Longest enabled trigger that fires without a boundary key. Zero when there
    /// are none, which lets the matcher skip the per-keystroke check entirely.
    /// </summary>
    public int MaxInstantTriggerLength { get; private set; }

    /// <summary>
    /// Which trigger lengths exist, indexed by length. The matcher walks candidate
    /// lengths from the longest trigger downwards; without this it hashes a slice
    /// of the buffer for lengths no trigger has, which on a list holding one long
    /// phrase is most of them.
    /// </summary>
    private bool[] _lengthsInUse = [];
    private bool[] _instantLengthsInUse = [];

    /// <summary>Whether any enabled word-boundary trigger is exactly this long.</summary>
    public bool HasTriggerOfLength(int length) =>
        (uint)length < (uint)_lengthsInUse.Length && _lengthsInUse[length];

    /// <summary>Whether any enabled instant-mode trigger is exactly this long.</summary>
    public bool HasInstantTriggerOfLength(int length) =>
        (uint)length < (uint)_instantLengthsInUse.Length && _instantLengthsInUse[length];

    public Replacement? Lookup(string typedTrigger, CaseMode mode) =>
        Lookup(typedTrigger.AsSpan(), mode);

    /// <summary>
    /// Candidates for a typed trigger. An exact-case match wins, so a list holding
    /// both "INR" and "inr" behaves predictably.
    ///
    /// Takes a span: this runs on every boundary character the user types, and the
    /// caller has the keystroke buffer as a char array, not a string.
    /// </summary>
    public Replacement? Lookup(ReadOnlySpan<char> typedTrigger, CaseMode mode)
    {
        if (typedTrigger.IsEmpty) return null;
        if (!_byTriggerSpan.TryGetValue(typedTrigger, out var bucket)) return null;

        foreach (var item in bucket)
        {
            if (typedTrigger.Equals(item.Trigger, StringComparison.Ordinal)) return item;
        }

        if (mode == CaseMode.ExactOnly) return null;
        return bucket.Count > 0 ? bucket[0] : null;
    }

    public Replacement? LookupInstant(string typedTrigger, CaseMode mode, bool atWordStart) =>
        LookupInstant(typedTrigger.AsSpan(), mode, atWordStart);

    /// <summary>
    /// An instant-mode candidate for what has just been typed.
    /// <paramref name="atWordStart"/> says whether the candidate begins at a word
    /// boundary; an Immediate entry needs that, an Anywhere entry does not.
    /// </summary>
    public Replacement? LookupInstant(ReadOnlySpan<char> typedTrigger, CaseMode mode, bool atWordStart)
    {
        if (typedTrigger.IsEmpty) return null;
        if (!_instantByTriggerSpan.TryGetValue(typedTrigger, out var bucket)) return null;

        Replacement? loose = null;

        foreach (var item in bucket)
        {
            if (item.Mode == TriggerMode.Immediate && !atWordStart) continue;

            if (typedTrigger.Equals(item.Trigger, StringComparison.Ordinal)) return item;
            loose ??= item;
        }

        if (mode == CaseMode.ExactOnly) return null;
        return loose;
    }

    public bool HasLongerTriggerStartingWith(string prefix) =>
        HasLongerTriggerStartingWith(prefix.AsSpan());

    /// <summary>
    /// Whether some enabled trigger is strictly longer than <paramref name="prefix"/>
    /// and starts with it.
    ///
    /// This is what lets "ty so much" exist alongside "ty". Without it the short
    /// trigger fires at the first space and the long one is unreachable, because by
    /// the time the user finishes typing it the text has already been replaced.
    /// </summary>
    public bool HasLongerTriggerStartingWith(ReadOnlySpan<char> prefix)
    {
        if (prefix.IsEmpty) return false;

        foreach (var item in _items)
        {
            if (!item.Enabled) continue;
            if (item.Trigger.Length <= prefix.Length) continue;
            if (item.Trigger.AsSpan(0, prefix.Length).Equals(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Pairs where one trigger is a prefix of another, as "short / long". The editor
    /// shows these: whichever way the deferral setting is set, one of the two
    /// behaves in a way its author probably did not picture.
    /// </summary>
    public List<string> FindPrefixShadows()
    {
        var shadows = new List<string>();

        foreach (var shorter in _items)
        {
            if (!shorter.Enabled || shorter.Trigger.Length == 0) continue;

            foreach (var longer in _items)
            {
                if (!longer.Enabled) continue;
                if (longer.Trigger.Length <= shorter.Trigger.Length) continue;
                if (!longer.Trigger.StartsWith(shorter.Trigger, StringComparison.OrdinalIgnoreCase)) continue;

                // Only a boundary inside the longer trigger makes this a trap: with
                // "tyso" the short "ty" never completes, so nothing is shadowed.
                var next = longer.Trigger[shorter.Trigger.Length];
                if (!ExpansionEngine.IsBoundaryChar(next)) continue;

                shadows.Add($"{shorter.Trigger} / {longer.Trigger}");
            }
        }

        return shadows;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Identity, not value equality. Two rows can hold the same trigger and text —
    /// a record would call those equal and the wrong one would be removed.
    /// </summary>
    private int IndexOfSame(Replacement item)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (ReferenceEquals(_items[i], item)) return i;
        }

        return -1;
    }

    private void Reindex()
    {
        _byTrigger.Clear();
        _instantByTrigger.Clear();
        MaxTriggerLength = 0;
        MaxInstantTriggerLength = 0;

        var longest = 0;
        foreach (var item in _items)
        {
            if (item.Enabled && item.Trigger.Length > longest) longest = item.Trigger.Length;
        }

        _lengthsInUse = new bool[longest + 1];
        _instantLengthsInUse = new bool[longest + 1];

        foreach (var item in _items)
        {
            if (item.Trigger.Length == 0) continue;

            // A disabled entry stays in the list and out of every index, so it
            // cannot fire and cannot shadow anything while it is off.
            if (!item.Enabled) continue;

            var index = item.Mode == TriggerMode.WordBoundary ? _byTrigger : _instantByTrigger;

            if (item.Mode == TriggerMode.WordBoundary)
            {
                if (item.Trigger.Length > MaxTriggerLength) MaxTriggerLength = item.Trigger.Length;
                _lengthsInUse[item.Trigger.Length] = true;
            }
            else
            {
                if (item.Trigger.Length > MaxInstantTriggerLength)
                    MaxInstantTriggerLength = item.Trigger.Length;

                _instantLengthsInUse[item.Trigger.Length] = true;
            }

            if (!index.TryGetValue(item.Trigger, out var bucket))
            {
                bucket = [];
                index[item.Trigger] = bucket;
            }

            bucket.Add(item);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Write to a temporary file and then replace, so a crash part-way through a save
/// cannot leave a truncated list behind.
/// </summary>
internal static class AtomicFile
{
    public static void WriteAllText(string path, string contents)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var temporary = path + ".tmp";

        // UTF-8 with a BOM: Excel then opens an exported CSV in the right encoding,
        // which matters because expansions contain Devanagari and emoji.
        File.WriteAllText(temporary, contents, new UTF8Encoding(true));

        if (File.Exists(path))
        {
            var backup = path + ".bak";

            try
            {
                File.Replace(temporary, path, backup, ignoreMetadataErrors: true);
                return;
            }
            catch (IOException)
            {
                // Fall through to the non-atomic path below.
            }
            catch (PlatformNotSupportedException)
            {
            }

            try { File.Copy(path, backup, overwrite: true); }
            catch (IOException) { }

            File.Delete(path);
        }

        File.Move(temporary, path);
    }
}
