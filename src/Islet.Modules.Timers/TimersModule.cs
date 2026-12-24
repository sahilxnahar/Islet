// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Timers;

/// <summary>
/// Countdown timers, a stopwatch and reminders.
///
/// With none of them set it holds one small object and no timer, and reads no file. With any
/// of them set it holds one Windows timer, for whichever comes next, and never looks at the
/// clock in between.
/// </summary>
public sealed partial class TimersModule : IModule, IWorkspaceModule, IConfigurableModule, IDisposable
{
    /// <summary>How long a repeating sound goes on for when nobody answers.</summary>
    internal static readonly TimeSpan RingsFor = TimeSpan.FromMinutes(1);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private TimersOptions? _options;
    private DueNotice? _notice;
    private OnIsland? _island;
    private DispatcherTimer? _hush;

    public string Id => "timers";

    public string Name => "Timers and reminders";

    public string Description => "Countdown timers, a stopwatch with laps, and reminders that say so when they are late.";

    /// <summary>On, because it does nothing until somebody sets something.</summary>
    public bool EnabledByDefault => true;

    /// <summary>A bell.</summary>
    public string Glyph => "\uEA8F";

    // ---- the outside world, replaced by the checks ----

    internal Func<IClock> OpenClock { get; init; } = static () => new WindowsClock();

    internal Func<IAlarm> OpenAlarm { get; init; } = static () => new ClockAlarm();

    internal IBell Bell { get; init; } = new WindowsBell();

    /// <summary>Runs something once the app has finished what it is doing.</summary>
    internal Action<Action>? Soon { get; init; }

    /// <summary>False in the checks, which put no window on anybody's screen.</summary>
    internal bool ShowsNotice { get; init; } = true;

    // ---- what the pages read ----

    /// <summary>Null while the module is off.</summary>
    internal TimerEngine? Engine { get; private set; }

    /// <summary>True when the saved reminders were damaged and could not be read.</summary>
    internal bool Lost { get; private set; }

    internal TimersOptions Options => _options ??= TimersOptions.Load();

    /// <summary>Anything a page shows may be different.</summary>
    internal event Action? Changed;

    // ---- the app ----

    public void Start()
    {
        if (Engine is not null) return;

        Engine = new TimerEngine(OpenClock(), OpenAlarm(), BookFile.Load(out var lost), BookFile.Save);
        Lost = lost;
        _island = new OnIsland(Engine);
        Engine.Changed += OnChanged;
        Engine.Rang += OnRang;
        AddShortcuts();

        // After the rest of Islet has started. Something that was missed can wait that long,
        // and a window now would hold up everything behind it.
        if (!Engine.Book.IsEmpty)
        {
            var engine = Engine;
            (Soon ?? Later)(engine.Look);
        }

        Changed?.Invoke();
    }

    public void Stop()
    {
        if (Engine is null) return;

        RemoveShortcuts();
        Hush();
        _notice?.Close();
        _notice = null;

        _island?.Leave();
        _island = null;

        // What was set stays on disk, and is caught up with when this is next switched on.
        Engine.Changed -= OnChanged;
        Engine.Rang -= OnRang;
        Engine.Dispose();
        Engine = null;
        Changed?.Invoke();
    }

    public void Dispose() => Stop();

    public object CreateWorkspaceView() => new TimersView(this);

    public object CreateSettingsView() => new TimersSettingsView(this);

    private void Later(Action action) => _dispatcher.BeginInvoke(DispatcherPriority.Background, action);

    // ---- something is due ----

    private void OnChanged()
    {
        var due = Engine?.Due ?? [];

        if (due.Count == 0)
        {
            Hush();
            _notice?.Close();
            _notice = null;
        }
        else if (_notice is not null)
        {
            _notice.Refresh(due);
        }

        _island?.Follow();
        Changed?.Invoke();
    }

    private void OnRang()
    {
        // Counts only, never what it says.
        Log.Write($"timers: {Engine!.Due.Count} due{(Engine.Due.Any(d => d.Late > TimeSpan.Zero) ? ", said late" : "")}");

        Ring();

        if (!ShowsNotice || _notice is not null) return;
        _notice = new DueNotice(this);
        _notice.Refresh(Engine.Due);
        _notice.Show();
    }

    private void Ring()
    {
        Hush();
        if (Options.Sound == SoundChoice.None) return;
        if (!Options.SoundWhenQuiet && Bell.IsQuiet) return;

        var again = Options.Sound == SoundChoice.Repeat;
        Bell.Ring(again);
        if (!again) return;

        // Somebody who is not there will not hear the second minute either.
        _hush = new DispatcherTimer(RingsFor, DispatcherPriority.Background, (_, _) => Hush(), _dispatcher);
    }

    private void Hush()
    {
        _hush?.Stop();
        _hush = null;
        Bell.Stop();
    }

    internal string DueLine(DueItem item) => Wording.Due(item, Engine!.Clock.UtcNow, Engine.Clock.Zone);

    /// <summary>The two buttons, the same on the notice and on the page.</summary>
    internal StackPanel Answers(DueItem item)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, Space.Md, 0, 0) };

        // "Stop" on a reminder that comes every day would sound like ending it for good.
        var done = item.IsReminder ? "Done" : "Stop";
        row.Children.Add(Look.Button(done, $"{done}: {item.Title}", () => Engine?.Answer(item.Id), primary: true));

        var snooze = $"Snooze for {Lengths.Say(Options.Snooze)}";
        row.Children.Add(Look.Button(snooze, $"{snooze}: {item.Title}", () => Engine?.Snooze(Options.Snooze, item.Id)));
        return row;
    }

    internal void AnswerAll() => Engine?.Answer([.. Engine.Due.Select(d => d.Id)]);

    internal void SnoozeAll() => Engine?.Snooze(Options.Snooze, [.. Engine.Due.Select(d => d.Id)]);
}
