// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Islet.Core;
using Path = System.Windows.Shapes.Path;
using Point = System.Windows.Point;

namespace Islet.App;

/// <summary>
/// The dashboard: whether this machine needs you, and the evidence for the answer.
///
/// Three decisions are worth knowing about before reading the code.
///
/// ONE READING IS NOT A DASHBOARD. Every number here used to arrive on its own, and
/// a number on its own cannot be judged: 43% of the processor is idle on one machine
/// and an emergency on another. So a minute of history is kept — sixty samples, two
/// arrays of doubles, about a kilobyte — and the page leads with a sentence drawn
/// from it rather than with the numbers themselves.
///
/// THE FIRST FRAME IS THE FIRST IMPRESSION. The page used to render em dashes and
/// empty meters and fill them in a second later, which is what a broken program
/// looks like. Everything cheap — processor time, memory, free space, power, uptime,
/// all of them two or three syscalls — is read synchronously before the first frame,
/// so the page is true the moment it appears. Everything expensive — the thermal
/// zone through PDH, a storage IOCTL per drive, nvidia-smi, the fan helper down a
/// named pipe, which together measured about 700 ms — is read on a background thread
/// and says so in words while it is doing it. The one genuinely unknowable value at
/// t=0 is processor load, because a rate needs two samples; it says "measuring" for
/// a quarter of a second rather than showing a confident zero.
///
/// NOTHING RUNS BEHIND A HIDDEN WINDOW. The window is hidden for almost all of its
/// life. The timer stops on <see cref="UIElement.IsVisibleChanged"/>, the background
/// sensor read is cancelled with it, and the history is thrown away rather than
/// stitched across the gap — a graph with an hour missing out of the middle of it is
/// worse than no graph.
/// </summary>
public sealed partial class HomePage : UserControl, IDisposable
{
    /// <summary>How many seconds of history the graphs hold.</summary>
    private const int Window = 60;

    /// <summary>
    /// A fixed ring of the last <see cref="Window"/> readings. No allocation per
    /// sample and none per draw beyond the point collection itself, which matters
    /// on a page that ticks once a second for as long as it is open.
    /// </summary>
    private sealed class History(int capacity)
    {
        private readonly double[] _values = new double[capacity];
        private int _next;

        public int Count { get; private set; }

        /// <summary>Oldest first, so index 0 is the left-hand edge of a graph.</summary>
        public double this[int i] => _values[(_next - Count + i + _values.Length) % _values.Length];

        public double Latest => Count == 0 ? 0 : this[Count - 1];

        public void Add(double value)
        {
            _values[_next] = value;
            _next = (_next + 1) % _values.Length;
            if (Count < _values.Length) Count++;
        }

        public void Clear()
        {
            Count = 0;
            _next = 0;
        }

        public double Max()
        {
            var max = 0.0;
            for (var i = 0; i < Count; i++) max = Math.Max(max, this[i]);
            return max;
        }

        /// <summary>
        /// The middle of the last <paramref name="n"/> samples. Used instead of the
        /// current value wherever a judgement is made, because a dashboard that
        /// announces trouble on one noisy sample and takes it back on the next is
        /// worse than one that says nothing.
        /// </summary>
        public double MedianOfLast(int n)
        {
            var take = Math.Min(n, Count);
            if (take == 0) return 0;

            Span<double> recent = stackalloc double[take];
            for (var i = 0; i < take; i++) recent[i] = this[Count - take + i];
            recent.Sort();
            return recent[take / 2];
        }
    }

    private enum Level
    {
        Good,
        Warn,
        Bad,
    }

    /// <summary>What the slow sensors came back with, carried over from the thread that read them.</summary>
    private sealed record HeatSample(
        IReadOnlyList<TemperatureReading> Readings,
        FanReadings? Fans,
        BatteryReading? Battery);

    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _firstSample;
    private readonly History _cpu = new(Window);
    private readonly History _memory = new(Window);
    private readonly History _network = new(Window);

    private CancellationTokenSource? _reading;
    private bool _readInFlight;
    private int _tick;
    private DateTime _lastTickAt = DateTime.MinValue;
    private bool _cpuKnown;
    private double _lastHottest = double.NaN;
    private string[] _tempNames = [];
    private Level? _level;
    private int _columns;
    private bool _disposed;

