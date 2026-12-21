// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Bluetooth;

/// <summary>What happened when we asked for a device to be dropped.</summary>
public enum DisconnectOutcome
{
    /// <summary>The driver took it.</summary>
    Disconnected = 0,

    /// <summary>It was not connected to begin with. Not a failure.</summary>
    AlreadyGone = 1,

    /// <summary>There is no Bluetooth radio to talk to.</summary>
    NoRadio = 2,

    /// <summary>The driver refused. <see cref="BluetoothRadio.LastErrorText"/> says what it said.</summary>
    Failed = 3,
}

/// <summary>
/// The Win32 half: what is paired, what is connected, and how to drop a link.
///
/// <para><b>Why <c>IOCTL_BTH_DISCONNECT_DEVICE</c> and not the obvious
/// alternative.</b> Windows has never shipped a public "disconnect this Bluetooth
/// device" function, so there are two routes and the choice between them is the most
/// consequential decision in this module.</para>
///
/// <para>The route everybody reaches for first is
/// <c>BluetoothSetServiceState(..., DISABLE)</c> on the device's audio profiles. It
/// works, and it was measured working on the development machine, unelevated: the
/// phonebook service was removed from the paired phone and restored again, both
/// calls returning <c>ERROR_SUCCESS</c>, each step confirmed by re-reading the
/// installed-service list. The reason it is not used here is what it leaves behind.
/// It is a change to the device's stored configuration, so the device is only usable
/// again once something puts the configuration back. If Islet is killed, or the
/// battery runs out, or the machine never wakes from that sleep, the user's headset
/// comes back with its audio profiles uninstalled — which, from where they are
/// standing, is a headset that has stopped working, with nothing on screen
/// connecting it to a switch they ticked a fortnight ago. A feature meant to save a
/// little battery should not have "your headphones are broken" as its crash
/// behaviour.</para>
///
/// <para><c>IOCTL_BTH_DISCONNECT_DEVICE</c> drops the link and stores nothing. If
/// this process dies between sleeping and waking, the device reconnects exactly as
/// it would have if Islet had never been installed. That asymmetry is worth more
/// than the slightly better odds the other route might have had.</para>
///
/// <para><b>It needs no elevation.</b> Measured, not assumed: unelevated, against
/// the paired-but-absent phone, the call returned <c>ERROR_DEVICE_NOT_CONNECTED</c>
/// (1167) — an answer about the device's state, which the driver could only have
/// reached after letting us in. <c>ERROR_ACCESS_DENIED</c> is what a rights problem
/// looks like and it was not what came back. See the README for the full
/// transcript, and for the one thing this does <em>not</em> prove.</para>
///
/// <para><b>Privacy.</b> A device name is the user's own and an address identifies a
/// physical object they own. Neither reaches the log: every line this module writes
/// names a count or a kind. The addresses of ticked devices are in
/// <c>bluetooth.json</c> because the choice has to persist, and they go nowhere
/// else.</para>
/// </summary>
public static partial class BluetoothRadio
{
    /// <summary>
    /// The last error the driver gave, in words, for the settings page. Cleared by
    /// the next successful call. Never contains a device name or an address.
    /// </summary>
    public static string? LastErrorText { get; private set; }

    /// <summary>True when this machine has a Bluetooth radio at all.</summary>
    public static bool HasRadio()
    {
        var radio = OpenRadio();
        if (radio == IntPtr.Zero) return false;

        _ = CloseHandle(radio);
        return true;
    }

    /// <summary>
    /// Every paired device, with whether it is connected this instant.
    ///
    /// <para><paramref name="withServices"/> asks for each device's installed service
    /// list as well, which is what the keyboard-and-mouse guard uses when a device is
    /// out of range and reporting no class of device. It is a registry read per
    /// device, so the settings page asks for it and the suspend handler does not:
    /// at suspend the only questions are which address and is it up, and Windows
    /// gives an application about two seconds' notice.</para>
    ///
    /// <para><b>This is the classic Bluetooth enumeration, and it is not everything
    /// paired to the machine.</b> A Bluetooth LE device that has never paired over
    /// BR/EDR does not appear here — on the development machine the user's phone
    /// appears twice, once classic and once LE, and only the classic half is in this
    /// list. That is a real gap and it is the subject of its own section in the
    /// README; it is not papered over by quietly listing LE devices this module
    /// could not disconnect if it tried.</para>
    /// </summary>
    public static IReadOnlyList<PairedDevice> Paired(bool withServices)
    {
        var devices = new List<PairedDevice>();

        var search = new BluetoothDeviceSearchParams
        {
            dwSize = Marshal.SizeOf<BluetoothDeviceSearchParams>(),
            fReturnAuthenticated = true,
            fReturnRemembered = true,
            fReturnUnknown = false,
            fReturnConnected = true,

            // Never. An inquiry is an active scan of the air for devices that are not
            // ours, it takes seconds, and this module's entire business is with
            // devices the user has already paired.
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
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // A Windows build with no Bluetooth stack. Say so once rather than
            // throwing out of something a settings page calls.
            WarnOnce();
            return devices;
        }

        // No paired devices at all is the ordinary answer on a desktop, and it is
        // indistinguishable here from a failure — both give a null handle. Either
        // way the honest result is an empty list.
        if (find == IntPtr.Zero) return devices;

        try
        {
            do
            {
                var services = withServices ? ServicesFor(info) : null;

                devices.Add(BluetoothClassification.Describe(
                    info.Address, info.szName, info.ulClassofDevice, info.fConnected, services));

                info = new BluetoothDeviceInfo { dwSize = Marshal.SizeOf<BluetoothDeviceInfo>() };
            } while (BluetoothFindNextDevice(find, ref info));
        }
        finally
        {
            _ = BluetoothFindDeviceClose(find);
        }

        return devices;
    }

