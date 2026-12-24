// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using Islet.Core;

namespace Islet.Modules.Power;

/// <summary>Where the electricity comes from. A seam, so the checks can pull the cable out.</summary>
internal interface ICable : IDisposable
{
    bool HasBattery { get; }

    PowerSource Read();

    /// <summary>
    /// Something may have changed. Raised on the thread that called <see cref="Listen"/>.
    /// Nothing is listened for before then.
    /// </summary>
    event Action? Changed;

    void Listen();
}

/// <summary>
/// Decides when battery mode is on: which cable changes count, and what a person asking
/// for it by hand means.
///
/// By hand lasts until the cable next changes. Somebody who switches it off on a train has
/// it off for the rest of that journey, and the next time the laptop is unplugged it comes
/// on again without being asked. Anything longer would be a switch they had forgotten.
/// </summary>
internal sealed class BatteryWatch : IDisposable
{
    /// <summary>
    /// How long a change has to last. A loose cable makes and breaks several times a second,
    /// and each one would otherwise dim the screen and stop modules.
    /// </summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    private readonly ICable _cable;
    private readonly IDelay _delay;
    private readonly BatteryMode _mode;
    private readonly Func<PowerOptions> _options;

    /// <summary>The last reading that lasted.</summary>
    private PowerSource? _settled;

    /// <summary>The reading being waited on.</summary>
    private PowerSource? _pending;

    private bool? _byHand;
    private bool _disposed;

    internal BatteryWatch(ICable cable, IDelay delay, BatteryMode mode, Func<PowerOptions> options)
    {
        _cable = cable;
        _delay = delay;
        _mode = mode;
        _options = options;

        _cable.Changed += Look;
        _cable.Listen();

        // Through the same wait as any other change, which also gives every other module
        // time to have started before one of them is asked to stop.
        Look();
    }

    /// <summary>Battery mode came on or went off.</summary>
    internal event Action? Changed;

    internal bool CanBeUsed => _cable.HasBattery && _options().AnythingTicked;

    private void Look()
    {
        if (_disposed) return;

        var now = _cable.Read();
        if (now == PowerSource.Unknown) return;

        if (now == _settled)
        {
            _pending = null;
            _delay.Cancel();
            return;
        }

        // Windows also calls when the charge changes. That is not a new cable, and must not
        // start the wait again.
        if (now == _pending) return;

        _pending = now;
        _delay.Start(Settle, OnSettled);
    }

    private void OnSettled()
    {
        _pending = null;
        if (_disposed) return;

        var now = _cable.Read();
        if (now == PowerSource.Unknown || now == _settled) return;

        // The first reading is not a change of cable.
        if (_settled is not null) _byHand = null;
        _settled = now;
        Decide();
    }

    /// <summary>What the command palette and the page ask for.</summary>
    internal void Turn(bool on)
    {
        _byHand = on;
        Decide();
    }

    /// <summary>The settings were edited.</summary>
    internal void OptionsChanged()
    {
        var was = _mode.IsOn;
        Decide();
        if (was && _mode.IsOn)
        {
            _mode.Change(_options(), OnMains);
            Changed?.Invoke();
        }
    }

    private bool OnMains => _cable.Read() == PowerSource.Mains;

    private void Decide()
    {
        var wanted = CanBeUsed && (_byHand ?? _settled == PowerSource.Battery);
        if (wanted == _mode.IsOn) return;

        if (wanted) _mode.Enter(_options(), OnMains);
        else _mode.Leave();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _delay.Cancel();
        _cable.Changed -= Look;
        _cable.Dispose();
        _mode.Leave();
    }
}
