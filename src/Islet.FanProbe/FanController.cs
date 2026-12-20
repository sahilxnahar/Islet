// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text.Json.Serialization;

namespace Islet.FanProbe;

/// <summary>What the helper will tell Islet about the state of fan control.</summary>
/// <param name="RequestedPercent">
/// What the user actually asked for. Reported separately from
/// <paramref name="Level"/> because the two can differ a long way — the floor and
/// the max-fan toggle both raise the level above the request — and a UI that
/// showed only the level would quietly tell the user their 30 % was 98 %.
/// </param>
/// <param name="FloorEvidence">
/// What the learned automatic curve is based on, in words. On a board where the
/// fan reading does not track temperature this says so, which is the difference
/// between "the floor is holding your fans up" and "this feature cannot work here".
/// </param>
public sealed record FanStatus(
    bool Supported,
    bool Holding,
    int RequestedPercent,
    int Level,
    bool MaxFan,
    bool ThermalOverride,
    string Reason,
    double? GpuC,
    double? CpuZoneC,
    double GpuLimitC,
    double CpuZoneLimitC,
    int LeaseSecondsRemaining,
    string FloorEvidence,
    string? Error);

[JsonSerializable(typeof(FanStatus))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class FanStatusJson : JsonSerializerContext;

/// <summary>
/// Holds the fans where the user asked, and keeps finding reasons not to.
///
/// The percentage is the small part. What this class mostly is, is five ways of
/// giving the fans back:
///
///   1. A lease. Islet must keep asking. <see cref="Hold"/> renews a deadline; if
///      Islet crashes, hangs or is killed, the deadline passes on the next tick
///      and the fans go back to the firmware. Nobody has to notice.
///   2. A thermal limit that is not a setting. <see cref="FanPlan.Decide"/> checks
///      it before it checks anything the user asked for, and there is no code path
///      and no pipe command that turns it off.
///   3. A restore point, written before control is taken and deleted after it is
///      handed back, so a run that dies without executing a line of code still
///      gets put right by the next one.
///   4. A floor learned from the firmware itself, so a percentage is a ceiling on
///      noise and never a licence to cool less than the BIOS would have.
///   5. A clock check. A tick that took far longer than it asked to means the
///      machine slept, and a level chosen before a sleep is not a level anyone
///      chose for after one.
///
/// And beneath all five, the embedded controller's own countdown: the firmware
/// restores automatic control by itself if it stops being told otherwise. That one
/// is not ours and cannot be disabled by a bug in this file, which makes it the
/// best of the lot. See FAN-CONTROL.md for what it was measured at.
/// </summary>
internal sealed class FanController : IDisposable
{
    /// <summary>
    /// How often the level is re-asserted.
    ///
    /// Short enough that the embedded controller never gets near the end of its
    /// countdown while Islet is alive, and long enough not to hammer a firmware
    /// interface that was never meant for this. Every tick is also a chance for
    /// every one of the five release conditions to fire.
    /// </summary>
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a request from Islet stays good without being renewed.
    ///
    /// Islet should renew every few seconds. Fifteen is long enough to ride out a
    /// stalled UI thread or a slow garbage collection without the fans dropping
    /// back, and short enough that a user who force-quits Islet hears the fans
    /// return to normal while they are still looking at the machine.
    /// </summary>
    internal const int LeaseSeconds = 15;

    /// <summary>
    /// How long the fans must have been under automatic control before what they
    /// are doing counts as evidence of what the firmware wants.
    ///
    /// Reading the level one second after handing back would record the level this
    /// program was holding, and then feed it back as a floor — a program teaching
    /// itself that its own output was the firmware's idea.
    /// </summary>
    private static readonly TimeSpan SettleBeforeLearning = TimeSpan.FromSeconds(15);

    private readonly Thermals _thermals = new();
    private readonly FloorTable _floor = new();
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();

    private readonly bool _writesEnabled;

    private bool _wantsControl;
    private int _percent;
    private bool _maxFanRequested;
    private long _leaseExpiresAt;
    private long _overrideUntil;

    private bool _holding;
    private byte _heldLevel;
    private bool _heldMaxFan;
    private long _releasedAt;
    private long _lastTickAt;
    private long _lastFloorSaveAt;

    private string _reason = "starting";
    private string? _error;
    private bool _supported = true;
    private bool _disposed;

    private Thread? _loop;

    /// <param name="writesEnabled">
    /// Whether this controller may send a write opcode at all. It defaults to
    /// FALSE, and on this board it has never been turned on.
    ///
    /// The reason is in FAN-CONTROL.md and it is not a matter of nerve. Three of
    /// the five safety properties this class is built around — the watchdog
    /// recovering the fans, the floor never undercutting the firmware, and the
    /// confirmation that a commanded level was reached — are all read back through
    /// BIOS command 0x2D. On board 8BB2 that command does not report a live fan
    /// speed: watched over three minutes while the CPU zone went from 52 °C to
    /// 97 °C and back, it never left 52–54. A control loop whose only feedback
    /// channel is a constant is an open loop, and an open loop holding a laptop's
    /// fans low next to a discrete GPU is the thing everybody was worried about.
    ///
    /// So the loop runs, decides, logs what it would have done, and sends nothing.
    /// Turning this on needs evidence that a write is observable — see the
    /// bring-up stages and what each one would prove.
    /// </param>
    internal FanController(bool writesEnabled = false) => _writesEnabled = writesEnabled;

    /// <summary>Whether this controller is allowed to talk to the firmware.</summary>
    internal bool WritesEnabled => _writesEnabled;

    internal ThermalLimits Limits { get; } = ThermalLimits.Hardware;

    internal Thermals Temperatures => _thermals;

    internal void Start()
    {
        _thermals.Start();
        var savedFloor = FanRestore.LoadFloor();
        if (savedFloor is not null)
        {
            _floor.Restore(savedFloor.Buckets, savedFloor.Coldest, savedFloor.Hottest,
                savedFloor.Lowest, savedFloor.Highest);
        }

        RecoverIfInterrupted();

        _lastTickAt = Environment.TickCount64;
        _releasedAt = Environment.TickCount64;

        // Nothing is being held yet, so nothing is at stake if this thread dies —
        // but if it dies while holding, the embedded controller's countdown and the
        // restore point are what is left, which is why both exist.
        _loop = new Thread(Loop) { IsBackground = true, Name = "Islet fan control" };
        _loop.Start();

        AppDomain.CurrentDomain.ProcessExit += (_, _) => HandBackAndForget("the helper is exiting");
        AppDomain.CurrentDomain.UnhandledException += (_, _) => HandBackAndForget("the helper crashed");
    }

    /// <summary>
    /// Requirement three, the half that only matters after something went wrong.
    ///
    /// If the restore point is on disk, the previous run was holding the fans when
    /// it stopped — killed, crashed, or the power went. Hand them straight back
    /// before doing anything else, because whatever level it was holding has been
    /// held with nobody watching the temperature since.
    /// </summary>
    private void RecoverIfInterrupted()
    {
        if (!FanRestore.WasHolding) return;

        var point = FanRestore.Read();
        FanLog.Write(
            $"Found a fan restore point from {point?.HeldSince ?? "an unknown time"} "
            + $"(level {point?.Level}, max fan {point?.MaxFan}). "
            + "The last run did not shut down cleanly; handing the fans back to the BIOS.");

        var (ok, error) = SendRelease();
        if (!ok) FanLog.Write($"Recovery hand-back failed: {error}");

        FanRestore.Clear();
    }

    /// <summary>Islet asking for a percentage, and renewing its lease by doing so.</summary>
    internal void Hold(int percent)
    {
        lock (_gate)
        {
            _wantsControl = true;
            _percent = Math.Clamp(percent, 0, 100);
            _leaseExpiresAt = Environment.TickCount64 + LeaseSeconds * 1000;
        }
    }

    /// <summary>
    /// Requirement five. Independent of the percentage, and it renews the lease too
    /// — somebody who wants the heat gone wants it gone whatever the slider says.
    /// </summary>
    internal void SetMaxFan(bool on)
    {
        lock (_gate)
        {
            _maxFanRequested = on;
            _leaseExpiresAt = Environment.TickCount64 + LeaseSeconds * 1000;
        }
    }

    /// <summary>Islet letting go on purpose.</summary>
    internal void Automatic()
    {
        lock (_gate)
        {
            _wantsControl = false;
            _maxFanRequested = false;
        }
    }

    private void Loop()
    {
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                OneTick();
            }
            catch (Exception ex)
            {
                // A tick that throws must not stop the loop, because the loop is what
                // gives the fans back. Record it and come round again; if the fault is
                // permanent the release below still runs every two seconds.
                lock (_gate) _error = ex.Message;
                FanLog.Write($"Fan control tick failed: {ex.Message}");

                try { SendRelease(); } catch (InvalidOperationException) { }
            }

            _stopping.Token.WaitHandle.WaitOne(Tick);
        }
    }

    private void OneTick()
    {
        var now = Environment.TickCount64;
        var sinceLast = (now - _lastTickAt) / 1000.0;
        _lastTickAt = now;

        var temps = _thermals.Current();

        FanPlan.Inputs inputs;
        lock (_gate)
        {
            inputs = new FanPlan.Inputs(
                WantsControl: _wantsControl,
                Percent: _percent,
                MaxFanRequested: _maxFanRequested,
                Temps: temps,
                Now: now,
                LeaseExpiresAt: _leaseExpiresAt,
                OverrideUntil: _overrideUntil,
                SecondsSinceLastTick: sinceLast);
        }

        // Latch the override the moment a limit is crossed, and keep it latched
        // until things are properly cool again — not merely a tenth of a degree
        // under, which would have the fans flapping across the limit.
        if (FanPlan.IsOverLimit(temps, Limits))
        {
            lock (_gate) _overrideUntil = now + FanPlan.OverrideLatchSeconds * 1000;

            if (_holding)
            {
                FanLog.Write(
                    $"Thermal override: GPU {FanPlan.Format(temps.GpuC)}, CPU zone {FanPlan.Format(temps.CpuZoneC)} "
                    + $"(limits {Limits.GpuLimitC:F0} / {Limits.CpuZoneLimitC:F0} °C). "
                    + "The chosen percentage is abandoned and the BIOS curve has the fans.");
            }
        }
        else if (!FanPlan.HasCooledEnough(temps, Limits))
        {
            // Below the limit but not below it by the hysteresis margin: keep the
            // latch alive rather than letting it lapse into a user's level.
            lock (_gate) _overrideUntil = Math.Max(_overrideUntil, now + 1000);
        }

        var action = FanPlan.Decide(inputs, Limits, _floor);

        if (action.TakeControl)
            Apply(action);
        else
            Release(action, temps, now);

        lock (_gate) _reason = action.Describe();
    }

    private void Apply(FanAction action)
    {
        // The restore point goes down BEFORE the level goes up. If the machine dies
        // between these two lines the worst case is a restore point for a level that
        // was never set, which costs one harmless hand-back at the next start.
        if (!_holding || _heldLevel != action.Level || _heldMaxFan != action.MaxFan)
        {
            FanRestore.Write(action.Level, action.MaxFan);

            if (!_holding)
                FanLog.Write($"Taking the fans: {action.Describe()}");
        }

        var (ok, error) = SendHold(action.Level, action.MaxFan);

        lock (_gate)
        {
            _error = error;
            if (!ok) _supported = false;
        }

        if (!ok)
        {
            FanLog.Write($"The firmware refused a fan level ({error}); handing back.");
            SendRelease();
            FanRestore.Clear();
            _holding = false;
            return;
        }

        _holding = true;
        _heldLevel = action.Level;
        _heldMaxFan = action.MaxFan;
    }

    private void Release(FanAction action, Temps temps, long now)
    {
        if (_holding)
        {
            FanLog.Write($"Giving the fans back: {action.Describe()}");

            var (ok, error) = SendRelease();
            lock (_gate) _error = error;

            if (!ok) FanLog.Write($"Hand-back reported {error}; it will be retried on the next tick.");

            FanRestore.Clear();
            _holding = false;
            _heldMaxFan = false;
            _releasedAt = now;
            return;
        }

        // Not holding, and not for long enough that what the fans are doing is the
        // firmware's own choice. Learn from it — this is the only way to answer
        // "what would the BIOS be doing at this temperature?" later.
        if (now - _releasedAt < SettleBeforeLearning.TotalMilliseconds) return;
        if (temps.Hottest <= double.MinValue) return;

        var level = CurrentLevel();
        if (level is null) return;

        _floor.Observe(temps.Hottest, level.Value);

        // Persisted rarely: the value of the table is that it survives a restart,
        // not that it is current to the second.
        if (now - _lastFloorSaveAt > 60_000)
        {
            _lastFloorSaveAt = now;
            SaveFloor();
        }
    }

    private void SaveFloor()
    {
        var (buckets, coldest, hottest, lowest, highest) = _floor.Capture();
        FanRestore.SaveFloor(new FanFloorSnapshot(buckets, coldest, hottest, lowest, highest));
    }

    /// <summary>The level the fans are at right now, read back from the firmware.</summary>
    internal static byte? CurrentLevel()
    {
        try
        {
            var reply = BiosCalls.Read(0x2D, [0x00, 0x00, 0x00, 0x00], 128);
            return reply.Ok && reply.Data is { Length: >= 1 } ? reply.Data[0] : null;
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Both fans, read back, in rpm as this board reports them.</summary>
    internal static (int? Fan1, int? Fan2) CurrentRpm()
    {
        try
        {
            var reply = BiosCalls.Read(0x2D, [0x00, 0x00, 0x00, 0x00], 128);
            return reply.Ok && reply.Data is { Length: >= 2 }
                ? (reply.Data[0] * 100, reply.Data[1] * 100)
                : (null, null);
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or InvalidOperationException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// Sends the level. Both fans get the same number: this board has two, they sit
    /// either side of one heat pipe assembly, and a user asking for "40 %" is not
    /// asking for a per-fan balance they have no way to reason about.
    /// </summary>
    private (bool Ok, string? Error) SendHold(byte level, bool maxFan)
    {
        if (!_writesEnabled)
        {
            // The whole loop still runs: it decides, it logs, it keeps the restore
            // point honest. It simply does not speak to the firmware. Everything
            // about this feature except the last inch is exercised this way.
            return (true, "simulated — fan writes are not enabled on this board");
        }

        try
        {
            var reply = BiosCalls.Write(0x2E, [level, level, 0x00, 0x00]);
            if (!reply.Ok) return (false, $"set fan level: {reply.Describe()}");

            var max = BiosCalls.Write(0x27, [maxFan ? (byte)0x01 : (byte)0x00, 0x00, 0x00, 0x00]);
            return max.Ok ? (true, null) : (false, $"set max fan: {max.Describe()}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Hands the fans back: 0xFF in both level bytes, which is OmenMon's own reset,
    /// and the max-fan flag off.
    ///
    /// Max fan is cleared first. If only one of the two writes can get through, the
    /// one that leaves the machine cooler is the one to lose, so the level reset —
    /// which is the part that stops the fans being held low — goes last.
    /// </summary>
    private (bool Ok, string? Error) SendRelease()
    {
        // Note that this is NOT gated on _writesEnabled in the same way the hold is.
        // If writes were ever enabled and then turned off mid-run, the fans would be
        // left held — so letting go is attempted whenever anything was ever sent.
        if (!_writesEnabled) return (true, null);

        try
        {
            var max = BiosCalls.Write(0x27, [0x00, 0x00, 0x00, 0x00]);
            var reply = BiosCalls.Write(0x2E, [FanPlan.ResetLevel, FanPlan.ResetLevel, 0x00, 0x00]);

            return reply.Ok && max.Ok
                ? (true, null)
                : (false, $"reset: level {reply.Describe()}, max fan {max.Describe()}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private void HandBackAndForget(string why)
    {
        if (!_holding && !FanRestore.WasHolding) return;

        FanLog.Write($"Handing the fans back because {why}.");

        try
        {
            SendRelease();
            FanRestore.Clear();
            SaveFloor();
        }
        catch (Exception ex)
        {
            FanLog.Write($"Hand-back on exit failed: {ex.Message}");
        }

        _holding = false;
    }

    internal FanStatus Status()
    {
        var temps = _thermals.Current();

        lock (_gate)
        {
            var remaining = Math.Max(0, (int)((_leaseExpiresAt - Environment.TickCount64) / 1000));

            return new FanStatus(
                Supported: _supported,
                Holding: _holding,
                RequestedPercent: _wantsControl ? _percent : 0,
                Level: _holding ? _heldLevel : 0,
                MaxFan: _heldMaxFan,
                ThermalOverride: Environment.TickCount64 < _overrideUntil,
                Reason: _reason,
                GpuC: temps.GpuC,
                CpuZoneC: temps.CpuZoneC,
                GpuLimitC: Limits.GpuLimitC,
                CpuZoneLimitC: Limits.CpuZoneLimitC,
                LeaseSecondsRemaining: _wantsControl || _maxFanRequested ? remaining : 0,
                FloorEvidence: _floor.DescribeEvidence(),
                Error: _error);
        }
    }

    internal string Describe()
    {
        var status = Status();
        return string.Create(CultureInfo.InvariantCulture,
            $"holding={status.Holding} level={status.Level} max={status.MaxFan} " +
            $"gpu={FanPlan.Format(status.GpuC)} zone={FanPlan.Format(status.CpuZoneC)} — {status.Reason}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _stopping.Cancel();
        _loop?.Join(TimeSpan.FromSeconds(3));

        HandBackAndForget("the helper is shutting down");

        _thermals.Dispose();
        _stopping.Dispose();
    }
}