    /// <summary>
    /// Drops the link to one device.
    ///
    /// <para>Returns <see cref="DisconnectOutcome.AlreadyGone"/> rather than a
    /// failure when the device was not connected: by the time a suspend handler gets
    /// to the third device in its list, one of them having wandered out of range is
    /// an ordinary Tuesday, not a fault.</para>
    /// </summary>
    public static DisconnectOutcome Disconnect(string id)
    {
        if (BluetoothClassification.AddressFor(id) is not { } address)
        {
            LastErrorText = "That is not a Bluetooth address.";
            return DisconnectOutcome.Failed;
        }

        var radio = OpenRadio();
        if (radio == IntPtr.Zero)
        {
            LastErrorText = "No Bluetooth radio.";
            return DisconnectOutcome.NoRadio;
        }

        try
        {
            var input = BitConverter.GetBytes(address);

            if (DeviceIoControl(radio, IoctlBthDisconnectDevice,
                    input, (uint)input.Length, null, 0, out _, IntPtr.Zero))
            {
                LastErrorText = null;
                return DisconnectOutcome.Disconnected;
            }

            var error = Marshal.GetLastWin32Error();

            if (error == ErrorDeviceNotConnected)
            {
                LastErrorText = null;
                return DisconnectOutcome.AlreadyGone;
            }

            LastErrorText = Describe(error);
            return DisconnectOutcome.Failed;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            WarnOnce();
            LastErrorText = "This build of Windows has no Bluetooth stack.";
            return DisconnectOutcome.NoRadio;
        }
        finally
        {
            _ = CloseHandle(radio);
        }
    }

    /// <summary>
    /// Asks Windows to bring a device back, by re-asserting the connection-bearing
    /// profiles it already has installed.
    ///
    /// <para><b>This is a nudge and the code says so because the README says so.</b>
    /// There is no "connect" counterpart to the disconnect IOCTL. What exists is
    /// <c>BluetoothSetServiceState(..., ENABLE)</c>, which is how a profile is put
    /// back in service and which does, in the normal course of things, make Windows
    /// attempt the connection. Whether it brings a particular headset back across
    /// the room is between Windows and the headset. The return value is whether
    /// every call was accepted, not whether the device came back — the caller checks
    /// that by sweeping again.</para>
    ///
    /// <para>Only services the device <em>already</em> has are touched, and only from
    /// a fixed list of profiles that carry a connection. Nothing is added: a device
    /// that never offered the headset profile does not acquire one here, and the one
    /// thing this cannot do is change what a device is capable of.</para>
    /// </summary>
    public static bool NudgeReconnect(string id)
    {
        if (BluetoothClassification.AddressFor(id) is not { } address) return false;

        if (!TryFindRaw(address, out var info)) return false;

        var installed = ServicesFor(info);
        if (installed.Count == 0) return false;

        var accepted = false;
        var refused = 0;

        foreach (var service in ConnectionBearingProfiles)
        {
            if (!installed.Contains(service)) continue;

            var copy = info;
            var guid = service;
            var result = BluetoothSetServiceState(IntPtr.Zero, ref copy, ref guid, ServiceEnable);

            if (result == 0) accepted = true;
            else refused++;
        }

        if (refused > 0) LastErrorText = $"{refused} profile(s) refused.";

        return accepted;
    }

    /// <summary>
    /// The profiles worth re-asserting: the ones a device actually holds a connection
    /// open for. Anything else — phonebook access, message access, the service
    /// discovery entries — is along for the ride once a link exists and re-asserting
    /// it would achieve nothing.
    /// </summary>
    private static readonly Guid[] ConnectionBearingProfiles =
    [
        new("0000110b-0000-1000-8000-00805f9b34fb"), // A2DP sink  — audio out to headphones
        new("0000110a-0000-1000-8000-00805f9b34fb"), // A2DP source
        new("0000111e-0000-1000-8000-00805f9b34fb"), // Hands-free
        new("00001108-0000-1000-8000-00805f9b34fb"), // Headset
        new("0000110e-0000-1000-8000-00805f9b34fb"), // AVRCP — the transport controls
        new("00001124-0000-1000-8000-00805f9b34fb"), // HID — only reached for a device the user confirmed
    ];

    // ------------------------------------------------------------------

