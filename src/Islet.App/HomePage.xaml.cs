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
using Islet.Shared;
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
/// t=0 is processor load, because a rate needs two samples; for a quarter of a second
/// the page shows the average since Windows started, which it says it is, and which
/// stays afterwards as the line to compare the last minute with.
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
    internal sealed record HeatSample(
        IReadOnlyList<TemperatureReading> Readings,
        FanReadings? Fans,
        BatteryReading? Battery);

    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _firstSample;
    private readonly History _cpu = new(Window);
    private readonly History _memory = new(5);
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

    /// <summary>The processor since Windows started, as a percentage. Read once: it moves by less than anybody could see.</summary>
    private readonly double? _average;

    private readonly Dictionary<string, RunningRow> _running = [];
    private string _starters = "?";

    private sealed record RunningRow(Grid Face, TextBlock Title, TextBlock Detail, StackPanel Buttons)
    {
        /// <summary>What the buttons do now. They are looked up here when pressed, as they change under the same button.</summary>
        internal IReadOnlyList<RunningAction> Actions { get; set; } = [];
    }

    public HomePage(Settings settings, ModuleHost host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        _settings = settings;
        _host = host;

        InitializeComponent();
        PageText.Translate(this);

        EnableFansButton.Click += (_, _) => StartFans();
        AllFeatures.Click += (_, _) => Open(PageIds.Features);
        _host.StateChanged += OnModuleChanged;
        _average = ProcessorSinceStart.Percent();
        BelowAverage.Height = new GridLength(_average ?? 0, GridUnitType.Star);
        AboveAverage.Height = new GridLength(100 - (_average ?? 0), GridUnitType.Star);
        CountModules();
        ShowPinned();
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

        ShowRunning();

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
        var average = _average is { } since ? Tr($"{since:0}% on average since Windows started") : "";

        // Until there is a rate, the largest number on the card is the average, and the
        // line under the graph says that is what it is.
        Set(CpuValue, _cpuKnown ? $"{_cpu.Latest:0}%" : _average is { } first ? $"{first:0}%" : "");
        Set(CpuPeak, _cpu.Count < 3 ? "" : Tr($"peak {_cpu.Max():0}%"));
        Set(CpuSpan, string.Join(" · ", ((string[])[
            _cpu.Count < 3 ? "" : _cpu.Count < Window ? Plural(_cpu.Count, $"last {_cpu.Count} second", $"last {_cpu.Count} seconds") : Tr("last minute"),
            average]).Where(s => s.Length > 0)));

        DrawSpark(CpuGraphHost, CpuLine, CpuFill, _cpu, 100);
    }

    private void ShowMemory(SystemSnapshot system)
    {
        Set(MemValue, $"{system.MemoryPercent:0}%");

        // The number people act on is the headroom, not the share used.
        var free = SystemStats.FormatBytes(system.MemoryTotalBytes - system.MemoryUsedBytes);
        var total = SystemStats.FormatBytes(system.MemoryTotalBytes);
        Set(MemNote, Tr($"{free} free of {total}"));
        SetBar(MemUsedColumn, MemFreeColumn, system.MemoryPercent);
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
            Set(DiskNote, Tr("Windows would not report free space."));
            SetBar(DiskUsedColumn, DiskFreeColumn, 0);
            return;
        }

        var used = (disk.TotalBytes - disk.FreeBytes) * 100.0 / disk.TotalBytes;
        Set(DiskValue, $"{used:0}%");
        Set(DiskNote, Tr($"{SystemStats.FormatBytes(disk.FreeBytes)} free on {disk.Drive}"));
        SetBar(DiskUsedColumn, DiskFreeColumn, used);
    }

    private void ShowNetwork(NetworkSnapshot net)
    {
        // No adapter up at all is not a quiet network, and 0 KB/s cannot say the
        // difference. Wi-Fi off, cable out, or every adapter disabled: say so.
        if (!net.HasLink)
        {
            Set(NetValue, "");
            Set(NetNote, Tr("Nothing is connected."));
            Set(NetSub, "");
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
            ShowPowerTile(Visibility.Collapsed);
            return;
        }

        ShowPowerTile(Visibility.Visible);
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

    /// <summary>With it or without it, the row of tiles is as wide as the page.</summary>
    private void ShowPowerTile(Visibility visibility)
    {
        if (PowerTile.Visibility == visibility) return;
        PowerTile.Visibility = visibility;
        Relayout();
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
                ShowHeat(sample, MachineQuestions.FanSpeedIsReliableHere);
            });
        }, CancellationToken.None);
    }

    /// <summary>Internal so that a check can show what a PC without any of these readings shows.</summary>
    internal void ShowHeat(HeatSample sample, bool fansCanBeTrusted)
    {
        var live = sample.Readings.Where(r => r.HasValue).ToList();

        if (live.Count == 0)
        {
            HeatValue.Visibility = Visibility.Collapsed;
            Set(HeatNote, "No temperatures without administrator.");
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

        ShowFans(sample.Fans, fansCanBeTrusted);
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

    private void ShowFans(FanReadings? fans, bool trusted)
    {
        if (!trusted)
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

        // One button, rather than the paragraph of explanation that used to take up a
        // third of the card. That lives on the button's tooltip, where it is available
        // and not in the way.
        Set(FanLine, "");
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
    //  What is running, and what was pinned                                 //
    // ===================================================================== //

    /// <summary>
    /// Once a second, and it touches only what is different. The rows are kept while what
    /// they are about goes on, so a button is not replaced under somebody's finger or
    /// under the keyboard.
    /// </summary>
    private void ShowRunning()
    {
        var now = RunningNow.Read(_host, _settings, Open);

        foreach (var gone in _running.Keys.Except(now.Select(r => r.Id)).ToList())
        {
            RunningRows.Children.Remove(_running[gone].Face);
            _running.Remove(gone);
        }

        foreach (var item in now)
        {
            if (!_running.TryGetValue(item.Id, out var row))
            {
                _running[item.Id] = row = MakeRow(item);
                RunningRows.Children.Add(row.Face);
            }

            Set(row.Title, item.Title);
            Set(row.Detail, item.Detail);

            var same = row.Actions.Select(a => a.Label).SequenceEqual(item.Actions.Select(a => a.Label));
            row.Actions = item.Actions;
            if (!same || row.Buttons.Children.Count == 0) MakeButtons(row, item);
        }

        NothingRunning.Visibility = now.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Starters.Visibility = NothingRunning.Visibility;
        if (now.Count == 0) ShowStarters();
    }

    private static RunningRow MakeRow(Running item)
    {
        var glyph = new TextBlock
        {
            Text = item.Glyph, FontFamily = Glyphs, FontSize = 16, Width = 28,
            VerticalAlignment = VerticalAlignment.Center,
        };
        glyph.SetResourceReference(ForegroundProperty, "Accent");

        var title = Look.Text("");
        title.FontWeight = FontWeights.SemiBold;
        var detail = Look.Hint("");
        detail.Margin = new Thickness(0);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, detail } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var face = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(words, 1);
        Grid.SetColumn(buttons, 2);
        face.Children.Add(glyph);
        face.Children.Add(words);
        face.Children.Add(buttons);
        return new RunningRow(face, title, detail, buttons);
    }

    private void MakeButtons(RunningRow row, Running item)
    {
        row.Buttons.Children.Clear();
        for (var i = 0; i < item.Actions.Count; i++)
        {
            var which = i;
            row.Buttons.Children.Add(Small(item.Actions[i].Label, item.Actions[i].Spoken, () =>
            {
                if (which < row.Actions.Count) Do(row.Actions[which]);
            }));
        }

        // Nothing to press here means it is done on the module's own page.
        if (item.Actions.Count == 0 && item.Module is { } module)
            row.Buttons.Children.Add(Small(Tr("Open", "button"), Tr($"Open {module.Name}"), () => Open(module.Id)));
    }

    private void Do(RunningAction action)
    {
        if (action.Confirm is { } question
            && MessageBox.Show(System.Windows.Window.GetWindow(this)!, question, "Islet", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        try
        {
            action.Run();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            Log.Write($"Home: '{action.Spoken}' failed: {ex.Message}");
        }

        ShowRunning();
    }

    private void ShowStarters()
    {
        var starters = RunningNow.Starters(_host, Open);
        var words = string.Join('|', starters.Select(s => s.Label));
        if (words == _starters) return;

        _starters = words;
        Starters.Children.Clear();
        foreach (var starter in starters)
        {
            var button = Small(starter.Label, starter.Spoken, () => Do(starter));
            button.Margin = new Thickness(0, 0, 8, 8);
            Starters.Children.Add(button);
        }
    }

    /// <summary>The features that were pinned in the sidebar, in the same order.</summary>
    internal void ShowPinned()
    {
        PinnedRow.Children.Clear();
        foreach (var id in Theme.Options.Favourites)
        {
            if (_host.Modules.FirstOrDefault(m => m.Id == id) is not { } module) continue;

            var glyph = new TextBlock
            {
                Text = ModuleCatalogue.GlyphOf(module), FontFamily = Glyphs, FontSize = 14,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            glyph.SetResourceReference(ForegroundProperty, "Accent");
            var button = Small("", Tr($"{module.Name}, open its page"), () => Open(module.Id));
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { glyph, new TextBlock { Text = module.Name, VerticalAlignment = VerticalAlignment.Center } },
            };
            button.Margin = new Thickness(0, 0, 8, 8);
            PinnedRow.Children.Add(button);
        }

        NothingPinned.Visibility = PinnedRow.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnModuleChanged(IModule module) => Dispatcher.BeginInvoke(CountModules);

    private void CountModules()
    {
        if (_disposed) return;

        var on = _host.Modules.Count(m => _host.IsRunning(m.Id));
        var all = _host.Modules.Count;
        AllFeatures.Content = Plural(all, $"{on} of {all} feature on", $"{on} of {all} features on");
        AutomationProperties.SetName(AllFeatures, Plural(all, $"{on} of {all} feature on. See it.", $"{on} of {all} features on. See them all."));
    }

    private static Button Small(string label, string spoken, Action click)
    {
        var button = Look.Button(label, spoken, click);
        button.Padding = new Thickness(11, 5, 11, 5);
        return button;
    }

    private static readonly System.Windows.Media.FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static void Open(string page)
    {
        if (Application.Current?.MainWindow is MainWindow window) window.Reveal(page);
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
    /// Four tiles side by side need about 170 px each to say anything. The window
    /// goes down to 820 px wide, which leaves this page about 500, so the row folds
    /// to two rather than squeezing.
    ///
    /// It never folds to one, which would be four cards with most of their width empty,
    /// and a page you scroll past rather than read.
    /// </summary>
    private void Relayout()
    {
        var width = ActualWidth;
        var beside = width >= 700;
        var columns = !beside ? 2 : PowerTile.Visibility == Visibility.Visible ? 4 : 3;

        if (columns != _columns)
        {
            _columns = columns;
            Tiles.Across = columns;

            // The pairs of cards above them go one under the other at the same width.
            HeatColumn.Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(HeatTile, beside ? 1 : 0);
            Grid.SetRow(HeatTile, beside ? 0 : 1);
            ProcessorCard.Margin = new Thickness(0, 0, beside ? 12 : 0, 12);
            PinnedColumn.Width = beside ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(PinnedCard, beside ? 1 : 0);
            Grid.SetRow(PinnedCard, beside ? 0 : 1);
            RunningCard.Margin = new Thickness(0, 0, beside ? 12 : 0, 12);
        }

        // The graphs are sized by the layout, so they have to be redrawn when it
        // changes; nothing else here depends on width.
        DrawSpark(CpuGraphHost, CpuLine, CpuFill, _cpu, 100);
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
        _host.StateChanged -= OnModuleChanged;

        Pause();
    }
}
