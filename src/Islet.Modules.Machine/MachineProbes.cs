// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Islet.Core;
using Islet.Modules.Bluetooth;
using Islet.Modules.Display;

namespace Islet.Modules.Machine;

/// <summary>
/// Fills the two seams <see cref="Capabilities"/> leaves open.
///
/// Islet.Core cannot see a module, so the capability service asks for the Bluetooth
/// and brightness answers through delegates and reports "not asked" until something
/// supplies them. This is that something. It is registered from
/// <see cref="MachineModule"/>'s constructor rather than from Start, because a
/// module that is switched off should still not cause every other module to see
/// Unknown — the point of the service is that one honest answer exists for the
/// whole process.
///
/// Registering twice is harmless; the delegates are replaced, not added to.
/// </summary>
public static class MachineProbes
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;

        Capabilities.BluetoothProbe = ReadBluetooth;
        Capabilities.BrightnessProbe = ReadBrightness;
    }

    /// <summary>
    /// The radio, and what is paired to it.
    ///
    /// <para>This counts what the <em>classic</em> Bluetooth enumeration can see,
    /// and that is deliberately the number reported rather than a wider guess. A
    /// Bluetooth LE device that never paired over BR/EDR does not appear — on this
    /// laptop the user's phone appears twice, once classic and once LE, and only
    /// the classic half is in this list. The Bluetooth module's README has the whole
    /// story. Reporting a number that a module cannot then act on would be exactly
    /// the kind of confident wrong answer this service exists to stop.</para>
    /// </summary>
    internal static BluetoothEvidence ReadBluetooth()
    {
        if (!BluetoothRadio.HasRadio())
            return new BluetoothEvidence(false, 0, 0, "BluetoothRadio.HasRadio \u2192 BluetoothFindFirstRadio");

        // withServices: false. The question here is what is paired and what kind of
        // thing it is, not whether an out-of-range device carries the HID service,
        // and the service list is a registry read per device.
        var paired = BluetoothRadio.Paired(withServices: false);
        var audio = paired.Count(d => d.Kind == BluetoothDeviceKind.Audio);

        return new BluetoothEvidence(
            HasRadio: true,
            Paired: paired.Count,
            PairedAudio: audio,
            Probe: "BluetoothRadio.Paired \u2192 BluetoothFindFirstDevice (classic pairings only)");
    }

    /// <summary>
    /// How many attached screens will give up a real backlight range.
    ///
    /// Asked per screen, because the answer is per screen: a laptop's panel answers
    /// over WMI and an external monitor over DDC/CI, and plenty of external monitors
    /// ship with DDC/CI switched off in their own menu. A screen that answers
    /// neither can still be dimmed with a black sheet, which is a different feature
    /// and is reported as one.
    /// </summary>
    internal static BrightnessEvidence ReadBrightness()
    {
        var screens = Screens.All();
        var adjustable = 0;

        foreach (var screen in screens)
        {
            if (Brightness.Describe(screen).IsAdjustable) adjustable++;
        }

        return new BrightnessEvidence(
            ScreensAsked: screens.Count,
            Adjustable: adjustable,
            Probe: "Brightness.Describe \u2192 WmiMonitorBrightness, then DDC/CI over dxva2");
    }
}
