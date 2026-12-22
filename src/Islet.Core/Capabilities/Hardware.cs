// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Islet.Core;

/// <summary>
/// The four questions about the machine that nothing in Islet already answered:
/// what the firmware calls it, how many cores it really has, whether it has a lid,
/// and which display adapters are installed.
///
/// Everything else the capability service needs is taken from a probe that was
/// already here — <see cref="Power"/>, <see cref="Screens"/>,
/// <see cref="SystemStats"/>, <see cref="DiskAndNetwork"/>, <see cref="Sensors"/>,
/// <see cref="Temperatures"/>, <see cref="AccessoryBattery"/> — because a second
/// way of asking the same question is a second thing to keep true.
///
/// No WMI anywhere in this file. WMI answers all four, and costs tens of
/// milliseconds per query, holds a connection, and on a machine with a damaged
/// repository throws from a call that cannot be made to not throw. Two registry
/// keys and two Win32 calls cost nothing and cannot fail that way. The Display
/// module does use WMI for the built-in panel's brightness, which is why that one
/// answer arrives here through a seam rather than being asked again.
/// </summary>
internal static partial class Hardware
{
    // ---- firmware identity -------------------------------------------------

    private const string BiosKey = @"HARDWARE\DESCRIPTION\System\BIOS";
    private const string ProcessorKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";

    /// <summary>
    /// What SMBIOS told Windows at boot, as Windows wrote it down.
    ///
    /// Observed on the development machine: SystemManufacturer "HP",
    /// SystemProductName "Victus by HP Gaming Laptop 15-fa1xxx", BaseBoardProduct
    /// "8BB2", BIOSVersion "F.23". Every value is a string a vendor typed, so every
    /// one goes through <see cref="FirmwareIdentity.Clean"/> before it is shown.
    /// </summary>
    internal static FirmwareIdentity ReadFirmware()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(BiosKey);
            if (key is null) return FirmwareIdentity.Nothing;