    private static bool TryFindRaw(ulong address, out BluetoothDeviceInfo found)
    {
        found = default;

        var search = new BluetoothDeviceSearchParams
        {
            dwSize = Marshal.SizeOf<BluetoothDeviceSearchParams>(),
            fReturnAuthenticated = true,
            fReturnRemembered = true,
            fReturnConnected = true,
            fIssueInquiry = false,
            hRadio = IntPtr.Zero,
        };

        var info = new BluetoothDeviceInfo { dwSize = Marshal.SizeOf<BluetoothDeviceInfo>() };
        var find = BluetoothFindFirstDevice(ref search, ref info);
        if (find == IntPtr.Zero) return false;

        try
        {
            do
            {
                if (info.Address == address) { found = info; return true; }
                info = new BluetoothDeviceInfo { dwSize = Marshal.SizeOf<BluetoothDeviceInfo>() };
            } while (BluetoothFindNextDevice(find, ref info));
        }
        finally
        {
            _ = BluetoothFindDeviceClose(find);
        }

        return false;
    }

    private static HashSet<Guid> ServicesFor(BluetoothDeviceInfo info)
    {
        var services = new HashSet<Guid>();

        uint count = 0;
        var copy = info;

        // The documented two-step: the first call fails with a buffer error and
        // leaves the count behind, the second fetches. A failure here is not worth
        // reporting — it costs the HID signal, and the class of device and the name
        // still have their say.
        _ = BluetoothEnumerateInstalledServices(IntPtr.Zero, ref copy, ref count, null);
        if (count == 0 || count > 256) return services;

        var guids = new Guid[count];
        copy = info;

        if (BluetoothEnumerateInstalledServices(IntPtr.Zero, ref copy, ref count, guids) != 0)
            return services;

        for (var i = 0; i < count && i < guids.Length; i++) services.Add(guids[i]);

        return services;
    }

    private static IntPtr OpenRadio()
    {
        try
        {
            var find = new BluetoothFindRadioParams { dwSize = Marshal.SizeOf<BluetoothFindRadioParams>() };
            var handle = BluetoothFindFirstRadio(ref find, out var radio);

            if (handle == IntPtr.Zero) return IntPtr.Zero;

            // The search handle and the radio handle are different things: closing
            // the search does not close the radio, which is the one we want.
            _ = BluetoothFindRadioClose(handle);
            return radio;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            WarnOnce();
            return IntPtr.Zero;
        }
    }

    private static string Describe(int error) => error switch
    {
        ErrorAccessDenied => "Windows refused: this needs administrator rights on this machine.",
        ErrorNotSupported => "This Bluetooth adapter does not support being asked to disconnect.",
        ErrorInvalidFunction => "This Bluetooth adapter does not support being asked to disconnect.",
        _ => "The Bluetooth driver returned error " + error.ToString(CultureInfo.InvariantCulture) + ".",
    };

    private static bool _warned;

    private static void WarnOnce()
    {
        if (_warned) return;
        _warned = true;
        Log.Write("bluetooth: no Bluetooth stack on this machine, the module is inert");
    }

    // ------------------------------------------------------------------
    // Interop.
    //
    // IOCTL_BTH_DISCONNECT_DEVICE is from bthioctl.h, which ships in the WDK and not
    // in the SDK, so it is spelt out rather than imported:
    //
    //   FILE_DEVICE_BLUETOOTH            = 0x41
    //   BTH_CTL(id)                      = CTL_CODE(0x41, id, METHOD_BUFFERED, FILE_ANY_ACCESS)
    //   IOCTL_BTH_DISCONNECT_DEVICE      = BTH_CTL(0x03)
    //                                    = (0x41 << 16) | (0x03 << 2) = 0x0041000C
    //
    // The input buffer is a BTH_ADDR, which is a bare ULONGLONG.
    // ------------------------------------------------------------------

    private const uint IoctlBthDisconnectDevice = 0x0041000C;

    private const uint ServiceEnable = 1;

    private const int ErrorAccessDenied = 5;
    private const int ErrorInvalidFunction = 1;
    private const int ErrorNotSupported = 50;
    private const int ErrorDeviceNotConnected = 1167;

    [StructLayout(LayoutKind.Sequential)]
    private struct BluetoothFindRadioParams
    {
        public int dwSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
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
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string szName;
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

    // DllImport rather than LibraryImport throughout this block: these signatures
    // carry a ByValTStr string inside a struct, which the source generator cannot
    // marshal. The generated-marshalling rule in this repository is about P/Invokes
    // the generator can actually handle.

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(
        ref BluetoothFindRadioParams parameters, out IntPtr radio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindRadioClose(IntPtr find);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(
        ref BluetoothDeviceSearchParams parameters, ref BluetoothDeviceInfo info);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextDevice(IntPtr find, ref BluetoothDeviceInfo info);

    [DllImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindDeviceClose(IntPtr find);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothEnumerateInstalledServices(
        IntPtr radio, ref BluetoothDeviceInfo info, ref uint count, [Out] Guid[]? guids);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern uint BluetoothSetServiceState(
        IntPtr radio, ref BluetoothDeviceInfo info, ref Guid service, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr device, uint code,
        byte[]? inBuffer, uint inSize,
        byte[]? outBuffer, uint outSize,
        out uint returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
