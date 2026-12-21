// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Core;

/// <summary>
/// One thing a person can put a shortcut on, as the shortcuts page shows it.
/// </summary>
/// <param name="Id">
/// A stable name — "palette.open". It goes in the saved file and in
/// <see cref="HotKeys"/>, so renaming one silently drops the user's binding.
/// </param>
/// <param name="Group">The heading it sits under, such as "Tools".</param>
/// <param name="Name">What the page calls it: "Open the command palette".</param>
/// <param name="Default">
/// What it has out of the box. An empty key means the action is listed with no
/// shortcut until someone gives it one, which is right for most of them —
/// claiming a dozen combinations on first run would be rude.
/// </param>
public sealed record ShortcutAction(string Id, string Group, string Name, HotKey Default);

/// <summary>How one action stands right now, for the page to draw.</summary>
public sealed record ShortcutBinding(
    ShortcutAction Action,
    HotKey Current,
    bool IsDefault,
    HotKeyOutcome Outcome,
    string Message)
{
    /// <summary>True when the action has a shortcut and Windows gave it to us.</summary>
    public bool IsLive => !Current.IsEmpty && Outcome == HotKeyOutcome.Registered;

    /// <summary>
    /// True when a shortcut is wanted but did not take — nearly always another
    /// program holding it. The page says so rather than leaving a dead key.
    /// </summary>
    public bool IsBroken => !Current.IsEmpty && Outcome != HotKeyOutcome.Registered;
}

/// <summary>
/// Every shortcut in Islet, in one place.
///
/// Before this existed each module did its own thing: the palette used
/// <see cref="HotKeys"/>, snapping had a <c>ShortcutHost</c>, the clipboard called
/// <c>RegisterHotKey</c> itself and tray tidy had a class of its own also called
/// HotKey. Five mechanisms meant there was nowhere to show someone what Islet had
/// taken, and no way to change any of it.
///
/// This does not replace <see cref="HotKeys"/> — that still owns the thread and
/// talks to Windows. This is the catalogue on top: what can be bound, what it is
/// called, what it is bound to now, and what happened when we asked for it.
///
/// Only differences from the defaults are saved. A later version can change a
/// default and everyone who never touched it gets the new one, while anyone who
/// did keeps their choice.
/// </summary>
public sealed class ShortcutRegistry
{
    private static readonly Lock SharedGate = new();
    private static ShortcutRegistry? _shared;

    public static ShortcutRegistry Shared
    {
        get { lock (SharedGate) return _shared ??= new ShortcutRegistry(); }
    }

    private sealed record Entry(ShortcutAction Action, Action Run)
    {
        public HotKey Current { get; set; }
        public HotKeyOutcome Outcome { get; set; }
        public string Message { get; set; } = "";
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly Lock _gate = new();
    private ShortcutStore _store = ShortcutStore.Load();

    /// <summary>Raised after anything is bound, rebound or reset.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Adds an action and binds it. Call it once per action while the module
    /// starts; calling it again for the same id replaces the handler, which is what
    /// a module that stops and starts again wants.
    /// </summary>
    public void Add(ShortcutAction action, Action run)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(run);

        lock (_gate)
        {
            if (!_entries.ContainsKey(action.Id)) _order.Add(action.Id);
            _entries[action.Id] = new Entry(action, run);
        }

        Apply(action.Id, Wanted(action), save: false);
    }

