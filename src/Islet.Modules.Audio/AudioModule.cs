// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;
using Islet.Core.Audio;

namespace Islet.Modules.Audio;

/// <summary>
/// Four things Windows either will not do or hides.
///
/// <list type="number">
/// <item><description><b>Mute every microphone at once.</b> The mute key, the
/// Sound flyout and Win+Alt+K all act on the default capture device alone. On a
/// call with the laptop open and a headset plugged in, the laptop's array stays
/// live and pointed at the room. <see cref="MicMuter"/>.</description></item>
///
/// <item><description><b>Say so while muted.</b> An always-on-top badge, because
/// the alternative is talking for a minute into a dead microphone and finding
/// out from somebody else. <see cref="MutedBadge"/>.</description></item>
///
/// <item><description><b>Follow an output priority list.</b> Rank the
/// headphones above the monitor above the speakers and Islet moves to the best
/// one that is actually plugged in. Windows has a default device and no idea
/// what you would prefer instead. <see cref="OutputPolicy"/>.</description></item>
///
/// <item><description><b>Duck on unplug.</b> Pull the headphones out at three in
/// the morning and the speakers do not wake the house.
/// <see cref="DuckPlan"/>, which explains why it arms rather than
/// reacts.</description></item>
/// </list>
///
/// <para><b>Off by default.</b> It takes a hotkey and it changes which device
/// the machine plays through. Neither is something to do to somebody who has
/// just installed the suite.</para>
/// </summary>
public sealed partial class AudioModule : IModule, IConfigurableModule, IDisposable
{
    internal const string MuteShortcutId = "audio.muteMics";

    private readonly Lock _gate = new();

    private AudioOptions _options = new();
    private AudioDeviceWatcher? _watcher;
    private MutedBadge? _badge;
    private Dispatcher? _dispatcher;
    private bool _running;

    /// <summary>What outputs were here last time we looked, to spot arrivals and departures.</summary>
    private List<string> _lastPresent = [];

    /// <summary>What the default was last time, to tell a choice from an inheritance.</summary>
    private string? _lastDefault;

    /// <summary>The device the user picked by hand, while it is still here.</summary>
    private string? _userChoice;

    /// <summary>The last device we asked Windows for, so we do not mistake it for a user's choice.</summary>
    private string? _weAskedFor;

    /// <summary>Levels recorded before the duck lowered them.</summary>
    private Dictionary<string, float> _ducked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the microphones are muted as far as we know.</summary>
    private bool _muted;

    public string Id => "audio";

    public string Name => "Sound devices";

    public string Description =>
        "Mute every microphone with one shortcut, switch to your preferred speakers when they " +
        "appear, and keep an unplug from being loud.";

    /// <summary>
    /// Off until asked for. It claims a shortcut and it changes the machine's
    /// output device — a first run must do neither.
    /// </summary>
    public bool EnabledByDefault => false;

    internal AudioOptions Options => _options;

    /// <summary>True while Islet believes every microphone is muted.</summary>
    public bool MicrophonesMuted
    {
        get { lock (_gate) return _muted; }
    }

    /// <summary>What the last automatic decision was, for the settings page.</summary>
    internal string LastDecision { get; private set; } = "Nothing has happened yet.";

    /// <summary>
    /// How long the last device change took to reach us, in milliseconds, or
    /// null if none has. The duck's honesty depends on this being measured
    /// rather than assumed; see <see cref="DuckPlan"/>.
    /// </summary>
    internal double? LastNoticeMs { get; private set; }

    public void Start()
    {
        if (_running) return;
        _running = true;

        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _options = AudioOptions.Load();

        ShortcutRegistry.Shared.Add(
            new ShortcutAction(
                MuteShortcutId,
                "Tools",
                "Mute every microphone",

                // Bound to nothing. Every combination worth having is taken by
                // something on somebody's machine, and a module that claims one on
                // first run is a module that breaks a program the user already
                // relies on. The shortcuts page is where this gets a key.
                default),
            ToggleMute);

        _muted = MicMuter.AllMuted();

        _watcher = new AudioDeviceWatcher();
        _watcher.Changed += OnDeviceChanged;
        _watcher.Start();

        // Take the first reading now, so the first real event has something to
        // compare against and does not look like everything arriving at once.
        _lastPresent = PresentIds();
        _lastDefault = AudioEndpoints.DefaultId(AudioDirection.Output);

        // Arm the duck against the devices already here. Without this, a machine
        // that has been sitting with the headphones in since before Islet started
        // has loud speakers waiting behind them.
        ApplyDuck(previousDefaultStillPresent: true);

        // Re-assert the pairings, and carry out any clear that was asked for
        // while the application was closed. Windows keeps the overrides itself,
        // so this is not strictly needed to make routing work — it is needed so
        // that what the settings page claims and what Windows is doing are the
        // same thing after a restart.
        ApplyRoutesNow();

        if (_muted && _options.ShowMutedBadge) ShowBadge(null);

        Log.Write(string.Create(
            CultureInfo.InvariantCulture,
            $"audio: started, {_lastPresent.Count} output(s), {_watcher.Summary()}, " +
            $"priority list {(_options.PriorityIds.Count == 0 ? "empty" : $"{_options.PriorityIds.Count} entries")}"));
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        ShortcutRegistry.Shared.Remove(MuteShortcutId);

        if (_watcher is not null)
        {
            _watcher.Changed -= OnDeviceChanged;
            _watcher.Dispose();
            _watcher = null;
        }

        // Volumes back before anything else. A module that has been switched off
        // and has left the speakers at 10% is indistinguishable from broken sound,
        // and the person has no reason to connect the two.
        ReleaseDuck();

        HideBadge();

        // Microphones are deliberately left as they are. Unmuting on stop would
        // be worse than the alternative: somebody who disables the module mid-call
        // has not asked to be heard.
        _dispatcher = null;
    }

