// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Text;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Asks Windows which attached devices know how much charge they have left.
///
/// Three routes were tried on the machine this was written on, and only one of them
/// came back with a number. The findings are in this module's README in full; the
/// short version is why this file looks the way it does:
///
///   <b>DEVPKEY_Device_BatteryLevel, through SetupAPI.</b> This one. One pass over
///   every present device, reading one byte property. On the test machine 1 device
///   out of 209 carried it and the value was right. It needs no connection to the
///   device, no pairing dialog, no WinRT and no permissions, and it is the same
///   number Windows itself shows under Bluetooth &amp; devices — because it is
///   literally the property Windows fills in.
///
///   <b>The HID power device usage pages (0x84 and 0x85).</b> Enumerated every HID
///   collection on the machine, opened each one, read its capabilities and looked
///   for a feature report on the power pages. Nine collections, none of them on
///   those pages, nothing to read. That is an honest negative rather than a failure:
///   this laptop's only HID is its built-in I2C touchpad, which is wired and has no
///   battery to report. The route is real and would work for a wireless receiver
///   that exposes it — it just has nothing to say here, and it costs a file handle
///   per device to find that out, which is why it is not in the shipped path.
///
///   <b>Windows.Devices.Bluetooth and the GATT battery service.</b> Found the
///   service, and then the read threw, because reading a GATT characteristic forces
///   a connection to a device that was sitting disconnected. A background poll that
///   wakes a phone or a headset every five minutes to ask about its battery is a
///   worse feature than not having the feature, quite apart from dragging in the
///   24 MB WinRT projection that the island already goes out of its way to load
///   lazily.
///
/// So: one property, read with the cheapest call that can read it.
/// </summary>
internal static partial class DeviceBatteries
{
    private static bool _warnedOnce;

    /// <summary>
    /// Every present device that reports a battery level, with its friendly name.
    ///
    /// Takes a few milliseconds and allocates a little: it walks the whole present
    /// device list, which is a couple of hundred entries on a laptop. That is why it
    /// is on a five-minute timer and on a background thread, and why nothing calls
    /// it during startup.
    /// </summary>
    internal static List<DeviceBattery> Read()
    {
        var found = new List<DeviceBattery>();

        var set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DigcfAllClasses | DigcfPresent);
        if (set == InvalidHandle)
        {
            WarnOnce("SetupDiGetClassDevs failed");
            return found;
        }

        try
        {
            var info = new DevInfoData { Size = Marshal.SizeOf<DevInfoData>() };

            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
            {
                if (!TryReadByte(set, ref info, BatteryLevelKey, out var level)) continue;

                // 0 is a real reading and 100 is a real reading; anything above that
                // is a driver that has put something else in the byte, and a device
                // claiming 200% is not one to warn anybody about.
                if (level > 100) continue;

                var id = TryReadString(set, ref info, InstanceIdKey, out var instance) ? instance : null;
                if (string.IsNullOrEmpty(id)) continue;

                var name = TryReadString(set, ref info, FriendlyNameKey, out var friendly) ? friendly
                         : TryReadString(set, ref info, DeviceDescKey, out var desc) ? desc
                         : "A device";

                found.Add(new DeviceBattery(id, name, level));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            WarnOnce($"device batteries unavailable ({ex.GetType().Name})");
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return found;
    }

    /// <summary>
    /// Says so in the log the first time, and never again.
    ///
    /// This runs on a five-minute timer for as long as Islet is up. Something that
    /// fails will fail every time, and a log file with three hundred copies of the
    /// same line in it is a log file nobody reads.
    /// </summary>
    private static void WarnOnce(string what)
    {
        if (_warnedOnce) return;

        _warnedOnce = true;
        Log.Write($"island: {what}");
    }

    private static bool TryReadByte(IntPtr set, ref DevInfoData info, DevPropKey key, out int value)
    {
        value = 0;

        var buffer = new byte[8];
        if (!SetupDiGetDeviceProperty(set, ref info, ref key, out var type, buffer, buffer.Length, out var size, 0))
            return false;

        if (type != DevPropTypeByte || size < 1) return false;

        value = buffer[0];
        return true;
    }

    private static bool TryReadString(IntPtr set, ref DevInfoData info, DevPropKey key, out string value)
    {
        value = "";

        // 512 characters is far more than any device name or instance id, and a
        // fixed buffer avoids a second call per property to ask how long it is.
        var buffer = new byte[1024];
        if (!SetupDiGetDeviceProperty(set, ref info, ref key, out var type, buffer, buffer.Length, out var size, 0))
            return false;

        if (type != DevPropTypeString || size < 2) return false;

        value = Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
        return value.Length > 0;
    }

    // ------------------------------------------------------------------
    // Interop. SetupAPI has no managed equivalent, and the suite deliberately takes
    // no NuGet dependency for a handful of declarations.

    private static readonly IntPtr InvalidHandle = new(-1);

    private const uint DigcfPresent = 0x02;
    private const uint DigcfAllClasses = 0x04;
    private const uint DevPropTypeByte = 0x03;
    private const uint DevPropTypeString = 0x12;

    /// <summary>
    /// DEVPKEY_Device_BatteryLevel: a byte, 0 to 100, filled in by whichever bus
    /// driver knows. The GUID is from devpkey.h and is not going to change.
    /// </summary>
    private static DevPropKey BatteryLevelKey =>
        new() { Format = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Property = 2 };

    private static DevPropKey FriendlyNameKey =>
        new() { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Property = 14 };

    private static DevPropKey DeviceDescKey =>
        new() { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Property = 2 };

    private static DevPropKey InstanceIdKey =>
        new() { Format = new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), Property = 256 };

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid Format;
        public uint Property;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevInfoData
    {
        public int Size;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr parent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DevInfoData info);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceProperty(
        IntPtr set,
        ref DevInfoData info,
        ref DevPropKey key,
        out uint type,
        [Out] byte[] buffer,
        int bufferSize,
        out uint requiredSize,
        uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(IntPtr set);
}

/// <summary>
/// SHGetKnownFolderPath, for the one folder this module needs by name.
///
/// Downloads is a folder people move — onto a second drive, usually — and
/// <c>%USERPROFILE%\Downloads</c> stops being right the moment they do.
/// Environment.SpecialFolder has no entry for it at all.
/// </summary>
internal static partial class KnownFolders
{
    private static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");

    internal static string Downloads()
    {
        var buffer = IntPtr.Zero;
        try
        {
            var id = DownloadsFolder;
            return SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out buffer) == 0
                ? Marshal.PtrToStringUni(buffer) ?? ""
                : "";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return "";
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeCoTaskMem(buffer);
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
