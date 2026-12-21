// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Islet.Modules.Bluetooth;

/// <summary>
/// What sort of thing a paired Bluetooth device is.
///
/// <para>The distinction that carries weight here is the first two. Disconnecting a
/// Bluetooth keyboard when the machine sleeps is not a mild inconvenience: it is how
/// somebody ends up unable to wake their own computer with a keypress. Every path
/// through this module treats <see cref="Keyboard"/> and <see cref="Mouse"/> as
/// things to be left alone unless the user has said otherwise with their eyes
/// open.</para>
/// </summary>
public enum BluetoothDeviceKind
{
    /// <summary>Windows said nothing we could use, and the name did not help.</summary>
    Unknown = 0,
    Keyboard = 1,
    Mouse = 2,
    /// <summary>Headset, headphones, speaker — anything on the audio profiles.</summary>
    Audio = 3,
    Phone = 4,
    /// <summary>Classified, but as none of the above.</summary>
    Other = 5,
}

/// <summary>
/// One paired Bluetooth device, as the classic Bluetooth API describes it.
/// </summary>
/// <param name="Id">
/// The device's hardware address, as twelve uppercase hex digits. It is the only
/// identifier that is stable while a device is switched off, and it is also what
/// <see cref="BluetoothRadio.Disconnect"/> needs, so nothing else will do.
///
/// <para>It is personal data: a hardware address identifies a physical object the
/// user owns. It is written to <c>bluetooth.json</c> because the user's choice of
/// devices has to survive a restart, and it goes nowhere else — never to the log,
/// never off the machine. See the privacy section of the README.</para>
/// </param>
/// <param name="Name">What Windows Settings calls it. Never empty.</param>
/// <param name="IsConnected">
/// Live, as of the sweep that produced this. This is the field the whole feature
/// turns on: what is connected at the moment of sleep is what gets restored on wake.
/// </param>
/// <param name="LooksLikeInput">
/// True when <em>any</em> signal says this is something you type or point with —
/// a deliberately wider net than <see cref="Kind"/> being Keyboard or Mouse, because
/// an unrecognised device carrying the HID service is far more likely to be an input
/// device than not, and being wrong in the other direction is the expensive one.
/// </param>
public readonly record struct PairedDevice(
    string Id,
    string Name,
    BluetoothDeviceKind Kind,
    bool IsConnected,
    bool LooksLikeInput);

/// <summary>
/// Turning what Windows reports about a device into what this module needs to know.
///
/// <para>Every function here is a function of its arguments and nothing else. That
/// is not tidiness: the development machine has exactly one paired device and it was
/// disconnected throughout, so a check that went through the real radio would pass
/// vacuously. Everything that can be decided from a row of numbers is decided
/// here, where it can be checked against rows written by hand.</para>
/// </summary>
public static class BluetoothClassification
{
    /// <summary>The Bluetooth SIG's HID service. A device offering it is an input device.</summary>
    public static readonly Guid HumanInterfaceDevice = new("00001124-0000-1000-8000-00805f9b34fb");

    /// <summary>An address as the settings file and the IOCTL both want it.</summary>
    public static string IdFor(ulong address) =>
        address.ToString("X12", CultureInfo.InvariantCulture);

    /// <summary>
    /// The inverse, for reading the settings file back. Null when the text is not an
    /// address, which is what a hand-edited file looks like.
    /// </summary>
    public static ulong? AddressFor(string? id) =>
        !string.IsNullOrWhiteSpace(id)
        && id.Length <= 12
        && ulong.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    /// <summary>
    /// What a device is, from the three things Windows will tell us about one.
    ///
    /// <para><b>The class of device is authoritative but often absent.</b> It is a
    /// three-byte field the device itself declares, and on the machine this was
    /// written on the paired phone reported <c>0x000000</c> — because it was out of
    /// range, and Windows had nothing cached to report. So a zero here means "ask
    /// something else", never "uncategorised". That matters more than it sounds:
    /// a user ticking a device while it is switched off would be ticking something
    /// this function cannot yet classify, which is exactly why the ticked entry
    /// records whether they were warned, and why the guard runs again at the moment
    /// of sleep rather than only at the moment of ticking.</para>
    ///
    /// <para>The service list is the signal that survives a device being away, since
    /// Windows remembers which profiles a paired device offers. It is the reason an
    /// absent class of device is not the end of the line.</para>
    /// </summary>
    public static BluetoothDeviceKind KindFrom(uint classOfDevice, string? name, bool hasHidService)
    {
        // The class of device, when the device bothered to declare one.
        if (classOfDevice != 0)
        {
            var major = (classOfDevice >> 8) & 0x1F;
            var minor = (classOfDevice >> 2) & 0x3F;

            switch (major)
            {
                case 1: return BluetoothDeviceKind.Other;        // Computer
                case 2: return BluetoothDeviceKind.Phone;
                case 4: return BluetoothDeviceKind.Audio;        // Audio/Video
                case 5:
                    // Peripheral. Bit 0x10 is keyboard, 0x20 is pointing device; a
                    // device can be both, and a keyboard with a trackpad is a
                    // keyboard for every purpose this module has.
                    if ((minor & 0x10) != 0) return BluetoothDeviceKind.Keyboard;
                    if ((minor & 0x20) != 0) return BluetoothDeviceKind.Mouse;

                    // A peripheral that is neither is a joystick, a tablet or a
                    // scanner. It is still something plugged into the machine to
                    // drive it, so it keeps the protection rather than losing it on
                    // a technicality.
                    return BluetoothDeviceKind.Keyboard;
                default: break;
            }
        }

        // No usable class. The service list is next, because Windows remembers it
        // while the device is switched off.
        if (hasHidService)
        {
            // Every arm of this branch is an input device; the only question left is
            // which word to put on it. The name may say mouse. Anything else,
            // including a name that says nothing, falls to Keyboard — the more
            // protective of the two, and the one whose loss is the more expensive.
            return KindFromName(name) == BluetoothDeviceKind.Mouse
                ? BluetoothDeviceKind.Mouse
                : BluetoothDeviceKind.Keyboard;
        }

        return KindFromName(name) ?? BluetoothDeviceKind.Unknown;
    }

