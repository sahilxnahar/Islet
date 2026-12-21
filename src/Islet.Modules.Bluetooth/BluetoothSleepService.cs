// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Microsoft.Win32;
using Islet.Core;

namespace Islet.Modules.Bluetooth;

/// <summary>What the last sleep or wake actually did, for the settings page.</summary>
/// <param name="When">When it happened, so a stale line reads as stale.</param>
public readonly record struct LastRun(DateTimeOffset When, string Summary);

/// <summary>
/// Disconnects the chosen Bluetooth devices when the machine sleeps, and brings
/// back whatever was connected when it wakes.
///
/// <para><b>Why <see cref="SystemEvents.PowerModeChanged"/>.</b> The same reasoning
/// as <c>ClipboardAutoClear</c> in the clipboard module, and deliberately the same
/// mechanism rather than a second one: .NET's <see cref="SystemEvents"/> already
/// keeps a hidden window registered for power broadcasts, and
/// <see cref="PowerModes.Suspend"/> is <c>WM_POWERBROADCAST</c> /
/// <c>PBT_APMSUSPEND</c>, delivered. Registering our own would buy an identical
/// event in exchange for another window, another pair of P/Invokes and some
/// unregister bookkeeping to get wrong on shutdown.</para>
///
/// <para><b>Where this differs from the clipboard's handler, and why.</b> That one
/// marshals to the UI dispatcher, because WPF's clipboard is STA-only. Nothing here
/// is: the Bluetooth API is plain Win32 and is happy on any thread. So the suspend
/// handler does its work on the thread <see cref="SystemEvents"/> raised it on, with
/// no dispatcher round trip — which also means it cannot be defeated by the one
/// failure that handler has to defend against, a UI thread that is already shutting
/// down. The budget below is still there, because the work is now the thing that
/// could be slow rather than the hop to get to it.</para>
///
/// <para><b>What is remembered, and where.</b> The list of devices to restore lives
/// in a field, not a file. Sleeping does not end the process — it freezes it, and
/// hibernation writes it to disk and brings it back — so the field is still there on
/// the other side. The case the field does not survive is Islet being killed while
/// the machine is asleep, and that case costs nothing precisely because the
/// disconnect stored nothing: the devices reconnect the way they always would.
/// A file would be a durability guarantee for a list that is worthless an hour
/// later, and one more place the user's hardware addresses are written down.</para>
/// </summary>
internal sealed class BluetoothSleepService : IDisposable
{
    /// <summary>
    /// The longest the suspend handler may take. Windows gives an application about
    /// two seconds' notice before the machine goes down; past that the suspend
    /// proceeds without us, which is the right outcome — a machine that will not go
    /// to sleep is a far worse bug than a headset that stayed connected.
    /// </summary>
    private static readonly TimeSpan SuspendBudget = TimeSpan.FromMilliseconds(1800);

    private readonly object _gate = new();
    private readonly Func<BluetoothSleepOptions> _options;

    /// <summary>
    /// The devices that were connected at the moment of sleep — and so the devices
    /// to bring back, which is not the same as the devices the user ticked.
    /// </summary>
    private List<string> _wasConnected = [];

    private Timer? _wakeTimer;
    private bool _hooked;

    public BluetoothSleepService(Func<BluetoothSleepOptions> options) => _options = options;

    /// <summary>The last thing this did, for the settings page. Null until it has done something.</summary>
    public LastRun? Last { get; private set; }

    /// <summary>
    /// Whether the power handler is attached. For the checks: a leaked
    /// <see cref="SystemEvents"/> subscription is invisible from outside — the module
    /// looks stopped and goes on disconnecting devices for the life of the process.
    /// </summary>
    internal bool HookedForChecks
    {
        get { lock (_gate) return _hooked; }
    }

    /// <summary>
    /// Attaches the power handler if there is anything to do, and detaches it if
    /// there is not. Called at start-up and whenever settings are saved, so
    /// unticking the last device really does leave nothing hooked.
    /// </summary>
    public void Refresh()
    {
        if (_options().AnythingToDo) Hook();
        else Unhook();
    }

    public void Dispose()
    {
        Unhook();

        lock (_gate)
        {
            _wakeTimer?.Dispose();
            _wakeTimer = null;
            _wasConnected = [];
        }
    }

    // ------------------------------------------------------------------

    private void Hook()
    {
        lock (_gate)
        {
            if (_hooked) return;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _hooked = true;
        }
    }

