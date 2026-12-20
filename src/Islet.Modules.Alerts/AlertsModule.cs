// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Alerts;

/// <summary>
/// Tells you when the machine is in trouble, and otherwise says nothing.
///
/// Islet already reads every one of these numbers to draw them on a bar. The gap
/// this fills is that nobody is watching them: the processor can sit pegged for an
/// hour, the disk can fill to its last gigabyte, and the suite that knows both
/// facts says nothing unless you happen to be looking at it.
///
/// <para><b>What it costs.</b> One <see cref="DispatcherTimer"/> at background
/// priority, every five seconds. Processor, memory and battery are three Win32
/// calls between them and cost microseconds. Free space comes from
/// <see cref="DiskAndNetwork.Disk"/>, which caches for thirty seconds, so ninety
/// per cent of those ticks are a field read. Temperature is the one expensive
/// reading — <see cref="Temperatures.Gpu"/> re-runs nvidia-smi whenever its sample
/// is more than three seconds old, which is a process launch — so it is sampled
/// once every thirty seconds and not at all when the temperature rule is switched
/// off. A rule set with everything switched off stops the timer altogether.</para>
///
/// <para><b>Why there is a timer here at all.</b> There is no shared poll to join.
/// Islet's once-a-second ticks belong to the menu bar window and the island window,
/// both of which are optional modules that only tick while their window exists, so
/// a watcher built on them would stop watching the moment either was switched off.
/// This timer is a fifth of their rate and reads less on most ticks than they do.</para>
/// </summary>
public sealed class AlertsModule : IModule, IConfigurableModule, IDisposable
{
    /// <summary>
    /// How many past alerts the settings page can show. In memory only: a history of
    /// what the machine did last week is not worth a file, and writing one would mean
    /// this module left something behind on a disk it is meant to be watching.
    /// </summary>
    internal const int HistoryLimit = 50;

    /// <summary>
    /// Temperature is sampled every sixth tick rather than every tick. nvidia-smi is
    /// a process, and a process launch every five seconds forever is exactly the kind
    /// of cost this suite exists to avoid. Thirty seconds still gives six samples
    /// inside the three-minute default, and when the menu bar is running its own
    /// refresh keeps the cache warm so most of these cost nothing at all.
    /// </summary>
    private const int TemperatureEveryNTicks = 6;

    /// <summary>
    /// Accessory levels are swept every twelfth tick — once a minute at the default
    /// rate — and that is already generous.
    ///
    /// Windows does not read these levels when asked. It caches whatever the device
    /// last volunteered over Bluetooth, and on the machine this was built on that
    /// value was nine hours old while the device sat connected throughout. Sweeping
    /// every five seconds would re-read the same byte twelve times a minute for no
    /// new information. The sweep itself is about six milliseconds, so once a minute
    /// is roughly one ten-thousandth of a core.
    /// </summary>
    private const int AccessoriesEveryNTicks = 12;

    private readonly List<AlertEvent> _history = [];
    private readonly AlertEngine _engine = new();
    private AlertOptions _options = new();
    private DispatcherTimer? _timer;
    private bool _running;
    private int _tick;
    private double? _lastTemperature;
    private string? _lastTemperatureSensor;

    /// <summary>
    /// The last sweep, for the settings page to draw. In memory only, and never
    /// saved: these entries carry device names and ids derived from hardware
    /// addresses. See <see cref="AccessoryBattery"/> on privacy.
    /// </summary>
    private IReadOnlyList<Accessory> _lastAccessories = [];

    public string Id => "alerts";

    public string Name => "Alerts";

    public string Description =>
        "Tells you when the machine has been struggling for a while — pegged, hot, out of memory, "
        + "out of disk or nearly out of battery. Nothing for a passing spike.";