            return new FirmwareIdentity(
                Manufacturer: Text(key, "SystemManufacturer"),
                Model: Text(key, "SystemProductName"),
                Family: Text(key, "SystemFamily"),
                BoardManufacturer: Text(key, "BaseBoardManufacturer"),
                Board: Text(key, "BaseBoardProduct"),
                BoardVersion: Text(key, "BaseBoardVersion"),
                BiosVendor: Text(key, "BIOSVendor"),
                BiosVersion: Text(key, "BIOSVersion"),
                BiosDate: Text(key, "BIOSReleaseDate"));
        }
        catch (Exception ex)
        {
            Log.Write($"capabilities: could not read the BIOS key: {ex.Message}");
            return FirmwareIdentity.Nothing;
        }
    }

    /// <summary>The processor's own brand string. Null if the key has moved or is unreadable.</summary>
    internal static string? ReadProcessorName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ProcessorKey);
            return key is null ? null : FirmwareIdentity.Clean(Text(key, "ProcessorNameString"));
        }
        catch (Exception ex)
        {
            Log.Write($"capabilities: could not read the processor key: {ex.Message}");
            return null;
        }
    }

    private static string? Text(RegistryKey key, string name) => key.GetValue(name) as string;

    // ---- how many cores, really -------------------------------------------

    private const int RelationProcessorCore = 0;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLogicalProcessorInformationEx(
        int relationship, IntPtr buffer, ref uint returnedLength);

    /// <summary>
    /// Physical cores, counted rather than divided.
    ///
    /// <c>Environment.ProcessorCount</c> is 12 on this laptop and the chip has 8
    /// cores: four performance cores with hyper-threading and four efficiency cores
    /// without. Dividing by two — the old rule — gives 6, which is not a number this
    /// machine has anything to do with. The only honest count is the one the kernel
    /// keeps, which is one <c>RelationProcessorCore</c> record per physical core.
    ///
    /// Returns null rather than a guess when the call fails. The records are
    /// variable-length, so this walks them by the Size field in each header rather
    /// than by a fixed stride.
    /// </summary>
    internal static int? ReadPhysicalCores()
    {
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0) return null;

        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length)) return null;

            var count = 0;
            var offset = 0;
            while (offset + 8 <= (int)length)
            {
                // Each record: int Relationship, int Size, then a payload we do not read.
                var size = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0) break;

                count++;
                offset += size;
            }

            return count > 0 ? count : null;
        }
        catch (Exception ex)
        {
            Log.Write($"capabilities: could not count physical cores: {ex.Message}");
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // ---- lid and battery bay ----------------------------------------------

    private const int SystemPowerCapabilitiesLevel = 4;

    /// <summary>
    /// SYSTEM_POWER_CAPABILITIES. Every BOOLEAN is declared as a byte so that the
    /// whole struct is blittable and LibraryImport can marshal it without a
    /// hand-written copy. The call refuses a buffer that is not exactly this size,
    /// so the tail — the battery scales and the wake states — has to be here even
    /// though nothing reads it.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerCapabilities
    {
        public byte PowerButtonPresent;
        public byte SleepButtonPresent;
        public byte LidPresent;
        public byte SystemS1;
        public byte SystemS2;
        public byte SystemS3;
        public byte SystemS4;
        public byte SystemS5;
        public byte HiberFilePresent;
        public byte FullWake;
        public byte VideoDimPresent;
        public byte ApmPresent;
        public byte UpsPresent;
        public byte ThermalControl;
        public byte ProcessorThrottle;
        public byte ProcessorMinThrottle;
        public byte ProcessorMaxThrottle;
        public byte FastSystemS4;
        public byte Hiberboot;
        public byte WakeAlarmPresent;
        public byte AoAc;
        public byte DiskSpinDown;
        public byte HiberFileType;
        public byte AoAcConnectivitySupported;
        public byte Spare0;
        public byte Spare1;
        public byte Spare2;
        public byte Spare3;
        public byte Spare4;
        public byte Spare5;
        public byte SystemBatteriesPresent;
        public byte BatteriesAreShortTerm;
        public uint Scale0Granularity;
        public uint Scale0Capacity;
        public uint Scale1Granularity;
        public uint Scale1Capacity;
        public uint Scale2Granularity;
        public uint Scale2Capacity;
        public int AcOnLineWake;
        public int SoftLidWake;
        public int RtcWake;
        public int MinDeviceWakeState;
        public int DefaultLowLatencyWake;
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint CallNtPowerInformation(
        int informationLevel,
        IntPtr inputBuffer,
        uint inputBufferLength,
        out SystemPowerCapabilities outputBuffer,
        uint outputBufferLength);

    /// <summary>
    /// Is there a lid, and is there a battery bay.
    ///
    /// This is the laptop-or-desktop question, and it is asked this way rather than
    /// through the SMBIOS chassis type because the chassis type is a number a vendor
    /// fills in by hand. A lid is hardware: the firmware either enumerates a lid
    /// switch or it does not.
    ///
    /// Note that the battery bay is a different question from
    /// <see cref="Power.Read"/>'s HasBattery. A laptop with its battery removed, or
    /// a tablet dock, has a bay and no battery.
    /// </summary>
    internal static ChassisFacts ReadChassis()
    {
        try
        {
            var size = (uint)Marshal.SizeOf<SystemPowerCapabilities>();
            var status = CallNtPowerInformation(
                SystemPowerCapabilitiesLevel, IntPtr.Zero, 0, out var caps, size);

            // STATUS_SUCCESS is 0. Anything else and we know nothing, which is a
            // different answer from "desktop".
            if (status != 0)
            {
                Log.Write($"capabilities: CallNtPowerInformation returned 0x{status:X8}");
                return ChassisFacts.Unknown;
            }

            return ChassisFacts.From(caps.LidPresent != 0, caps.SystemBatteriesPresent != 0);
        }
        catch (Exception ex)
        {
            Log.Write($"capabilities: could not read power capabilities: {ex.Message}");
            return ChassisFacts.Unknown;
        }
    }

    // ---- display adapters --------------------------------------------------

    private const string DisplayClassKey =
        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>
    /// Every installed display adapter, from the display driver class key.
    ///
    /// Not <c>EnumDisplayDevices</c>, which this codebase already uses in
    /// <see cref="Screens"/>: that enumerates adapters that have a monitor attached,
    /// and the whole point of the question is the adapter that does not — a laptop's
    /// discrete GPU drives nothing of its own under hybrid graphics. Observed here:
    /// subkey 0000 is "Intel(R) UHD Graphics" and 0001 is "NVIDIA GeForce RTX 2050",
    /// and only the Intel one appears as a display device.
    /// </summary>
    internal static IReadOnlyList<DisplayAdapter> ReadAdapters()
    {
        var found = new List<DisplayAdapter>();

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
            if (root is null) return found;

            foreach (var name in root.GetSubKeyNames())
            {
                // The class key also holds Properties, Configuration and similar
                // bookkeeping subkeys. An instance is four digits.
                if (name.Length != 4 || !int.TryParse(name, out _)) continue;

                using var instance = root.OpenSubKey(name);
                var description = FirmwareIdentity.Clean(instance?.GetValue("DriverDesc") as string);
                if (description is null) continue;

                var provider = FirmwareIdentity.Clean(instance?.GetValue("ProviderName") as string);
                found.Add(new DisplayAdapter(
                    description, provider, MachineQuestions.ClassifyAdapter(description, provider)));
            }
        }
        catch (Exception ex)
        {
            Log.Write($"capabilities: could not read display adapters: {ex.Message}");
        }

        return found;
    }

}
