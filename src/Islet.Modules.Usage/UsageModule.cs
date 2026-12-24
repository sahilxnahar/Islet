// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Usage;

/// <summary>
/// How long each program is in front, by day and by week.
///
/// Off until somebody switches it on, because it is a record of what they do. It writes down
/// the program and the time, never a window's title, a web address or a document, and none of
/// it leaves this computer or goes in the log, a backup or a problem report.
/// </summary>
public sealed partial class UsageModule : IModule, IWorkspaceModule, IConfigurableModule, IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private UsageOptions? _options;
    private Choices? _choices;
    private bool _choicesRead;
    private LimitNotice? _notice;
    private bool _started;

    public string Id => "usage";

    public string Name => "Time in apps";

    public string Description => "How long you spend in each app, by day and by week. Kept on this computer only.";

    public bool EnabledByDefault => false;

    /// <summary>A clock.</summary>
    public string Glyph => "\uE823";

    // ---- the outside world, replaced by the checks ----

    internal Func<IDesk> OpenDesk { get; init; } = static () => new WindowsDesk();

    /// <summary>False in the checks, which put no window on anybody's screen.</summary>
    internal bool ShowsNotice { get; init; } = true;

    internal Func<DateOnly> LocalToday { get; init; } = static () => DateOnly.FromDateTime(DateTime.Now);

    // ---- what the pages read ----

    /// <summary>Null while the module is off, and while the lists cannot be read.</summary>
    internal UsageEngine? Engine { get; private set; }

    internal bool IsOn => _started;

    internal UsageOptions Options => _options ??= UsageOptions.Load();

    /// <summary>Null when they are there and cannot be read. Then nothing is counted, because something may have been left out.</summary>
    internal Choices? Choices
    {
        get
        {
            if (!_choicesRead) _choices = UsageStore.LoadChoices();
            _choicesRead = true;
            return _choices;
        }
    }

    internal DateOnly Today => Engine?.Today ?? LocalToday();

    /// <summary>The pages have something different to show.</summary>
    internal event Action? Changed;

    internal event Action<ProgramId, TimeSpan>? LimitReached;

    /// <summary>Null when that day is there and cannot be opened just now.</summary>
    internal DayRecord? Day(DateOnly day) =>
        Engine is { } engine && day == engine.Today ? engine.Current()
        : UsageStore.TryLoad(day, out var record) ? record : null;

    // ---- the app ----

    public void Start()
    {
        if (_started) return;
        _started = true;
        AddShortcuts();
        Count();
        Changed?.Invoke();
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;
        RemoveShortcuts();
        CloseNotice();
        Engine?.Dispose();
        Engine = null;
        Changed?.Invoke();
    }

    public void Dispose() => Stop();

    public object CreateWorkspaceView() => new UsageView(this);

    public object CreateSettingsView() => new UsageSettingsView(this);

    private void Count()
    {
        // Read again: whatever had hold of it last time may have let go.
        if (_choices is null) _choicesRead = false;
        if (Choices is not { } choices) return;

        Engine = new UsageEngine(OpenDesk(), Options, choices);
        Engine.LimitReached += OnLimit;
    }

    private void OnLimit(ProgramId program, TimeSpan limit)
    {
        LimitReached?.Invoke(program, limit);
        if (!ShowsNotice) return;

        CloseNotice();
        _notice = new LimitNotice(program.Name, limit);
        _notice.Closed += (sender, _) =>
        {
            if (ReferenceEquals(sender, _notice)) _notice = null;
        };
        _notice.Show();
    }

    private void CloseNotice()
    {
        var notice = _notice;
        _notice = null;
        notice?.Close();
    }

    // ---- what the pages can do. Each works while the module is off ----

    internal void Pause(bool on)
    {
        if (Options.Paused == on) return;
        Options.Paused = on;
        Options.Save();
        Engine?.Pause(on);
        Changed?.Invoke();
    }

    /// <summary>Saves a choice and has it take effect now.</summary>
    internal void Apply(Action<UsageOptions> change)
    {
        // What has gone by, by the rules there were.
        Engine?.Look();
        change(Options);
        Options.Save();
        Engine?.Look();
        Changed?.Invoke();
    }

    /// <summary>From now on, and what is there already. False when some of it could not be deleted.</summary>
    internal bool LeaveOut(ProgramId program)
    {
        if (Choices is not { } choices) return false;
        choices.LeftOut[program.Key] = program.Name;
        choices.Limits.Remove(program.Key);

        // The list first. After a crash halfway it is better to have old time than new time.
        var saved = UsageStore.Save(choices);
        Engine?.Forget(program.Key);
        saved &= UsageStore.Remove(program.Key);
        Changed?.Invoke();
        return saved;
    }

    internal void CountAgain(string key)
    {
        if (Choices is not { } choices || !choices.LeftOut.Remove(key)) return;
        UsageStore.Save(choices);
        Engine?.Look();
        Changed?.Invoke();
    }

    /// <param name="key">The program's file name.</param>
    /// <param name="minutes">Null for no limit.</param>
    internal void Limit(string key, int? minutes)
    {
        if (Choices is not { } choices) return;
        if (minutes is { } some) choices.Limits[key] = some;
        else choices.Limits.Remove(key);
        UsageStore.Save(choices);
        Engine?.LimitChanged(key);
        Changed?.Invoke();
    }

    /// <summary>False when a file is still there.</summary>
    internal bool DeleteEverything()
    {
        CloseNotice();
        var all = UsageStore.DeleteDays();
        Engine?.ForgetEverything();
        Changed?.Invoke();
        return all;
    }

    /// <summary>For lists that cannot be read, once somebody has said so.</summary>
    internal void StartNewLists()
    {
        if (Choices is not null) return;
        _choices = new Choices();
        UsageStore.Save(_choices);
        if (_started && Engine is null) Count();
        Changed?.Invoke();
    }

    /// <summary>What a program calls itself, from the newest day that has it.</summary>
    internal string NameOf(string key)
    {
        if (Choices?.LeftOut.GetValueOrDefault(key) is { } left) return left;
        foreach (var day in UsageStore.Days().AsEnumerable().Reverse())
        {
            if (Day(day)?.Programs.GetValueOrDefault(key) is { } found) return found.Name;
        }

        return ProgramNames.Tidy(null, key);
    }

    /// <summary>
    /// A program from what somebody typed: its name as the list shows it, its file name with
    /// or without .exe, or its whole path. Null when it cannot be one.
    /// </summary>
    internal ProgramId? Find(string typed)
    {
        typed = typed.Trim();
        foreach (var day in UsageStore.Days().AsEnumerable().Reverse().Append(Today).Distinct())
        {
            foreach (var (known, entry) in Day(day)?.Programs ?? [])
            {
                if (entry.Name.Equals(typed, StringComparison.OrdinalIgnoreCase)) return new ProgramId(known, entry.Name);
            }
        }

        if (ProgramNames.KeyOf(typed) is not { } key) return null;
        if (!key.EndsWith(".exe", StringComparison.Ordinal)) key += ".exe";
        return new ProgramId(key, NameOf(key));
    }
}