    private void Unhook()
    {
        lock (_gate)
        {
            if (!_hooked) return;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _hooked = false;
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        switch (e.Mode)
        {
            case PowerModes.Suspend:
                RunWithin(OnSuspend, SuspendBudget);
                break;

            case PowerModes.Resume:
                OnResume();
                break;

            default:
                // StatusChange is the battery or the power plan, and neither is this
                // module's business.
                break;
        }
    }

    /// <summary>
    /// Runs the suspend work on a worker with a deadline, so a Bluetooth call that
    /// hangs delays the machine by under two seconds rather than indefinitely.
    /// Abandoned work is left to finish on its own; by then the radio is going down
    /// and whatever it does is harmless.
    /// </summary>
    private static void RunWithin(Action work, TimeSpan budget)
    {
        using var done = new ManualResetEventSlim(false);

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { work(); }
            catch (Exception ex)
            {
                // A module that throws out of a power handler takes the host's
                // handler list with it, which would break the clipboard's auto-clear
                // as well as this.
                Log.Write($"bluetooth: sleep handler failed ({ex.GetType().Name})");
            }
            finally
            {
                try { done.Set(); }
                catch (ObjectDisposedException) { /* the budget ran out first */ }
            }
        });

        if (!done.Wait(budget))
            Log.Write("bluetooth: did not finish disconnecting before the machine slept");
    }

    private void OnSuspend()
    {
        var options = _options();
        if (!options.AnythingToDo) return;

        // Without services: at suspend the only questions are which address and is
        // it up. The keyboard guard below still works, because a connected device
        // reports its class of device, and an unconfirmed one is skipped whatever
        // the guard has to go on.
        var plan = BluetoothSleepPlanner.PlanSleep(BluetoothRadio.Paired(withServices: false), options);

        var remembered = new List<string>(plan.Disconnect.Count);
        int dropped = 0, alreadyGone = 0, failed = 0;

        foreach (var device in plan.Disconnect)
        {
            switch (BluetoothRadio.Disconnect(device.Id))
            {
                case DisconnectOutcome.Disconnected:
                    dropped++;

                    // Only what we actually dropped is restored. A device we failed
                    // to disconnect does not need bringing back, and recording it
                    // would mean nudging something that never left.
                    remembered.Add(device.Id);
                    break;

                case DisconnectOutcome.AlreadyGone:
                    alreadyGone++;
                    break;

                default:
                    failed++;
                    break;
            }
        }

        lock (_gate) _wasConnected = remembered;

        foreach (var skip in plan.Skipped)
        {
            if (skip.Reason != SkipReason.UnconfirmedInputDevice) continue;

            // Worth a line of its own. Somebody whose keyboard is in the list and is
            // not being disconnected should be able to find out why without guessing.
            Log.Write("bluetooth: skipped a device that identifies as a keyboard or mouse and was never confirmed");
        }

        Note($"slept: {Count(dropped, "disconnected")}" +
             $"{(alreadyGone > 0 ? ", " + Count(alreadyGone, "already off") : "")}" +
             $"{(failed > 0 ? ", " + Count(failed, "failed") : "")}");
    }

    private void OnResume()
    {
        var options = _options();

        List<string> remembered;
        lock (_gate) remembered = _wasConnected;

        if (remembered.Count == 0) return;

        if (!options.ReconnectOnWake)
        {
            lock (_gate) _wasConnected = [];
            Note("woke: leaving devices alone, reconnecting is switched off");
            return;
        }

        // Not immediately. The resume event arrives before the Bluetooth stack is
        // back, and a nudge sent into a radio that is still coming up is a nudge
        // wasted. A one-shot timer rather than a sleeping thread, so nothing is
        // blocked while it waits.
        var delay = TimeSpan.FromSeconds(options.ReconnectDelaySeconds);

        lock (_gate)
        {
            _wakeTimer?.Dispose();
            _wakeTimer = new Timer(_ => Reconnect(), null, delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void Reconnect()
    {
        List<string> remembered;

        lock (_gate)
        {
            remembered = _wasConnected;

            // Taken, not copied: whatever happens below, this list has been used and
            // must not be used again at the next wake.
            _wasConnected = [];
        }

        if (remembered.Count == 0) return;

        try
        {
            var plan = BluetoothSleepPlanner.PlanWake(BluetoothRadio.Paired(withServices: false), remembered);

            var nudged = 0;
            foreach (var device in plan.Reconnect)
            {
                if (BluetoothRadio.NudgeReconnect(device.Id)) nudged++;
            }

            if (plan.Missing.Count > 0)
            {
                // Unpaired while the machine slept, or a different adapter. Named by
                // count only — an address is the user's hardware and does not go in
                // the log.
                Log.Write($"bluetooth: {Count(plan.Missing.Count, "remembered device")} no longer paired, left alone");
            }

            Note($"woke: {Count(nudged, "asked to reconnect")}" +
                 $"{(plan.AlreadyBack.Count > 0 ? ", " + Count(plan.AlreadyBack.Count, "already back") : "")}" +
                 $"{(plan.Missing.Count > 0 ? ", " + Count(plan.Missing.Count, "gone") : "")}");
        }
        catch (Exception ex)
        {
            Log.Write($"bluetooth: wake handler failed ({ex.GetType().Name})");
        }
    }

    private static string Count(int n, string noun) =>
        n.ToString(CultureInfo.InvariantCulture) + " " + noun;

    private void Note(string summary)
    {
        Last = new LastRun(DateTimeOffset.Now, summary);
        Log.Write("bluetooth: " + summary);
    }
}