    /// <summary>Takes an action out — a module stopping gives its shortcut back.</summary>
    public void Remove(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        lock (_gate)
        {
            if (!_entries.Remove(id)) return;
            _order.Remove(id);
        }

        HotKeys.Shared.Unregister(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Everything bindable, in the order the modules added it.</summary>
    public IReadOnlyList<ShortcutBinding> Bindings
    {
        get
        {
            lock (_gate)
            {
                var list = new List<ShortcutBinding>(_order.Count);
                foreach (var id in _order)
                {
                    if (!_entries.TryGetValue(id, out var entry)) continue;
                    list.Add(new ShortcutBinding(
                        entry.Action,
                        entry.Current,
                        entry.Current == entry.Action.Default,
                        entry.Outcome,
                        entry.Message));
                }

                return list;
            }
        }
    }

    /// <summary>
    /// Gives an action a different shortcut and remembers it. An empty key clears
    /// the binding, which is a legitimate choice: not every action wants one.
    /// </summary>
    public HotKeyResult Rebind(string id, HotKey key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Apply(id, key, save: true);
    }

    /// <summary>Puts an action back to the shortcut it shipped with.</summary>
    public HotKeyResult ResetToDefault(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        ShortcutAction? action;
        lock (_gate) action = _entries.TryGetValue(id, out var entry) ? entry.Action : null;
        if (action is null) return new HotKeyResult(HotKeyOutcome.Refused, default, "No such action.");

        lock (_gate) _store.Overrides.Remove(id);
        _store.Save();
        return Apply(id, action.Default, save: false);
    }

    /// <summary>
    /// The action already holding <paramref name="key"/>, if any. The page asks
    /// before it rebinds, so it can say which action it would be taking it from
    /// rather than letting the attempt fail with a vaguer message.
    /// </summary>
    public ShortcutAction? WhoHolds(HotKey key, string exceptId)
    {
        if (key.IsEmpty) return null;

        lock (_gate)
        {
            foreach (var id in _order)
            {
                if (string.Equals(id, exceptId, StringComparison.Ordinal)) continue;
                if (_entries.TryGetValue(id, out var entry) && entry.Current == key) return entry.Action;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------

    /// <summary>What a given action should be bound to: the override, or the default.</summary>
    private HotKey Wanted(ShortcutAction action)
    {
        lock (_gate)
        {
            if (!_store.Overrides.TryGetValue(action.Id, out var text)) return action.Default;

            // An empty string is "the user cleared this", which is different from
            // "the user never touched it" and must not fall back to the default.
            if (string.IsNullOrWhiteSpace(text)) return default;
            return HotKey.ParseOr(text, action.Default);
        }
    }

    private HotKeyResult Apply(string id, HotKey key, bool save)
    {
        Entry? entry;
        lock (_gate)
        {
            if (!_entries.TryGetValue(id, out entry))
                return new HotKeyResult(HotKeyOutcome.Refused, key, "No such action.");
        }

        HotKeys.Shared.Unregister(id);

        HotKeyResult result;
        if (key.IsEmpty)
        {
            result = new HotKeyResult(HotKeyOutcome.Registered, key, "No shortcut.");
        }
        else
        {
            result = HotKeys.Shared.Register(id, key, entry.Run);

            // Registration succeeding says only that nobody else had asked
            // Windows for this combination — not that it was unused. An editor
            // reads its own keys and never registers them, so Islet wins and the
            // editor silently stops seeing the keystroke. Worth a line in the log,
            // because the symptom surfaces much later and in another program.
            if (result.Outcome == HotKeyOutcome.Registered)
            {
                var shadowed = ShadowedShortcuts.Describe(key);
                if (shadowed is not null)
                    Log.Write($"shortcut {key} for '{id}' takes a key used for {shadowed}");
            }
        }

        lock (_gate)
        {
            entry.Current = key;
            entry.Outcome = result.Outcome;
            entry.Message = result.Message;

            if (save)
            {
                if (key == entry.Action.Default) _store.Overrides.Remove(id);
                else _store.Overrides[id] = key.ToString();
            }
        }

        if (save) _store.Save();
        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    /// <summary>Re-reads the file. For tests, and for a settings import.</summary>
    public void Reload()
    {
        lock (_gate) _store = ShortcutStore.Load();

        List<string> ids;
        lock (_gate) ids = [.. _order];

        foreach (var id in ids)
        {
            ShortcutAction? action;
            lock (_gate) action = _entries.TryGetValue(id, out var entry) ? entry.Action : null;
            if (action is not null) Apply(id, Wanted(action), save: false);
        }
    }
}

/// <summary>
/// The saved overrides. Deliberately its own file rather than a field on
/// <see cref="Settings"/>: shortcuts are a list that grows with every new action,
/// and keeping them apart means a person can hand the file to someone else, or
/// delete it to start over, without losing the rest of their preferences.
/// </summary>
internal sealed class ShortcutStore
{
    /// <summary>Action id to shortcut text. Only what differs from the default.</summary>
    public Dictionary<string, string> Overrides { get; set; } = new(StringComparer.Ordinal);

    private static string FilePath => Path.Combine(Log.Directory, "shortcuts.json");

    public static ShortcutStore Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new ShortcutStore();

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize(json, ShortcutJson.Default.ShortcutStore) ?? new ShortcutStore();
        }
        catch (Exception ex)
        {
            Log.Write($"Could not read shortcuts, using defaults: {ex.Message}");
            return new ShortcutStore();
        }
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Log.Directory);

            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, ShortcutJson.Default.ShortcutStore));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"Could not save shortcuts: {ex.Message}");
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ShortcutStore))]
internal sealed partial class ShortcutJson : JsonSerializerContext;