    /// <summary>
    /// Off on a fresh install.
    ///
    /// It only watches and notifies, so by the letter of <see cref="IModule"/> it
    /// could default to on. It does not, for two reasons. A notification is an
    /// interruption, and taking one on a first run is a thing the user has not
    /// agreed to — the rest of Islet asks before it puts anything in front of
    /// someone. And a threshold is personal: what counts as "hot" on this laptop is
    /// not what counts as hot on a desktop with three fans, so the first alert on an
    /// unconfigured machine is as likely to be wrong as right. Switching this on is
    /// a thirty-second visit to its page, and the page is where the numbers are.
    /// </summary>
    public bool EnabledByDefault => false;

    internal AlertOptions Options => _options;

    /// <summary>Most recent first. The settings page reads this; nothing else should.</summary>
    internal IReadOnlyList<AlertEvent> History => _history;

    /// <summary>
    /// What the last sweep found. The settings page shows it so that the answer to
    /// "is Islet seeing my mouse at all" is on the page rather than a guess.
    /// </summary>
    internal IReadOnlyList<Accessory> Accessories => _lastAccessories;

    /// <summary>
    /// Sweeps now rather than waiting up to a minute for the next tick. Called when
    /// the settings page opens, which is the one moment someone is looking.
    /// </summary>
    internal IReadOnlyList<Accessory> RefreshAccessories() => _lastAccessories = AccessoryBattery.Read();

    /// <summary>Raised when something fires, so an open settings page can redraw its list.</summary>
    internal event EventHandler? HistoryChanged;

    public void Start()
    {
        _options = AlertOptions.Load();
        _engine.Reset();
        _tick = 0;
        _lastTemperature = null;
        _lastTemperatureSensor = null;
        _lastAccessories = [];
        _running = true;

        StartTimer();
    }

    public void Stop()
    {
        _running = false;
        _timer?.Stop();
        _timer = null;

        // Streaks and latches are deliberately not kept across a stop. A rule that
        // was two minutes into a five-minute breach when the module was switched off
        // has no business firing on the strength of that when it comes back.
        _engine.Reset();
    }

    /// <summary>
    /// Called by the settings page after it changes a rule. Re-reads the clamped
    /// options, drops every streak, and starts or stops the timer to match.
    /// </summary>
    internal void Apply()
    {
        _options.Save();
        _engine.Reset();
        _tick = 0;

        // Switching the last rule back on has to start the timer again, so this
        // cannot return early just because there is no timer. A stopped module is
        // the only reason to do nothing here.
        if (!_running) return;

        _timer?.Stop();
        _timer = null;
        StartTimer();
    }

    private void StartTimer()
    {
        // Nothing to watch, nothing to run. A module switched on with every rule
        // switched off should cost what a stopped one costs.
        if (_options.Rules.AllDisabled) return;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(Math.Clamp(_options.SampleSeconds, 1, 30)),
        };

