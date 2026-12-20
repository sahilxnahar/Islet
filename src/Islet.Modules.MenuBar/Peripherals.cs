// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>What the Bluetooth stack will tell us about what is attached.</summary>
/// <param name="ConnectedCount">
/// Connected devices, or null if this machine has no Bluetooth radio at all —
/// which is a different answer from zero devices connected.
/// </param>
internal sealed record PeripheralReading(
    int? ConnectedCount,
    int? LowestBatteryPercent,
    string? LowestBatteryName);

/// <summary>
/// What is plugged into the USB bus.
/// </summary>
/// <param name="Count">
/// Physical devices, hubs and interface collections excluded — null if the
/// enumeration failed, which is not the same as a machine with nothing plugged
/// in. Zero is a real answer and means zero.
/// </param>
/// <param name="Names">Their names, longest-lived first, for the hover text.</param>
internal sealed record UsbReading(int? Count, IReadOnlyList<string> Names);

/// <summary>
/// Bluetooth peripherals: how many are connected, and the battery level of the
/// emptiest one.
///
/// This lives in the menu bar module rather than Islet.Core because nothing else
/// in the suite asks for it yet. If a second module ever wants it, it belongs in
/// Core and this file should move there rather than be copied.
///
/// Two different Windows APIs, because they answer two different questions:
///
///   Count     BluetoothFindFirstDevice with fReturnConnected. This is the radio's
///             own list, so it counts a mouse and a pair of headphones and nothing
///             that is merely paired and switched off.
///
///   Battery   The device property {104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2, read
///             through SetupAPI over the BTHENUM and BTHLE enumerators. This is
///             the same number Windows Settings prints next to a device, and it
///             exists only for peripherals that actually report it over the HID
///             or GATT battery service. Plenty of perfectly good hardware does
///             not — a classic Bluetooth mouse usually does not — and for those
///             the answer is null and the readout stays off the bar.
///
/// Neither call elevates, and both are fast enough to be cheap at a minute's
/// cadence and too slow to want on a one-second UI timer, which is why
/// <see cref="MetricSampler"/> runs them on a background thread.
/// </summary>
internal static class Peripherals
{
    internal static PeripheralReading Read()
    {
        var count = CountConnected();
        var (percent, name) = LowestBattery();
        return new PeripheralReading(count, percent, name);
    }

    // ------------------------------------------------------------------
    // USB
    // ------------------------------------------------------------------

    /// <summary>
    /// The USB devices actually attached, and what they are called.
    ///
    /// Counting what SetupAPI returns under the USB enumerator gives a number
    /// nobody recognises: a laptop with nothing plugged in reports six, because
    /// the list includes every root hub and, for a composite device, one entry
    /// per interface. A webcam that is also a microphone is one thing a person
    /// unplugs, not three. So two kinds of entry are dropped:
    ///
    ///   * Hubs — class USB with a usbhub service. They are the bus, not what is
    ///     on it.
    ///   * Interface collections — instance ids containing <c>&amp;MI_</c>. They
    ///     are the faces of a device whose composite parent is already counted.
    ///
    /// Which leaves one entry per physical device, and the count moves when
    /// something is plugged in or pulled out, which is the entire point of it.
    ///
    /// The composite parents that survive are called "USB Composite Device",
    /// which tells nobody anything, so each one borrows the name of its first
    /// child — the children carry <c>DEVPKEY_Device_Parent</c>, so the link is
    /// exact rather than guessed from the vendor and product ids.
    /// </summary>
    internal static UsbReading ReadUsb()
    {
        var devices = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (devices == InvalidHandle) return new UsbReading(null, []);

        try
        {
            var kept = new List<(string Id, string? Name)>(8);
            var childNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var data = new SpDevinfoData { cbSize = Marshal.SizeOf<SpDevinfoData>() };

            for (uint index = 0; SetupDiEnumDeviceInfo(devices, index, ref data); index++)
            {
                data.cbSize = Marshal.SizeOf<SpDevinfoData>();

                var id = ReadInstanceId(devices, ref data);
                if (id is null) continue;

                var name = ReadStringProperty(devices, ref data, NameKey);

                if (IsInterfaceCollection(id))
                {
                    // Not counted, but its name is the useful one for its parent.
                    var parent = ReadStringProperty(devices, ref data, ParentKey);

                    if (parent is { Length: > 0 } && name is { Length: > 0 })
                        childNames.TryAdd(parent, name);

                    continue;
                }

                if (IsHub(devices, ref data, name)) continue;

                kept.Add((id, name));
            }

            var names = new List<string>(kept.Count);

            foreach (var (id, name) in kept)
            {
                // A generic parent takes its child's name; anything already
                // specific keeps its own.
                var best = IsGeneric(name) && childNames.TryGetValue(id, out var child) ? child : name;

                if (best is { Length: > 0 }) names.Add(best);
            }

            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            return new UsbReading(kept.Count, names);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write("menu bar: SetupAPI unavailable, USB count off");
            return new UsbReading(null, []);
        }
        finally
        {
            _ = SetupDiDestroyDeviceInfoList(devices);
        }
    }