    public void Dispose() => Stop();

    public object CreateSettingsView()
    {
        if (!_running) _options = AudioOptions.Load();
        return new AudioSettingsView(this);
    }

    // ---- muting ---------------------------------------------------------

    /// <summary>
    /// Mutes every microphone, or unmutes them if they are all muted already.
    /// This is what the shortcut runs.
    /// </summary>
    public void ToggleMute()
    {
        var report = MicMuter.Toggle();

        lock (_gate) _muted = report.Muted && report.Complete;

        OnUi(() =>
        {
            if (report.Muted && _options.ShowMutedBadge) ShowBadge(report);
            else HideBadge();
        });
    }

    /// <summary>Sets a definite state rather than flipping. For the settings page.</summary>
    internal MicMuteReport SetMute(bool mute)
    {
        var report = MicMuter.Set(mute);
        lock (_gate) _muted = mute && report.Complete;

        OnUi(() =>
        {
            if (mute && _options.ShowMutedBadge) ShowBadge(report);
            else HideBadge();
        });

        return report;
    }

    private void ShowBadge(MicMuteReport? report)
    {
        if (!_options.ShowMutedBadge) return;

        _badge ??= new MutedBadge();
        _badge.MoveTo(_options.BadgePosition);
        if (report is not null) _badge.Describe(report);

        if (!_badge.IsVisible) _badge.Show();
    }

    private void HideBadge()
    {
        // Closed rather than hidden. A hidden window still holds a handle and a
        // composition surface, and this one spends nearly all its life not shown.
        if (_badge is null) return;

        _badge.Close();
        _badge = null;
    }

    // ---- devices --------------------------------------------------------

    private void OnDeviceChanged(object? sender, AudioDeviceEvent change)
    {
        if (!_running || change.Direction != AudioDirection.Output) return;

        // Measured in the COM callback and read here, so this is the time Windows
        // took plus our own queue — which is the number that matters, because it
        // is how late we are to the party.
        LastNoticeMs = AudioDeviceWatcher.MillisecondsSince(change.At);

        try
        {
            Settle(change);
        }
        catch (Exception ex)
        {
            // This runs on a pool thread reached from a COM callback. An escape
            // here takes the whole suite down with a stack nobody can read.
            Log.Write($"audio: handling a device change failed: {ex}");
        }
    }

    /// <summary>
    /// Everything that happens after a device change, in order: work out what
    /// moved, let the policy decide, then arm the duck against the new shape of
    /// things.
    /// </summary>
    private void Settle(AudioDeviceEvent change)
    {
        var present = PresentIds();
        var currentDefault = AudioEndpoints.DefaultId(AudioDirection.Output);

        List<string> before;
        string? previousDefault;
        lock (_gate)
        {
            before = _lastPresent;
            previousDefault = _lastDefault;
        }

        var setChanged = !SameSet(before, present);
        var previousStillPresent = previousDefault is not null && Has(present, previousDefault);

        // A default that moved while the old device is still here was somebody's
        // choice — the user in the flyout, or another program. Either way it is
        // not ours to undo, unless it was ours to begin with.
        if (change.Change == AudioChange.DefaultChanged &&
            previousStillPresent &&
            OutputPolicy.IsUserChoice(currentDefault, _weAskedFor))
        {
            lock (_gate) _userChoice = currentDefault;
            Log.Write($"audio: {AudioEndpoints.Brief(currentDefault ?? "")} was chosen by hand; the list will not override it");
        }

        // A hand-picked device that has gone takes its claim with it.
        lock (_gate)
        {
            if (_userChoice is not null && !Has(present, _userChoice)) _userChoice = null;
        }

        if (_options.FollowPriority)
        {
            string? choice;
            lock (_gate) choice = _userChoice;

            var decision = OutputPolicy.Decide(new OutputSituation(
                _options.PriorityIds, present, currentDefault, choice, setChanged));

            LastDecision = Explain(decision, change);

            if (decision.ShouldSwitch && decision.SwitchToId is { } target)
            {
                lock (_gate) _weAskedFor = target;

                if (AudioEndpoints.SetDefault(target))
                {
                    currentDefault = target;
                    Log.Write(string.Create(
                        CultureInfo.InvariantCulture,
                        $"audio: switched to {AudioEndpoints.Brief(target)} " +
                        $"({LastNoticeMs:F1} ms after Windows told us)"));
                }
                else
                {
                    LastDecision = "Tried to switch and Windows refused.";
                }
            }
        }
        else
        {
            LastDecision = "The priority list is switched off.";
        }

        lock (_gate)
        {
            _lastPresent = present;
            _lastDefault = currentDefault;
        }

        ApplyDuck(previousStillPresent);

        // A paired device that has just been plugged back in should take its
        // applications with it, rather than wait for somebody to open settings.
        ApplyRoutesNow();
    }

