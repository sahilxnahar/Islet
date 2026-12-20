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

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
}