    private static bool IsInterfaceCollection(string instanceId) =>
        instanceId.Contains("&MI_", StringComparison.OrdinalIgnoreCase);

    private static bool IsHub(IntPtr devices, ref SpDevinfoData data, string? name)
    {
        var service = ReadStringProperty(devices, ref data, ServiceKey);

        if (service is { Length: > 0 } &&
            service.StartsWith("usbhub", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // A root hub with no service recorded still says what it is.
        return name is { Length: > 0 } &&
               name.Contains("Root Hub", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Names that are true of every device of their kind and so say nothing.</summary>
    private static bool IsGeneric(string? name) =>
        name is null or { Length: 0 } ||
        name.Equals("USB Composite Device", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("USB Input Device", StringComparison.OrdinalIgnoreCase);

    private static string? ReadInstanceId(IntPtr devices, ref SpDevinfoData data)
    {
        var buffer = new char[512];

        if (!SetupDiGetDeviceInstanceIdW(devices, ref data, buffer, (uint)buffer.Length, out var required))
            return null;

        var length = (int)Math.Min(Math.Max(required, 1) - 1, (uint)buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : null;
    }

    // ------------------------------------------------------------------
    // How many are connected
    // ------------------------------------------------------------------

    private static int? CountConnected()
    {
        var search = new BluetoothDeviceSearchParams
        {
            dwSize = Marshal.SizeOf<BluetoothDeviceSearchParams>(),
            fReturnAuthenticated = false,
            fReturnRemembered = false,
            fReturnUnknown = false,
            fReturnConnected = true,
            fIssueInquiry = false,
            cTimeoutMultiplier = 0,
            hRadio = IntPtr.Zero,
        };

        var info = new BluetoothDeviceInfo { dwSize = Marshal.SizeOf<BluetoothDeviceInfo>() };

        IntPtr find;

        try
        {
            find = BluetoothFindFirstDevice(ref search, ref info);
        }
        catch (DllNotFoundException)
        {
            // No Bluetooth stack on this installation at all.
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }

        if (find == IntPtr.Zero)
        {
            // ERROR_NO_MORE_ITEMS means a radio that has nothing connected — zero,
            // honestly zero. Anything else means there is no radio to ask.
            const int ErrorNoMoreItems = 259;
            return Marshal.GetLastWin32Error() == ErrorNoMoreItems ? 0 : null;
        }

        var count = 0;

        try
        {
            do
            {
                if (info.fConnected) count++;
                info.dwSize = Marshal.SizeOf<BluetoothDeviceInfo>();
            }
            while (BluetoothFindNextDevice(find, ref info) && count < 64);
        }
        finally
        {
            _ = BluetoothFindDeviceClose(find);
        }

        return count;
    }

    // ------------------------------------------------------------------
    // The emptiest battery
    // ------------------------------------------------------------------

    private static (int? Percent, string? Name) LowestBattery()
    {
        int? lowest = null;
        string? name = null;

        foreach (var enumerator in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE" })
        {
            foreach (var (percent, label) in BatteriesUnder(enumerator))
            {
                if (lowest is null || percent < lowest)
                {
                    lowest = percent;
                    name = label;
                }
            }
        }

        return (lowest, name);
    }

    private static List<(int Percent, string? Name)> BatteriesUnder(string enumerator)
    {
        var found = new List<(int, string?)>();

        var devices = SetupDiGetClassDevsW(IntPtr.Zero, enumerator, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (devices == InvalidHandle) return found;

        try
        {
            var data = new SpDevinfoData { cbSize = Marshal.SizeOf<SpDevinfoData>() };

            for (uint index = 0; SetupDiEnumDeviceInfo(devices, index, ref data); index++)
            {
                data.cbSize = Marshal.SizeOf<SpDevinfoData>();

                if (ReadByteProperty(devices, ref data, BatteryKey) is not { } level) continue;

                // The property is a percentage. 0 is a flat battery and is real;
                // anything above 100 is a driver filling in a blank.
                if (level > 100) continue;

                found.Add((level, ReadStringProperty(devices, ref data, NameKey)));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write("menu bar: SetupAPI unavailable, peripheral battery off");
        }
        finally
        {
            _ = SetupDiDestroyDeviceInfoList(devices);
        }

        return found;
    }

    private static byte? ReadByteProperty(IntPtr devices, ref SpDevinfoData data, DevPropKey key)
    {
        var buffer = new byte[4];

        if (!SetupDiGetDevicePropertyW(devices, ref data, ref key, out var type,
                buffer, (uint)buffer.Length, out var required, 0))
        {
            return null;
        }

        // DEVPROP_TYPE_BYTE. Anything else under this key is not what we think.
        const uint DevpropTypeByte = 0x00000003;
        if (type != DevpropTypeByte || required < 1) return null;

        return buffer[0];
    }

    private static string? ReadStringProperty(IntPtr devices, ref SpDevinfoData data, DevPropKey key)
    {
        var buffer = new byte[512];

        if (!SetupDiGetDevicePropertyW(devices, ref data, ref key, out var type,
                buffer, (uint)buffer.Length, out var required, 0))
        {
            return null;
        }

        const uint DevpropTypeString = 0x00000012;
        if (type != DevpropTypeString || required < 2) return null;

        var length = (int)Math.Min(required, (uint)buffer.Length);
        var text = System.Text.Encoding.Unicode.GetString(buffer, 0, length).TrimEnd('\0');
        return text.Length > 0 ? text : null;
    }

    // ------------------------------------------------------------------
    // Interop
    // ------------------------------------------------------------------

    private static readonly IntPtr InvalidHandle = new(-1);

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;

    /// <summary>
    /// DEVPKEY_Bluetooth_Battery. Not in any public header, but it is the key
    /// Windows Settings reads, and the only unelevated route to the number.
    /// </summary>
    private static readonly DevPropKey BatteryKey = new(
        new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);

    /// <summary>DEVPKEY_NAME — the friendly name, for the tooltip.</summary>
    private static readonly DevPropKey NameKey = new(
        new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 10);

    /// <summary>DEVPKEY_Device_Service — "usbhub3", "BTHUSB", and so on.</summary>
    private static readonly DevPropKey ServiceKey = new(
        new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 6);

    /// <summary>DEVPKEY_Device_Parent — the instance id a child hangs from.</summary>
    private static readonly DevPropKey ParentKey = new(
        new Guid("4340A6C5-93FA-4706-972C-7B648008A5A7"), 8);

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BluetoothDeviceSearchParams
    {
        public int dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BluetoothDeviceInfo
    {
        public int dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
        public SystemTime stLastSeen;
        public SystemTime stLastUsed;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [DllImport("bthprops.cpl", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(
        ref BluetoothDeviceSearchParams searchParams, ref BluetoothDeviceInfo deviceInfo);

    [DllImport("bthprops.cpl", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextDevice(IntPtr find, ref BluetoothDeviceInfo deviceInfo);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindDeviceClose(IntPtr find);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        IntPtr classGuid, string? enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr devices, uint index, ref SpDevinfoData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr devices,
        ref SpDevinfoData data,
        ref DevPropKey key,
        out uint propertyType,
        byte[] buffer,
        uint bufferSize,
        out uint requiredSize,
        uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr devices, ref SpDevinfoData data, char[] id, uint size, out uint required);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
}