    private static string Explain(OutputDecision decision, AudioDeviceEvent change) => decision.Verdict switch
    {
        OutputVerdict.NoDeviceChange => "Nothing arrived or left, so nothing was changed.",
        OutputVerdict.ListEmpty => "Nothing is in the priority list.",
        OutputVerdict.NothingListedPresent => "None of the listed devices is plugged in; Windows' choice was left alone.",
        OutputVerdict.AlreadyBest => "The best listed device was already in use.",
        OutputVerdict.HeldByUser => "You picked a device by hand, so the list was not applied.",
        OutputVerdict.Switch => string.Create(
            CultureInfo.InvariantCulture,
            $"A device {(change.Change == AudioChange.Arrived ? "arrived" : "left")}; switched to the best one listed."),
        _ => "",
    };

    // ---- ducking --------------------------------------------------------

    private void ApplyDuck(bool previousDefaultStillPresent)
    {
        if (!_options.DuckOnUnplug)
        {
            ReleaseDuck();
            return;
        }

        var present = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in AudioEndpoints.List(AudioDirection.Output))
        {
            var level = AudioEndpoints.Volume(device.Id);
            if (level is not null) present[device.Id] = level.Value;
        }

        Dictionary<string, float> remembered;
        string? previousDefault;
        lock (_gate)
        {
            remembered = _ducked;
            previousDefault = _lastDefault;
        }

        var outcome = DuckPlan.Decide(new DuckSituation(
            present,
            AudioEndpoints.DefaultId(AudioDirection.Output),
            previousDefault,
            previousDefaultStillPresent,
            remembered,
            _options.DuckLevel));