        _timer.Tick += (_, _) => Sample();
        _timer.Start();
    }

    /// <summary>
    /// One pass of the sensors, straight into the engine.
    ///
    /// Note what is not here: a log line. The log is for events, and a reading every
    /// five seconds would bury every other thing in it within an hour.
    /// </summary>
    private void Sample()
    {
        var sample = Read(DateTime.UtcNow);

        foreach (var alert in _engine.Evaluate(_options.Rules, sample))
        {
            Record(alert);
            AlertNotifier.Raise(alert);
        }
    }

    /// <summary>Reads every sensor a switched-on rule needs, and no others.</summary>
    private AlertSample Read(DateTime at)
    {
        var rules = _options.Rules;

        double? cpu = null;
        double? memory = null;

        if (rules.Processor.Enabled || rules.Memory.Enabled)
        {
            // One call for both: SystemStats.Read does the processor and memory
            // together, and the processor half is a delta against the previous call
            // from anywhere in the process. If the menu bar is also running, that
            // window is its tick rather than ours — a spikier reading, which can only
            // break a sustained streak, never invent one.
            var stats = SystemStats.Read();
            if (rules.Processor.Enabled) cpu = stats.CpuPercent;
            if (rules.Memory.Enabled && stats.MemoryTotalBytes > 0) memory = stats.MemoryPercent;
        }

        double? disk = null;
        string? diskName = null;
        if (rules.DiskSpace.Enabled)
        {
            var drive = DiskAndNetwork.Disk();
            if (drive.TotalBytes > 0)
            {
                disk = drive.FreeBytes / (1024d * 1024 * 1024);
                diskName = drive.Drive;
            }
        }

        double? battery = null;
        var onMains = true;
        if (rules.Battery.Enabled)
        {
            var power = Power.Read();
            if (power.HasBattery)
            {
                battery = power.PercentRemaining;

                // Unknown power source counts as plugged in: an alert nobody can act
                // on is worse than one that is late.
                onMains = power.Source != PowerSource.Battery;
            }
        }

        if (rules.Temperature.Enabled)
        {
            if (_tick % TemperatureEveryNTicks == 0) ReadTemperature();
        }
        else
        {
            _lastTemperature = null;
            _lastTemperatureSensor = null;
        }

        // Null on the eleven ticks in twelve where no sweep happens, and that is a
        // meaningful null: the engine takes an empty list as "every device has gone"
        // and a null as "nobody looked". Passing an empty list every tick would tell
        // it every accessory had vanished and come back once a minute.
        IReadOnlyList<Accessory>? accessories = null;
        if (rules.Accessory.Enabled && _tick % AccessoriesEveryNTicks == 0)
        {
            accessories = AccessoryBattery.Read();
            _lastAccessories = accessories;
        }
        else if (!rules.Accessory.Enabled)
        {
            _lastAccessories = [];
        }

        _tick++;

        return new AlertSample(
            At: at,
            CpuPercent: cpu,
            MemoryPercent: memory,
            TemperatureCelsius: _lastTemperature,
            TemperatureSensor: _lastTemperatureSensor,
            DiskFreeGigabytes: disk,
            DiskName: diskName,
            BatteryPercent: battery,
            OnMains: onMains,
            Accessories: accessories);
    }

    /// <summary>
    /// The hottest of the GPU and the processor's thermal zone.
    ///
    /// Storage is left out on purpose. A drive that is in trouble is in trouble at
    /// around 70 °C, nowhere near the threshold that keeps a GPU quiet through a
    /// game, so folding drives into one shared number would mean a drive rule that
    /// silently never fires. Saying so is better than pretending to watch it.
    /// </summary>
    private void ReadTemperature()
    {
        double? hottest = null;
        string? sensor = null;

        var gpu = Temperatures.Gpu;
        if (gpu?.TemperatureCelsius is { } gpuC)
        {
            hottest = gpuC;
            sensor = gpu.Name ?? "The GPU";
        }

        var zone = Temperatures.ReadCpuZone();
        if (zone.Celsius is { } zoneC && (hottest is null || zoneC > hottest))
        {
            hottest = zoneC;
            sensor = zone.Name;
        }

        _lastTemperature = hottest;
        _lastTemperatureSensor = sensor;
    }

    private void Record(AlertEvent alert)
    {
        _history.Insert(0, alert);
        if (_history.Count > HistoryLimit) _history.RemoveRange(HistoryLimit, _history.Count - HistoryLimit);

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Fires one alert on demand, so that the notification route can be proved
    /// without waiting for the machine to misbehave. The settings page offers it.
    /// </summary>
    internal void SendTestAlert()
    {
        var alert = new AlertEvent(
            AlertKind.ProcessorLoad,
            DateTime.UtcNow,
            0,
            "Islet alerts are working",
            "This is a test. A real alert names the reading, the threshold and how long it has been that way.");

        Record(alert);
        AlertNotifier.Raise(alert);
    }

    public object CreateSettingsView() => new AlertsSettingsView(this);

    public void Dispose() => Stop();
}
