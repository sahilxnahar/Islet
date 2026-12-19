// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Input;

/// <summary>What kind of thing a wheel event came out of.</summary>
internal enum PointerKind
{
    /// <summary>Not known — no raw-input device has claimed it.</summary>
    Unknown = 0,

    /// <summary>A mouse with a physical wheel.</summary>
    Wheel = 1,

    /// <summary>A touchpad, whose scrolling Windows synthesises from a gesture.</summary>
    Touchpad = 2,
}

/// <summary>One pointing device as raw input describes it.</summary>
/// <param name="Handle">The raw-input device handle, which is what a WM_INPUT carries.</param>
/// <param name="Name">The device interface path, or an empty string if it could not be read.</param>
/// <param name="Kind">What <see cref="PointingDevices"/> decided it is.</param>
/// <param name="Detail">Why, in a line, for the diagnostics page and the log.</param>
internal sealed record PointingDevice(IntPtr Handle, string Name, PointerKind Kind, string Detail);

/// <summary>
/// Works out which raw-input device handles are mice and which are touchpads.
///
/// The reason this is needed at all: by the time a scroll reaches a low-level mouse
/// hook as WM_MOUSEWHEEL, a wheel notch and a two-finger drag are the same message
/// with the same fields. Windows has already thrown the originating device away.
/// Raw input has not, so the device handle on a WM_INPUT is the one honest signal
/// available without a driver.
///
/// A Windows Precision Touchpad exposes several HID collections off one physical
/// device: a mouse collection (usage page 1, usage 2) that produces the pointer
/// movement and the synthesised wheel, and a digitizer collection (usage page 0x0D,
/// usage 5) that carries the contacts. They share a device instance path, so
/// finding the digitizer tells us which mouse handle is really a touchpad.
///
/// What this cannot do: an old non-precision touchpad exposes only a mouse
/// collection and nothing says it is a touchpad. Those fall through as
/// <see cref="PointerKind.Wheel"/>, which is the safe way round — a touchpad
/// mistaken for a mouse gets inverted scrolling, which is visible and reversible;
/// a mouse mistaken for a touchpad silently does nothing.
/// </summary>
internal static class PointingDevices
{
    /// <summary>
    /// Reduces a device interface path to something two collections of the same
    /// physical device share.
    ///
    /// <c>\\?\HID#ELAN0788&amp;Col01#5&amp;91c5dcf&amp;0&amp;0000#{guid}</c> and
    /// <c>…&amp;Col03#5&amp;91c5dcf&amp;0&amp;0002#{guid}</c> both reduce to
    /// <c>HID#ELAN0788#5&amp;91c5dcf&amp;0</c>: the collection number is dropped from
    /// the hardware id and the last field of the instance id, which numbers the
    /// collection again, is dropped too.
    /// </summary>
    internal static string DeviceKey(string? interfacePath)
    {
        if (string.IsNullOrWhiteSpace(interfacePath)) return string.Empty;

        var path = interfacePath;

        // Drop the \\?\ or \??\ prefix, if present.
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            path.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            path = path[4..];
        }

        // Drop the interface class GUID at the end.
        var brace = path.IndexOf('{', StringComparison.Ordinal);
        if (brace > 0)
        {
            var cut = brace;
            if (cut > 0 && path[cut - 1] == '#') cut--;
            path = path[..cut];
        }

        var parts = path.Split('#');
        if (parts.Length < 3) return path.ToUpperInvariant();

        // parts[1] is the hardware id, which carries &Col01 for a multi-collection
        // device. parts[2] is the instance id, whose last &-field is the collection
        // index again.
        var hardware = StripCollection(parts[1]);
        var instance = StripLastField(parts[2]);