    /// <summary>
    /// The last resort, for a device with no class and no services Windows kept.
    ///
    /// <para>Matching on a name is guesswork and is treated as such — it runs only
    /// when the two better signals said nothing, and a name that matches nothing
    /// stays null rather than being guessed at. Users rename their devices.</para>
    /// </summary>
    public static BluetoothDeviceKind? KindFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        // Ordinal-ignore-case throughout: these are English product-name tokens and
        // a culture-sensitive comparison would behave differently in Turkish for no
        // gain. The same reasoning as AccessoryBattery.KindFromName in Islet.Core.
        bool Has(string token) => name.Contains(token, StringComparison.OrdinalIgnoreCase);

        if (Has("keyboard") || Has("keypad")) return BluetoothDeviceKind.Keyboard;
        if (Has("mouse") || Has("trackpad") || Has("trackball")) return BluetoothDeviceKind.Mouse;
        if (Has("headset") || Has("headphone") || Has("earbud") || Has("airpod")
            || Has("buds") || Has("speaker") || Has("soundbar") || Has("earphone"))
            return BluetoothDeviceKind.Audio;
        if (Has("iphone") || Has("phone") || Has("pixel") || Has("galaxy"))
            return BluetoothDeviceKind.Phone;

        return null;
    }

    /// <summary>
    /// Whether a device gets the keyboard-and-mouse protection.
    ///
    /// <para>Union, not intersection, and on purpose. A device is protected if its
    /// kind says input <em>or</em> it carries the HID service, so a mouse Windows
    /// filed under nothing at all is still protected by the service it offers. The
    /// cost of a false positive is that the user has to tick one more box with a
    /// warning beside it; the cost of a false negative is a keyboard that cannot
    /// wake the machine it is attached to.</para>
    /// </summary>
    public static bool IsInput(BluetoothDeviceKind kind, bool hasHidService) =>
        hasHidService || kind is BluetoothDeviceKind.Keyboard or BluetoothDeviceKind.Mouse;

    /// <summary>A plain word for a kind, for the settings list and the log.</summary>
    public static string LabelFor(BluetoothDeviceKind kind) => kind switch
    {
        BluetoothDeviceKind.Keyboard => "Keyboard",
        BluetoothDeviceKind.Mouse => "Mouse",
        BluetoothDeviceKind.Audio => "Audio",
        BluetoothDeviceKind.Phone => "Phone",
        BluetoothDeviceKind.Other => "Device",
        _ => "Unrecognised",
    };

    /// <summary>
    /// Builds the device record, so the two rules above are applied in one place
    /// rather than at each call site.
    /// </summary>
    public static PairedDevice Describe(
        ulong address, string? name, uint classOfDevice, bool isConnected, IReadOnlyCollection<Guid>? services)
    {
        var hasHid = services is not null && Contains(services, HumanInterfaceDevice);
        var kind = KindFrom(classOfDevice, name, hasHid);
        var clean = string.IsNullOrWhiteSpace(name) ? LabelFor(kind) : name.Trim();

        return new PairedDevice(
            IdFor(address), clean, kind, isConnected, IsInput(kind, hasHid));
    }

    private static bool Contains(IReadOnlyCollection<Guid> services, Guid wanted)
    {
        foreach (var service in services)
        {
            if (service == wanted) return true;
        }

        return false;
    }
}
