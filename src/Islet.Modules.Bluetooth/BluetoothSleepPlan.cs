// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Islet.Modules.Bluetooth;

/// <summary>Why a ticked device was not disconnected after all.</summary>
public enum SkipReason
{
    /// <summary>It was not connected when the machine went to sleep. Nothing to do.</summary>
    NotConnected = 1,

    /// <summary>
    /// It is a keyboard or a mouse and the user was never warned about this one.
    /// See <see cref="DeviceChoice.InputDeviceConfirmed"/>.
    /// </summary>
    UnconfirmedInputDevice = 2,
}

/// <summary>One ticked device that is not going to be touched, and why.</summary>
public readonly record struct SkippedDevice(string Id, string Name, SkipReason Reason);

/// <summary>What the suspend handler is going to do, worked out before it does any of it.</summary>
public readonly record struct SleepPlan(
    IReadOnlyList<PairedDevice> Disconnect,
    IReadOnlyList<SkippedDevice> Skipped);

/// <summary>What the wake handler is going to do.</summary>
/// <param name="Reconnect">Remembered, present, and not connected: worth a nudge.</param>
/// <param name="AlreadyBack">
/// Remembered and already connected again. Windows often gets there first, and
/// nudging something that is already up is how you end up disconnecting it.
/// </param>
/// <param name="Missing">
/// Remembered, but not among the paired devices any more. The headset was unpaired
/// while the machine slept, or the user is on a different Bluetooth adapter. Logged
/// and left alone.
/// </param>
public readonly record struct WakePlan(
    IReadOnlyList<PairedDevice> Reconnect,
    IReadOnlyList<PairedDevice> AlreadyBack,
    IReadOnlyList<string> Missing);

/// <summary>
/// Who gets disconnected, who gets brought back, and who is left alone.
///
/// <para>All of it is a function of a device list and a settings object, with no
/// radio anywhere near it. That is deliberate and it is the only reason any of this
/// is checkable: the machine this was written on has one paired Bluetooth device,
/// which was switched off the whole time, so every interesting case — a ticked
/// headset, an unconfirmed keyboard, a device that vanishes between sleeping and
/// waking — exists only as rows handed to these two functions.</para>
/// </summary>
public static class BluetoothSleepPlanner
{
    /// <summary>
    /// What to disconnect, given what is paired right now and what the user chose.
    ///
    /// <para>Three conditions, and the order they are written in is the order they
    /// matter in:</para>
    ///
    /// <list type="number">
    /// <item><b>Ticked.</b> A device the user never chose is never touched, which is
    /// what makes "default to nothing" true rather than merely the initial state of
    /// a settings file.</item>
    /// <item><b>Not a keyboard or mouse, unless confirmed.</b> Checked here, against
    /// the live classification, rather than trusted from when the box was ticked —
    /// a device that was out of range when it was chosen could not be classified
    /// then, and this is the first moment the answer is reliable.</item>
    /// <item><b>Actually connected.</b> Both a correctness point and the memory:
    /// the list this returns is exactly the list to restore on wake, so a device the
    /// user had already switched off is not in it and will not be dragged back to
    /// life tomorrow morning.</item>
    /// </list>
    /// </summary>
    public static SleepPlan PlanSleep(
        IEnumerable<PairedDevice> paired, BluetoothSleepOptions options)
    {
        ArgumentNullException.ThrowIfNull(paired);
        ArgumentNullException.ThrowIfNull(options);

        var disconnect = new List<PairedDevice>();
        var skipped = new List<SkippedDevice>();

        if (!options.DisconnectOnSleep) return new SleepPlan(disconnect, skipped);

        foreach (var device in paired)
        {
            if (options.ChoiceFor(device.Id) is not { } choice) continue;

            if (device.LooksLikeInput && !choice.InputDeviceConfirmed)
            {
                // The expensive mistake. A keyboard dropped on sleep is a machine
                // that cannot be woken with a keypress, so an unconfirmed one is
                // skipped however it came to be in the list — including by somebody
                // editing the file by hand.
                skipped.Add(new SkippedDevice(device.Id, device.Name, SkipReason.UnconfirmedInputDevice));
                continue;
            }

            if (!device.IsConnected)
            {
                skipped.Add(new SkippedDevice(device.Id, device.Name, SkipReason.NotConnected));
                continue;
            }

            disconnect.Add(device);
        }

        return new SleepPlan(disconnect, skipped);
    }

    /// <summary>
    /// What to bring back, given what was connected at sleep and what is paired now.
    ///
    /// <para><paramref name="remembered"/> is the list <see cref="PlanSleep"/>
    /// produced, not the list of ticked devices. The difference is the point of the
    /// whole mechanism: a headset the user had already switched off before closing
    /// the lid was never disconnected by us, is not in this list, and stays off.</para>
    /// </summary>
    public static WakePlan PlanWake(
        IEnumerable<PairedDevice> paired, IReadOnlyCollection<string> remembered)
    {
        ArgumentNullException.ThrowIfNull(paired);
        ArgumentNullException.ThrowIfNull(remembered);

        var byId = new Dictionary<string, PairedDevice>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in paired) byId[device.Id] = device;

        var reconnect = new List<PairedDevice>();
        var already = new List<PairedDevice>();
        var missing = new List<string>();

        foreach (var id in remembered)
        {
            if (!byId.TryGetValue(id, out var device))
            {
                // Unpaired while the machine slept, or a different adapter. There is
                // nothing sensible to do with an address that is not paired any more,
                // and trying would be how a disconnect turns into a pairing prompt.
                missing.Add(id);
                continue;
            }

            if (device.IsConnected) already.Add(device);
            else reconnect.Add(device);
        }

        return new WakePlan(reconnect, already, missing);
    }

    /// <summary>
    /// Whether a device may be added to the list by a bulk action — "select all" and
    /// anything else that ticks more than one box at a time.
    ///
    /// <para>False for input devices, always. The confirmation that lets a keyboard
    /// into the list has to be a decision about that keyboard, and a single click
    /// that selects nine things is not one.</para>
    /// </summary>
    public static bool MayBulkSelect(PairedDevice device) => !device.LooksLikeInput;
}
