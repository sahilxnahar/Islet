// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Storage.Harness;

/// <summary>
/// Files that are only in the cloud, in a folder of our own that Windows is told belongs to a cloud
/// program for as long as this takes. There is no such program, so anything that tried to fetch
/// one would fail after a wait, and be seen.
/// </summary>
internal static partial class Program
{
    private static void Cloud()
    {
        const int Long = 200_000;
        var cloud = Directory.CreateDirectory(Path.Combine(Log.Directory, "files", "cloud")).FullName;
        File.WriteAllBytes(Path.Combine(cloud, "here.bin"), new byte[65536]);
        var error = Register(cloud);
        if (error != 0)
        {
            Check("Windows takes the folder for a cloud folder", false, $"0x{error:X8}");
            return;
        }

        var away = Path.Combine(cloud, "away.bin");
        try
        {
            Check("a file with no contents here was made", Placeholder(cloud, "away.bin", Long) == 0);
            using (var scan = new DiskScan(Disk.RealPath(cloud)!))
            {
                scan.Finished.Wait();
                var tally = scan.Tree.Tally;
                Check("it takes no room, and how long it is is known", tally is { Files: 2, Size: 65536, OnlineFiles: 1, OnlineSize: Long, Links: 0, Refused: 0 }, $"{tally.Size} of {tally.Length}, online {tally.OnlineFiles}, {tally.OnlineSize}");
                Check("quickly, so nothing was waited for", scan.Took.TotalSeconds < 5, $"{scan.Took.TotalMilliseconds:0} ms");
            }

            var remover = new Remover(static () => new Places([], @"C:\nobody\nobody", [], static () => []), new Recycler());
            var why = remover.Examine(Disk.RealPath(away)!).Refusal;
            Check("it is not moved to the Recycle Bin", why?.Contains("only online", StringComparison.Ordinal) == true, why);
            Check("the folder is known to be kept online, and the one it is in is not", Places.IsKeptOnline(Path.Combine(cloud, "here.bin")) && Places.IsKeptOnline(cloud) && !Places.IsKeptOnline(Path.GetDirectoryName(cloud)!));
            Check("after all that it is still only in the cloud", ((uint)File.GetAttributes(away) & 0x00400000) != 0);
        }
        finally
        {
            File.Delete(away);
            Check("the folder is an ordinary one again", CfUnregisterSyncRoot(cloud) == 0);
        }
    }

    private static int Register(string folder)
    {
        var name = Marshal.StringToHGlobalUni("Islet checks");
        var version = Marshal.StringToHGlobalUni("1");
        try
        {
            var registration = new Registration { Size = (uint)Marshal.SizeOf<Registration>(), Name = name, Version = version, Provider = Guid.NewGuid() };

            // Nothing is fetched except when a program reads, and every folder is already complete.
            var policies = new Policies { Size = (uint)Marshal.SizeOf<Policies>(), Hydration = 1, Population = 3 };
            return CfRegisterSyncRoot(folder, in registration, in policies, 0);
        }
        finally { Marshal.FreeHGlobal(name); Marshal.FreeHGlobal(version); }
    }

    private static int Placeholder(string folder, string file, long length)
    {
        var name = Marshal.StringToHGlobalUni(file);
        var identity = Marshal.AllocHGlobal(4);
        try
        {
            var now = DateTime.UtcNow.ToFileTimeUtc();
            var info = new PlaceholderInfo
            {
                Name = name, Creation = now, Access = now, Write = now, Change = now, Attributes = (uint)FileAttributes.Normal,
                Length = length, Identity = identity, IdentityLength = 4, Flags = 2,
            };
            var result = CfCreatePlaceholders(folder, ref info, 1, 0, out _);
            return result != 0 ? result : info.Result;
        }
        finally { Marshal.FreeHGlobal(name); Marshal.FreeHGlobal(identity); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Registration
    {
        public uint Size;
        public IntPtr Name;
        public IntPtr Version;
        public IntPtr Root;
        public uint RootLength;
        public IntPtr File;
        public uint FileLength;
        public Guid Provider;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Policies
    {
        public uint Size;
        public ushort Hydration;
        public ushort HydrationModifier;
        public ushort Population;
        public ushort PopulationModifier;
        public uint InSync;
        public uint HardLink;
        public uint Management;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PlaceholderInfo
    {
        public IntPtr Name;
        public long Creation;
        public long Access;
        public long Write;
        public long Change;
        public uint Attributes;
        private readonly uint _padding;
        public long Length;
        public IntPtr Identity;
        public uint IdentityLength;
        public uint Flags;
        public int Result;
        public long Usn;
    }

    [LibraryImport("cldapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CfRegisterSyncRoot(string folder, in Registration registration, in Policies policies, uint flags);

    [LibraryImport("cldapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CfUnregisterSyncRoot(string folder);

    [LibraryImport("cldapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CfCreatePlaceholders(string folder, ref PlaceholderInfo placeholder, uint count, uint flags, out uint made);
}