        return string.Join('#', parts[0], hardware, instance).ToUpperInvariant();
    }

    private static string StripCollection(string hardwareId)
    {
        var at = hardwareId.IndexOf("&COL", StringComparison.OrdinalIgnoreCase);
        return at < 0 ? hardwareId : hardwareId[..at];
    }

    private static string StripLastField(string instanceId)
    {
        var at = instanceId.LastIndexOf('&');
        return at <= 0 ? instanceId : instanceId[..at];
    }

    /// <summary>
    /// One raw-input device as enumerated, before anything has been decided about
    /// it. Kept separate from <see cref="PointingDevice"/> so that the deciding is
    /// a pure function the checks can drive without any hardware.
    /// </summary>
    internal sealed record RawDevice(IntPtr Handle, uint Type, string Name, ushort UsagePage, ushort Usage);

    /// <summary>
    /// Decides what each mouse-type device is, given everything raw input reported.
    ///
    /// Pure, so the checks can feed it the device list of a laptop with a precision
    /// touchpad, a desktop with a wheel mouse, and both at once, on a machine that
    /// has neither.
    /// </summary>
    internal static List<PointingDevice> Classify(IReadOnlyList<RawDevice> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);

        // Every device instance that has a precision-touchpad digitizer collection.
        var touchpadKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var device in devices)
        {
            if (device.Type != NativeMethods.RimTypeHid) continue;
            if (device.UsagePage != NativeMethods.UsagePageDigitizer) continue;
            if (device.Usage != NativeMethods.UsageTouchPad) continue;

            var key = DeviceKey(device.Name);
            if (key.Length > 0) touchpadKeys.Add(key);
        }

        var result = new List<PointingDevice>();
        foreach (var device in devices)
        {
            if (device.Type != NativeMethods.RimTypeMouse) continue;

            var key = DeviceKey(device.Name);
            if (key.Length > 0 && touchpadKeys.Contains(key))
            {
                result.Add(new PointingDevice(device.Handle, device.Name, PointerKind.Touchpad,
                    "shares a device instance with a precision-touchpad digitizer collection"));
                continue;
            }

            // Remote Desktop and some virtual machines present a mouse with no
            // device path at all. Saying so beats guessing.
            var detail = key.Length == 0
                ? "no device path reported; treated as a wheel"
                : "no touchpad digitizer on this device instance";

            result.Add(new PointingDevice(device.Handle, device.Name, PointerKind.Wheel, detail));
        }

        return result;
    }

    /// <summary>Asks Windows for every raw-input device it knows about.</summary>
    internal static List<RawDevice> Enumerate()
    {
        var devices = new List<RawDevice>();

        uint count = 0;
        var entrySize = (uint)Marshal.SizeOf<NativeMethods.RawInputDeviceListEntry>();

        if (NativeMethods.GetRawInputDeviceList(null, ref count, entrySize) == unchecked((uint)-1)) return devices;
        if (count == 0) return devices;

        var list = new NativeMethods.RawInputDeviceListEntry[count];
        var written = NativeMethods.GetRawInputDeviceList(list, ref count, entrySize);
        if (written == unchecked((uint)-1)) return devices;

        for (var i = 0; i < written; i++)
        {
            var entry = list[i];
            var name = NameOf(entry.Device);

            ushort usagePage = 0;
            ushort usage = 0;
            if (TryInfo(entry.Device, out var info) && info.Type == NativeMethods.RimTypeHid)
            {
                usagePage = info.HidUsagePage;
                usage = info.HidUsage;
            }

            devices.Add(new RawDevice(entry.Device, entry.Type, name, usagePage, usage));
        }

        return devices;
    }

    /// <summary>The device interface path of one handle, or an empty string.</summary>
    internal static string NameOf(IntPtr device)
    {
        uint size = 0;
        if (NativeMethods.GetRawInputDeviceInfo(device, NativeMethods.RidiDeviceName, IntPtr.Zero, ref size)
            == unchecked((uint)-1))
        {
            return string.Empty;
        }

        if (size == 0 || size > 4096) return string.Empty;

        // size is in characters for RIDI_DEVICENAME, and the buffer must hold the
        // terminator it counts.
        var buffer = Marshal.AllocHGlobal((int)size * sizeof(char));
        try
        {
            var written = NativeMethods.GetRawInputDeviceInfo(device, NativeMethods.RidiDeviceName, buffer, ref size);
            if (written == unchecked((uint)-1)) return string.Empty;

            return Marshal.PtrToStringUni(buffer) ?? string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>RIDI_DEVICEINFO for one handle.</summary>
    internal static bool TryInfo(IntPtr device, out NativeMethods.RidDeviceInfo info)
    {
        info = default;

        var size = (uint)Marshal.SizeOf<NativeMethods.RidDeviceInfo>();
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            // cbSize has to be filled in before the call or it fails.
            var seed = new NativeMethods.RidDeviceInfo { Size = size };
            Marshal.StructureToPtr(seed, buffer, false);

            var written = NativeMethods.GetRawInputDeviceInfo(device, NativeMethods.RidiDeviceInfo, buffer, ref size);
            if (written == unchecked((uint)-1) || written == 0) return false;

            info = Marshal.PtrToStructure<NativeMethods.RidDeviceInfo>(buffer);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