        Apply(outcome);
    }

    private void ReleaseDuck()
    {
        Dictionary<string, float> remembered;
        lock (_gate) remembered = _ducked;
        if (remembered.Count == 0) return;

        Apply(DuckPlan.Release(remembered));
    }

    private void Apply(DuckOutcome outcome)
    {
        foreach (var change in outcome.Changes)
        {
            if (AudioEndpoints.SetVolume(change.DeviceId, change.Level))
            {
                Log.Write($"audio: {AudioEndpoints.Brief(change.DeviceId)} {change.Reason}");
            }
        }

        lock (_gate) _ducked = new Dictionary<string, float>(outcome.Remember, StringComparer.OrdinalIgnoreCase);
    }

    // ---- settings -------------------------------------------------------

    /// <summary>Takes new settings while running, so a change applies without a restart.</summary>
    internal void ApplyOptions(AudioOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var duckWas = _options.DuckOnUnplug;
        var levelWas = _options.DuckPercent;

        _options = options;
        _options.Save();

        if (!_running) return;

        OnUi(() =>
        {
            if (_badge is not null)
            {
                if (_options.ShowMutedBadge) _badge.MoveTo(_options.BadgePosition);
                else HideBadge();
            }
            else if (_muted && _options.ShowMutedBadge)
            {
                ShowBadge(null);
            }
        });

        // Only re-arm when the duck's own settings moved. Doing it on every save
        // would re-record levels the duck itself had lowered.
        if (duckWas != _options.DuckOnUnplug || levelWas != _options.DuckPercent)
        {
            if (!_options.DuckOnUnplug) ReleaseDuck();
            else ApplyDuck(previousDefaultStillPresent: true);
        }
    }

    /// <summary>
    /// Applies the priority list right now, as if a device had just arrived.
    /// The settings page offers this, because somebody who has just built a list
    /// wants to see it do something rather than wait for a jack.
    /// </summary>
    internal OutputDecision ApplyPriorityNow()
    {
        var present = PresentIds();
        var currentDefault = AudioEndpoints.DefaultId(AudioDirection.Output);

        // Deliberately told that the set changed and that nothing was hand-picked:
        // this is a button somebody pressed, which outranks both.
        var decision = OutputPolicy.Decide(new OutputSituation(
            _options.PriorityIds, present, currentDefault, null, DeviceSetChanged: true));

        if (decision.ShouldSwitch && decision.SwitchToId is { } target)
        {
            lock (_gate)
            {
                _weAskedFor = target;
                _userChoice = null;
            }

            AudioEndpoints.SetDefault(target);
        }

        LastDecision = Explain(decision, new AudioDeviceEvent(AudioChange.Arrived, null, AudioDirection.Output, 0));
        return decision;
    }

    // ---- per-application routing ----------------------------------------

    /// <summary>What the last pass over the pairings did, for the settings page.</summary>
    internal string LastRouteNote { get; private set; } = "";

    /// <summary>
    /// Why per-application routing cannot be done here, or null when it can.
    /// Worked out by really asking Windows for the interface and really reading
    /// a setting back, not from a build number — so the settings page can say
    /// "this does not work on your machine" rather than guess.
    /// </summary>
    internal static string? RoutingUnavailable => AppAudioRouter.Unavailable;

    /// <summary>
    /// Carries out the saved pairings against whatever is running and plugged in
    /// right now, and flushes any pending clears.
    ///
    /// <para>Called at start-up, whenever a device arrives or leaves, and from
    /// the settings page. It is cheap when there is nothing to do — the plan is
    /// a pure function over three lists, and an application already on the right
    /// device produces no COM call at all.</para>
    ///
    /// <para>Nothing here throws. A process that exits between being listed and
    /// being spoken to, and a device unplugged in the same moment, both come back
    /// as <c>E_INVALIDARG</c> and are counted rather than raised.</para>
    /// </summary>
    internal AppRouteReport ApplyRoutesNow()
    {
        if (!_options.RouteApps)
        {
            LastRouteNote = "Per-application routing is switched off.";
            return new AppRouteReport(0, 0, 0, 0, LastRouteNote);
        }

        if (AppAudioRouter.Unavailable is { } why)
        {
            LastRouteNote = why;
            return new AppRouteReport(0, 0, 0, 0, why);
        }

        var present = PresentIds();

        var running = new List<RunningApp>();
        foreach (var session in AudioEndpoints.AppSessions())
        {
            if (session.Executable is null) continue;
            running.Add(new RunningApp(
                session.ProcessId, session.Executable, AppAudioRouter.Current(session.ProcessId)));
        }

        var plan = AppRoutePlan.For(_options.Pairings, _options.PendingClears, present, running);

        int applied = 0, cleared = 0, missing = 0, failed = 0;
        var done = new List<string>();

        foreach (var action in plan)
        {
            switch (action.Verdict)
            {
                case RouteVerdict.Apply when action.DeviceId is { } device:
                    if (AppAudioRouter.Set(action.ProcessId, device) == 0) applied++;
                    else failed++;
                    break;

                case RouteVerdict.Clear:
                    if (AppAudioRouter.Clear(action.ProcessId) == 0)
                    {
                        cleared++;
                        done.Add(action.Executable);
                    }
                    else
                    {
                        failed++;
                    }

                    break;

                case RouteVerdict.DeviceMissing:
                    missing++;
                    break;

                case RouteVerdict.AlreadyRouted:
                default:
                    break;
            }
        }

        // A clear that got through is an instruction carried out, so it stops
        // being pending. One that failed stays, and is tried again next time.
        if (done.Count > 0)
        {
            _options.PendingClears.RemoveAll(p =>
                done.Exists(d => string.Equals(d, p, StringComparison.OrdinalIgnoreCase)));

            _options.Save();
        }

        var report = new AppRouteReport(applied, cleared, missing, failed, "");
        LastRouteNote = report.Summary();
        return report with { Sentence = LastRouteNote };
    }

    // ---- plumbing -------------------------------------------------------

    private static List<string> PresentIds()
    {
        var devices = AudioEndpoints.List(AudioDirection.Output);
        var ids = new List<string>(devices.Count);
        foreach (var device in devices) ids.Add(device.Id);
        return ids;
    }

    private static bool Has(List<string> ids, string id)
    {
        foreach (var candidate in ids)
        {
            if (string.Equals(candidate, id, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static bool SameSet(List<string> a, List<string> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var id in a)
        {
            if (!Has(b, id)) return false;
        }

        return true;
    }

    /// <summary>
    /// Windows calls the device watcher on a pool thread; windows must be touched
    /// on the one that made them.
    /// </summary>
    private void OnUi(Action action)
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null) return;

        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
    }
}