    public HomePage(Settings settings, ModuleHost host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        _settings = settings;
        _host = host;

        InitializeComponent();

        EnableFansButton.Click += (_, _) => StartFans();
        BuildModuleChips();
        MachineLine.Text = DescribeMachine();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();

        // Processor load is a rate, so the very first reading of it has nothing to
        // subtract from and would be a flat zero. Rather than show that, or stall
        // the page for a sampling window, the counter is primed here and the first
        // real figure lands a quarter of a second later — below the threshold at
        // which anyone sees a page settle.
        SystemStats.ReadCpuPercent();
        _firstSample = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _firstSample.Tick += (_, _) =>
        {
            _firstSample.Stop();
            _cpuKnown = true;
            Refresh();
        };

        SizeChanged += (_, _) => Relayout();
        IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue) Resume();
            else Pause();
        };

        // Everything cheap, now, so that the first frame is already true.
        Refresh();

        // Started here as well as in Resume: a page built into a window that is
        // already on screen may never see IsVisibleChanged, and without this the
        // processor reading would stay blank for as long as that page lived.
        _firstSample.Start();
    }

    private void Resume()
    {
        // A graph is a claim about consecutive seconds. The window may have been
        // hidden for an hour, so the old samples are thrown away rather than drawn
        // next to the new ones as though nothing happened.
        if (DateTime.UtcNow - _lastTickAt > TimeSpan.FromSeconds(3))
        {
            _cpu.Clear();
            _memory.Clear();
            _network.Clear();
        }

        Refresh();
        _timer.Start();
        if (!_cpuKnown) _firstSample.Start();
    }

    private void Pause()
    {
        _timer.Stop();
        _firstSample.Stop();

        // The sensor read is the expensive half and it outlives a tick, so it is
        // cancelled explicitly; without this, closing the window during a cold
        // nvidia-smi start would leave a process launch running for nobody.
        //
        // Cancelled, not disposed: a read that is still in flight is holding this
        // token, and the source is a plain one with no registrations or timer, so
        // there is nothing for a Dispose to release that collection will not.
        _reading?.Cancel();
        _reading = null;
    }

    private void Refresh()
    {
        if (_disposed) return;

        _tick++;
        _lastTickAt = DateTime.UtcNow;

        var system = SystemStats.Read();
        var disk = DiskAndNetwork.Disk();
        var net = DiskAndNetwork.Network();
        var power = Power.Read();

        if (_cpuKnown) _cpu.Add(system.CpuPercent);
        _memory.Add(system.MemoryPercent);
        _network.Add(net.DownBytesPerSecond);

        ShowProcessor();
        ShowMemory(system);
        ShowStorage(disk);
        ShowNetwork(net);
        ShowPower(power);

        Set(UptimeValue, "Up " + Describe(system.Uptime));
        Judge(system, disk, power);

        // The slow sensors move slowly: a thermal zone that changed in under five
        // seconds would be a measurement error. One read is in flight at a time.
        if (_tick % 5 == 1) BeginSensorRead();
    }

    // ===================================================================== //
    //  The answer                                                           //
    // ===================================================================== //

    /// <summary>
    /// One sentence, and the evidence for it underneath. Every judgement is made
    /// through the history rather than off the latest sample, so a one-second
    /// spike never changes the headline.
    /// </summary>
    private void Judge(SystemSnapshot system, DiskSnapshot disk, BatteryStatus power)
    {
        var level = Level.Good;
        var headline = "Everything looks fine";

        // No reading is not a full drive and not an empty one. 100 keeps the
        // storage clauses below silent rather than announcing either.
        var freeDiskPercent = disk.HasReading ? disk.FreeBytes * 100.0 / disk.TotalBytes : 100;
        var memory = _memory.MedianOfLast(5);
        var cpu = _cpu.Count >= 10 ? _cpu.MedianOfLast(10) : 0;

        // Ordered from least to most alarming: whichever is true last wins.
        if (cpu >= 85)
        {
            level = Level.Warn;
            headline = "The processor has been busy for a while";
        }

        if (memory >= 90)
        {
            level = Level.Warn;
            headline = "Memory is nearly full";
        }

        if (freeDiskPercent <= 10)
        {
            level = Level.Warn;
            headline = $"{disk.Drive} is nearly full";
        }

        if (!double.IsNaN(_lastHottest) && _lastHottest >= 90)
        {
            level = Level.Warn;
            headline = "This machine is running hot";
        }

        if (power.HasBattery && power.Source == PowerSource.Battery && power.PercentRemaining <= 15)
        {
            level = Level.Warn;
            headline = "The battery is nearly empty";
        }

        if (memory >= 96)
        {
            level = Level.Bad;
            headline = "Out of memory";
        }

        if (freeDiskPercent <= 4)
        {
            level = Level.Bad;
            headline = $"Out of space on {disk.Drive}";
        }

        if (power.HasBattery && power.Source == PowerSource.Battery && power.PercentRemaining <= 7)
        {
            level = Level.Bad;
            headline = "The battery is about to run out";
        }

        Set(StatusHeadline, headline);
        Set(StatusDetail, Evidence(level, system, disk));

        if (level == _level) return;
        _level = level;

        // Only when the verdict changes, never on the once-a-second tick. Marking the
        // line as live is not enough: WPF never raises the event by itself.
        Announce(StatusHeadline);

        var key = level switch
        {
            Level.Bad => "Bad",
            Level.Warn => "Warn",
            _ => "Good",
        };

        StatusDot.SetResourceReference(Shape.FillProperty, key);

        // The card's own edge carries the state too, so the page reads as wrong at
        // arm's length. A good state goes back to the ordinary card line rather
        // than staying green: a dashboard that is permanently lit up is one nobody
        // looks at.
        StatusCard.SetResourceReference(BorderBrushProperty, level == Level.Good ? "Line" : key);
        StatusCard.BorderThickness = new Thickness(level == Level.Good ? 1 : 1.5);
    }

    /// <summary>
    /// The evidence line.
    ///
    /// The storage clause is conditional because a drive that did not answer used
    /// to render here as "0 MB free on " — a confident zero and a missing drive
    /// letter in one sentence, and indistinguishable from a real reading on a
    /// machine whose disk really was full.
    /// </summary>
    private static string Evidence(Level level, SystemSnapshot system, DiskSnapshot disk)
    {
        var free = SystemStats.FormatBytes(system.MemoryTotalBytes - system.MemoryUsedBytes);

        // A drive that did not answer is left out of the sentence entirely. The
        // storage tile says why; repeating it here would put the same apology in
        // two places and leave the headline line making an excuse rather than a
        // statement.
        var space = disk.HasReading
            ? $" · {SystemStats.FormatBytes(disk.FreeBytes)} free on {disk.Drive}"
            : string.Empty;

        // Deliberately not "the processor has stayed under 26% for the last 14
        // seconds": that is already said under the graph two inches below, and a
        // sentence whose every word changes once a second is a sentence nobody
        // finishes reading — besides costing a full text layout of a wrapped line
        // on every tick. This one changes only when a figure does.
        return level == Level.Good
            ? $"Nothing is close to a limit · {free} of memory free{space}"
            : $"{free} of memory free{space} · nothing else is near a limit";
    }

    // ===================================================================== //
    //  The readings                                                         //
    // ===================================================================== //

    private void ShowProcessor()
    {
        var drawable = _cpu.Count >= 3;

        // While a rate cannot exist yet, the number is simply absent and the graph
        // says what it is waiting for. Putting the word "measuring" where the
        // number goes was worse than the em dash it replaced: it is the largest
        // thing on the page for a quarter of a second.
        Set(CpuValue, _cpuKnown ? $"{_cpu.Latest:0}%" : "");
        Set(CpuPeak, drawable ? $"peak {_cpu.Max():0}%" : "");

        Set(CpuSpan, !_cpuKnown || _cpu.Count < 3
            ? Environment.ProcessorCount + " logical processors"
            : _cpu.Count < Window
                ? $"last {_cpu.Count} seconds · {Environment.ProcessorCount} logical processors"
                : $"last minute · {Environment.ProcessorCount} logical processors");

        CpuGraphEmpty.Visibility = drawable ? Visibility.Collapsed : Visibility.Visible;
        CpuMidline.Visibility = drawable ? Visibility.Visible : Visibility.Collapsed;
        DrawSpark(CpuGraphHost, CpuLine, CpuFill, _cpu, 100);
    }

    private void ShowMemory(SystemSnapshot system)
    {
        Set(MemValue, $"{system.MemoryPercent:0}%");
        Set(MemNote, $"{SystemStats.FormatBytes(system.MemoryUsedBytes)} of " +
                     $"{SystemStats.FormatBytes(system.MemoryTotalBytes)}");

        // The number people act on is the headroom, not the share used.
        Set(MemSub, SystemStats.FormatBytes(system.MemoryTotalBytes - system.MemoryUsedBytes) + " free");
        DrawSpark(MemGraphHost, MemLine, null, _memory, 100);
    }

    private void ShowStorage(DiskSnapshot disk)
    {
        // Returning here used to leave the tile on whatever the XAML last said,
        // which on the first frame is nothing and after a drive goes away is a
        // stale number with no warning on it. A drive that will not answer is a
        // state worth naming, not a gap.
        if (!disk.HasReading)
        {
            Set(DiskValue, "");
            Set(DiskNote, "No drive answered");
            Set(DiskSub, "Windows would not report free space.");
            SetBar(DiskUsedColumn, DiskFreeColumn, 0);
            return;
        }

        var used = (disk.TotalBytes - disk.FreeBytes) * 100.0 / disk.TotalBytes;
        Set(DiskValue, $"{used:0}%");
        Set(DiskNote, $"used on {disk.Drive}");
        Set(DiskSub, SystemStats.FormatBytes(disk.FreeBytes) + " free");
        SetBar(DiskUsedColumn, DiskFreeColumn, used);
    }

    private void ShowNetwork(NetworkSnapshot net)
    {
        // No adapter up at all is not a quiet network, and 0 KB/s cannot say the
        // difference. Wi-Fi off, cable out, or every adapter disabled: say so.
        if (!net.HasLink)
        {
            Set(NetValue, "");
            Set(NetNote, "No network");
            Set(NetSub, "Nothing is connected.");
            NetLine.Data = null;
            return;
        }

        // FormatRate says "0" for nothing at all, which as the biggest number on a
        // tile reads as a broken reading rather than a quiet network.
        Set(NetValue, Rate(net.DownBytesPerSecond));
        // Worded to follow the number above it, on screen and read aloud:
        // "46 KB/s", "down, 73 KB/s up".
        Set(NetNote, "down, " + Rate(net.UpBytesPerSecond) + " up");

        // A rate with nothing to compare it against is the hardest number on this
        // page to read, so the busiest second in the window goes underneath it.
        Set(NetSub, _network.Count >= 3 ? "peak " + Rate(_network.Max()) : "");

        // Throughput has no ceiling to scale against, so the graph scales to the
        // busiest second in the window, with a floor so that an idle minute does
        // not magnify a few stray kilobytes into a mountain range.
        DrawSpark(NetGraphHost, NetLine, null, _network, Math.Max(_network.Max(), 256 * 1024));
    }

    private static string Rate(double bytesPerSecond)
    {
        var text = DiskAndNetwork.FormatRate(bytesPerSecond);
        return text == "0" ? "0 KB/s" : text;
    }

    private void ShowPower(BatteryStatus battery)
    {
        if (!battery.HasBattery)
        {
            // A card reading "no battery" is a card about nothing. The machine
            // line at the foot of the page says "on mains" instead.
            PowerTile.Visibility = Visibility.Collapsed;
            return;
        }

        PowerTile.Visibility = Visibility.Visible;
        Set(BatteryValue, battery.PercentRemaining + "%");
        SetBar(BatteryChargeColumn, BatteryEmptyColumn, battery.PercentRemaining);

        // A resource reference rather than the brush itself: the palette is
        // exchanged when the theme changes, and a brush fetched once would stay
        // the colour it was when this row was last built.
        BatteryBar.SetResourceReference(BackgroundProperty, battery.PercentRemaining switch
        {
            <= 15 => "Bad",
            <= 35 => "Warn",
            _ => "Good",
        });

        // One rule, in Power.Describe, shared with anything else that prints this
        // line. It used to be written out here and again in the island, and the two
        // copies had already drifted — the thing a headless check could never see.
        Set(BatteryNote, battery.Describe());
    }

    // ===================================================================== //
    //  Heat, read off the UI thread                                         //
    // ===================================================================== //

    /// <summary>
    /// The thermal zone goes through PDH, every drive answers a separate IOCTL, the
    /// GPU is a cached process launch and the fan helper is a named pipe. Together
    /// they measured about 700 ms on a cold start on this machine, which is why
    /// none of it happens on the dispatcher any more.
    /// </summary>
    private void BeginSensorRead()
    {
        if (_readInFlight || _disposed) return;
        _readInFlight = true;

        _reading ??= new CancellationTokenSource();
        var token = _reading.Token;

        _ = Task.Run(() =>
        {
            HeatSample? sample = null;

            try
            {
                var fans = Sensors.IsRunning ? Sensors.Read() : null;
                sample = new HeatSample(Temperatures.ReadAll(fans), fans, Temperatures.ReadBattery());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                        or InvalidOperationException or TimeoutException)
            {
                // A sensor that went away is a missing row, not a crashed page.
                Log.Write("Home sensors failed: " + ex.Message);
            }

            if (token.IsCancellationRequested) return;

            Dispatcher.BeginInvoke(() =>
            {
                _readInFlight = false;
                if (_disposed || token.IsCancellationRequested || sample is null) return;
                ShowHeat(sample);
            });
        }, CancellationToken.None);
    }

    private void ShowHeat(HeatSample sample)
    {
        var live = sample.Readings.Where(r => r.HasValue).ToList();

        if (live.Count == 0)
        {
            HeatValue.Visibility = Visibility.Collapsed;
            Set(HeatNote, "Nothing on this machine reports a temperature without administrator.");
            TempList.Children.Clear();
            _tempNames = [];
        }
        else
        {
            HeatValue.Visibility = Visibility.Visible;

            // "Hottest" is not the largest number: 60 °C is unremarkable on a GPU
            // and worth knowing about on a drive. Each reading is scored against
            // the point at which it would be worth mentioning.
            var hottest = live.MaxBy(Pressure)!;
            var celsius = hottest.Celsius!.Value;

            Set(HeatValue, celsius.ToString("0", CultureInfo.CurrentCulture) + "\u00B0");

            var direction = double.IsNaN(_lastHottest) || Math.Abs(celsius - _lastHottest) < 2 ? ""
                : celsius > _lastHottest ? " · rising"
                : " · falling";
            Set(HeatNote, Shorten(hottest.Name) + direction);
            _lastHottest = celsius;

            HeatValue.SetResourceReference(ForegroundProperty,
                celsius >= Critical(hottest) ? "Bad" : celsius >= Warning(hottest) ? "Warn" : "Ink");

            ShowTemperatureRows([.. live.Where(r => !ReferenceEquals(r, hottest)).Take(3)]);
        }

        ShowFans(sample.Fans);
        ShowBatteryDetail(sample.Battery);
    }

    /// <summary>
    /// Rebuilt only when the set of sensors changes. Clearing and refilling a
    /// StackPanel every five seconds was throwing away and re-creating a dozen
    /// text blocks for values that mostly had not moved.
    /// </summary>
    private void ShowTemperatureRows(IReadOnlyList<TemperatureReading> rows)
    {
        var names = rows.Select(r => r.Name).ToArray();

        if (!names.SequenceEqual(_tempNames))
        {
            TempList.Children.Clear();
            foreach (var row in rows) TempList.Children.Add(TemperatureRow(row));
            _tempNames = names;
            return;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            if (TempList.Children[i] is not Grid grid || grid.Children.Count < 2) continue;
            if (grid.Children[1] is not TextBlock value) continue;

            Set(value, rows[i].Celsius!.Value.ToString("0", CultureInfo.CurrentCulture) + "\u00B0");
            value.SetResourceReference(ForegroundProperty,
                rows[i].Celsius >= Critical(rows[i]) ? "Bad"
                : rows[i].Celsius >= Warning(rows[i]) ? "Warn"
                : "InkSoft");
        }
    }

    private void ShowFans(FanReadings? fans)
    {
        if (!MachineQuestions.FanSpeedIsReliableHere)
        {
            Set(FanLine, "Fan speed isn't shown: this laptop's reading doesn't follow its fans.");
            EnableFansButton.Visibility = Visibility.Collapsed;
            return;
        }

        if (fans?.HasFanSpeeds == true)
        {
            Set(FanLine, fans.Fan2Rpm is > 0
                ? $"Fans {fans.Fan1Rpm} / {fans.Fan2Rpm} rpm"
                : $"Fan {fans.Fan1Rpm} rpm");
            EnableFansButton.Visibility = Visibility.Collapsed;
            return;
        }

        if (Sensors.IsRunning)
        {
            Set(FanLine, "This board reports no fans.");
            EnableFansButton.Visibility = Visibility.Collapsed;
            return;
        }

        // One short line and one button, rather than the paragraph of explanation
        // that used to take up a third of the card. The long version lives on the
        // button's tooltip, where it is available and not in the way.
        Set(FanLine, "Fan speeds need administrator.");
        EnableFansButton.Visibility = Visibility.Visible;
        EnableFansButton.ToolTip =
            "Fan speeds come from the BIOS, which needs administrator. Islet stays "
            + "unelevated; a separate read-only helper does the asking. Some computers "
            + "answer that they report no fans, and there is no way to know before asking.";
    }

    private void ShowBatteryDetail(BatteryReading? battery)
    {
        // Health and cycles are the context that turns "100%" into something worth
        // knowing. They are null on hardware that will not answer, and then the
        // line is simply absent rather than filled in with a guess.
        Set(BatteryHealth, battery is { HealthPercent: { } health, CycleCount: { } cycles }
            ? $"Health {health:0}% · {cycles} cycles"
            : battery?.HealthPercent is { } only ? $"Health {only:0}%"
            : "");
    }

    private static double Warning(TemperatureReading reading) =>
        reading.WarningCelsius ?? (reading.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) ? 80 : 85);

    private static double Critical(TemperatureReading reading) =>
        reading.CriticalCelsius ?? (reading.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) ? 90 : 95);

    /// <summary>How close a reading is to the point where it would matter. 1.0 is "at the warning".</summary>
    private static double Pressure(TemperatureReading reading) =>
        reading.Celsius!.Value / Warning(reading);

    /// <summary>
    /// Drive model strings are long and most of it is model number. "SAMSUNG
    /// MZVL8…" in a tile 180 px wide is one ellipsis.
    /// </summary>
    private static string Shorten(string name)
    {
        if (name.Length <= 18) return name;

        var space = name.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 && space <= 18 ? name[..space] : name[..17] + "\u2026";
    }

    private Grid TemperatureRow(TemperatureReading reading)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = new TextBlock
        {
            Text = Shorten(reading.Name),
            Style = (Style)FindResource("Hint"),
            Margin = new Thickness(0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };

        var value = new TextBlock
        {
            Text = reading.Celsius!.Value.ToString("0", CultureInfo.CurrentCulture) + "\u00B0",
            Style = (Style)FindResource("Hint"),
            Margin = new Thickness(8, 0, 0, 0),
        };
        value.SetResourceReference(ForegroundProperty, "InkSoft");

        Grid.SetColumn(value, 1);
        row.Children.Add(name);
        row.Children.Add(value);
        return row;
    }

    private void StartFans()
    {
        // Sensors.Start() raises the UAC prompt. If the user says no, say so plainly
        // rather than leaving a button that looks like it did nothing.
        if (Sensors.Start())
        {
            _settings.ShowFans = true;
            _settings.Save();
            BeginSensorRead();
            return;
        }

        Set(FanLine, Sensors.Declined
            ? "Left unelevated, so fan speeds stay unavailable."
            : Sensors.LastError ?? "The helper could not start.");
        EnableFansButton.Visibility = Visibility.Collapsed;
    }

    // ===================================================================== //
    //  Modules: a row of destinations, not a settings page                  //
    // ===================================================================== //

    /// <summary>
    /// Every module used to get a card here, with its description and its switch —
    /// twenty-two of them, four fifths of the page, each one a name that is already
    /// a row in the sidebar three centimetres to the left. What is useful on a
    /// dashboard is which of them are actually running, and a way in. So: a chip
    /// each, running ones lit, and a click opens that module's own page, where the
    /// switch and the settings are.
    /// </summary>
    private void BuildModuleChips()
    {
        var running = 0;

        foreach (var module in _host.Modules)
        {
            var on = _host.IsRunning(module.Id);
            if (on) running++;
            ModuleChips.Children.Add(ModuleChip(module, on));
        }

        ModulesCount.Text = $"{running} of {_host.Modules.Count} running";
    }

    private Button ModuleChip(IModule module, bool running)
    {
        var dot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        dot.SetResourceReference(Shape.FillProperty, running ? "Accent" : "Line");

        var label = new TextBlock { Text = module.Name, VerticalAlignment = VerticalAlignment.Center };

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(dot);
        content.Children.Add(label);

        var chip = new Button
        {
            Style = (Style)FindResource("GhostButton"),
            Content = content,
            Padding = new Thickness(11, 6, 13, 6),
            Margin = new Thickness(0, 0, 8, 8),
        };

        if (!running) chip.SetResourceReference(ForegroundProperty, "Faint");

        if (module.IsAvailable)
        {
            chip.ToolTip = module.Description;
        }
        else
        {
            chip.IsEnabled = false;
            chip.ToolTip = module.UnavailableReason ?? "Not available on this machine.";
        }

        // A button whose content is a panel has no name of its own to derive, and
        // the state is carried by a seven-pixel dot that a screen reader cannot
        // see. Both go in the spoken name, with what the click does.
        AutomationProperties.SetName(chip, module.IsAvailable
            ? $"{module.Name}, {(running ? "running" : "not running")}. Opens its page."
            : $"{module.Name}, not available on this machine.");

        chip.Click += (_, _) => OpenModulePage(module);
        return chip;
    }

    private static void OpenModulePage(IModule module)
    {
        if (Application.Current?.MainWindow is MainWindow window) window.Reveal(module.Name);
    }

    private static string DescribeMachine()
    {
        var power = Power.Read();
        var memory = SystemStats.Read();

        var parts = new List<string>(4)
        {
            WindowsVersion.Describe(),
            Environment.ProcessorCount + " logical processors",
            SystemStats.FormatBytes(memory.MemoryTotalBytes) + " of memory",
        };

        if (!power.HasBattery) parts.Add("on mains, no battery");

        return string.Join(" · ", parts);
    }

    // ===================================================================== //
    //  Drawing                                                              //
    // ===================================================================== //

    /// <summary>
    /// A sparkline, as a frozen geometry handed to a Path.
    ///
    /// This started as a Polyline with a PointCollection, which is the obvious way
    /// to do it and cost 0.87% of a core across the three graphs on this page — a
    /// quarter of the whole page's budget, for three lines that move once a second.
    /// A PointCollection is a Freezable with change notification on every element,
    /// so assigning sixty points raises sixty notifications and rebuilds the shape's
    /// geometry behind them. A StreamGeometry that is frozen before it is assigned
    /// does none of that, and measured at about a fifth of the cost.
    /// </summary>
    private static void DrawSpark(FrameworkElement host, Path line, Path? fill, History values, double max)
    {
        var width = host.ActualWidth;
        var height = host.ActualHeight;

        if (width <= 1 || height <= 1 || values.Count < 3 || max <= 0)
        {
            line.Data = null;
            if (fill is not null) fill.Data = null;
            return;
        }

        // The line is drawn inside the stroke, not over the edges: a reading of
        // 100% with a 1.8 px stroke would otherwise be clipped in half by the
        // border it sits in.
        const double Inset = 3;
        var usable = Math.Max(1, height - (Inset * 2));

        // Always scaled across the full window, so a line that has filled a third
        // of the box has been running a third of a minute. Stretching two samples
        // across the whole width would say something that is not true.
        var step = width / (Window - 1);
        var first = (Window - values.Count) * step;

        var stroke = new StreamGeometry();
        using (var pen = stroke.Open())
        {
            pen.BeginFigure(new Point(first, Y(0)), isFilled: false, isClosed: false);
            for (var i = 1; i < values.Count; i++)
                pen.LineTo(new Point(first + (i * step), Y(i)), isStroked: true, isSmoothJoin: false);
        }

        stroke.Freeze();
        line.Data = stroke;

        if (fill is null) return;

        // The area under the line, closed off the bottom of the box.
        var under = new StreamGeometry();
        using (var pen = under.Open())
        {
            pen.BeginFigure(new Point(first, height + 2), isFilled: true, isClosed: true);
            for (var i = 0; i < values.Count; i++)
                pen.LineTo(new Point(first + (i * step), Y(i)), isStroked: false, isSmoothJoin: false);
            pen.LineTo(new Point(first + ((values.Count - 1) * step), height + 2), isStroked: false, isSmoothJoin: false);
        }

        under.Freeze();
        fill.Data = under;

        double Y(int i) => Inset + ((1 - Math.Clamp(values[i] / max, 0, 1)) * usable);
    }

    /// <summary>
    /// A meter, as two star-width columns rather than a width in pixels.
    ///
    /// It used to be a width, computed from the track's ActualWidth. That is zero
    /// until WPF has laid the page out, so every bar on this page was empty on the
    /// frame it first appeared and filled a second later on the next tick — which
    /// is half of what made the old page look broken on open. Columns are resolved
    /// by the layout pass itself, so the bar is right the first time it is drawn
    /// and stays right through a resize with nothing to recompute.
    /// </summary>
    private static void SetBar(ColumnDefinition filled, ColumnDefinition rest, double percent)
    {
        var value = Math.Clamp(percent, 0, 100);
        filled.Width = new GridLength(value, GridUnitType.Star);
        rest.Width = new GridLength(100 - value, GridUnitType.Star);
    }

    /// <summary>
    /// Assigning Text invalidates measure whether or not the string changed, and on
    /// a page with twenty live readouts ticking every second most of them have not.
    /// An empty string collapses the block, so a line with nothing to say takes no
    /// room rather than leaving a gap.
    /// </summary>
    private static void Announce(UIElement element)
    {
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;

        var peer = UIElementAutomationPeer.FromElement(element)
                   ?? UIElementAutomationPeer.CreatePeerForElement(element);

        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void Set(TextBlock block, string text)
    {
        if (!string.Equals(block.Text, text, StringComparison.Ordinal)) block.Text = text;

        var wanted = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (block.Visibility != wanted) block.Visibility = wanted;
    }

    /// <summary>
    /// Four tiles side by side need about 180 px each to say anything. The window
    /// goes down to 820 px wide, which leaves this page about 500, so the row folds
    /// to two rather than squeezing.
    ///
    /// It never folds to one. The tiles are a uniform grid, so every cell is as tall
    /// as the tallest — in a single column that is four cards the height of the heat
    /// tile, most of them empty, and a page you scroll past rather than read.
    /// </summary>
    private void Relayout()
    {
        var width = ActualWidth;
        var columns = width >= 700 ? 4 : 2;

        if (columns != _columns)
        {
            _columns = columns;
            Tiles.Columns = columns;
        }

        // The graphs are sized by the layout, so they have to be redrawn when it
        // changes; nothing else here depends on width.
        DrawSpark(CpuGraphHost, CpuLine, CpuFill, _cpu, 100);
        DrawSpark(MemGraphHost, MemLine, null, _memory, 100);
        DrawSpark(NetGraphHost, NetLine, null, _network, Math.Max(_network.Max(), 256 * 1024));
    }

    private static string Describe(TimeSpan span) =>
        span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h"
        : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes}m"
        : $"{span.Minutes}m";

    /// <summary>
    /// The app window throws away the views of pages it is not showing. Without
    /// this, a background sensor read begun a moment before would still be holding
    /// this page alive and would still post back to a dispatcher for it.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Pause();
    }
}
