// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Asks the attached devices how they are doing, rarely, and says so once when one
/// of them is nearly out.
///
/// The plumbing only: <see cref="DeviceBatteries"/> does the asking and
/// <see cref="BatteryWarner"/> decides what is worth saying.
///
/// Five minutes by default, and the first poll is a quarter of a minute after the
/// island appears rather than during startup. A battery that is about to run out has
/// been about to run out for an hour; there is no version of this feature that needs
/// to be quick, and every second of poll interval is a second of a laptop not waking
/// up to walk a device list.
/// </summary>
internal sealed class DeviceBatteryWatcher : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly BatteryWarner _warner;
    private readonly Action<IslandNotice> _post;
    private readonly Action<IReadOnlyList<string>> _rememberWarned;
    private readonly int _threshold;

    private bool _polling;
    private bool _stopped;

    internal DeviceBatteryWatcher(
        int threshold,
        TimeSpan interval,
        IEnumerable<string> alreadyWarned,
        Dispatcher dispatcher,
        Action<IslandNotice> post,
        Action<IReadOnlyList<string>> rememberWarned)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);

        _threshold = threshold;
        _post = post;
        _rememberWarned = rememberWarned;
        _warner = new BatteryWarner(threshold, alreadyWarned);

        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = interval,
        };
        _timer.Tick += (_, _) => Poll();
    }

    /// <summary>How many warnings have gone out. For the checks and the log.</summary>
    internal int Warned { get; private set; }

    internal void Start()
    {
        _timer.Start();

        // The first poll is deliberately not now. Startup is the one time in a day
        // when the machine is busy and nobody is looking at the island, and a device
        // enumeration there would be paid for in the number this module is judged on.
        var first = new DispatcherTimer(DispatcherPriority.ApplicationIdle, _timer.Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(15),
        };
        first.Tick += (_, _) =>
        {
            first.Stop();
            Poll();
        };
        first.Start();
    }

    public void Dispose()
    {
        _stopped = true;
        _timer.Stop();
    }

    private void Poll()
    {
        if (_stopped || _polling) return;

        _polling = true;
        _ = PollAsync();
    }

    private async Task PollAsync()
    {
        try
        {
            // The device walk is a couple of hundred SetupAPI calls. Off the UI
            // thread, awaited rather than waited on — see the Watch module's notes
            // on what blocking inside a dispatcher does.
            var devices = await Task.Run(DeviceBatteries.Read).ConfigureAwait(true);

            if (_stopped) return;

            var warn = _warner.Examine(devices);

            foreach (var device in warn)
            {
                Warned++;
                Log.Write($"island: {device.Name} battery is at {device.Percent}%");

                // Segoe's Battery1: the one with a sliver left in it. Battery0 is
                // empty, which is a different and later thing to say.
                _post(new IslandNotice(
                    "\uE851",
                    device.Name,
                    "Battery " + device.Percent.ToString(CultureInfo.CurrentCulture) + "% — nearly out"));
            }

            // Written back only when it actually changed, which is a handful of times
            // in the life of a battery rather than every five minutes forever.
            if (_warner.LedgerChanged) _rememberWarned(_warner.Warned);
        }
        catch (Exception ex)
        {
            Log.Write($"island: device battery poll failed: {ex}");
        }
        finally
        {
            _polling = false;
        }
    }

    /// <summary>
    /// What the settings page says about this machine, read on demand.
    ///
    /// Worth having because the honest answer on most desktops is "nothing here
    /// reports a battery", and a switch that appears to do nothing is worse than one
    /// that says why.
    /// </summary>
    internal static string DescribeWhatIsAttached()
    {
        var devices = DeviceBatteries.Read();

        if (devices.Count == 0)
            return "No attached device reports a battery level right now. Most wired devices never do.";

        return "Reporting now: " + string.Join(", ",
            devices.Select(d => $"{d.Name} ({d.Percent.ToString(CultureInfo.CurrentCulture)}%)"));
    }

    /// <summary>The threshold this watcher was built with, for the log line.</summary>
    internal int Threshold => _threshold;
}
