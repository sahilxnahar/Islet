// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using static Islet.Modules.Files.Tests.Checks;

namespace Islet.Modules.Files.Tests;

/// <summary>
/// The two things that cannot be shown inside a temporary folder. Run with --live.
///
///   * Three small text files go to the real Recycle Bin, and stay there.
///   * A temporary folder is registered with Windows as a cloud folder, given one file
///     that is "only in the cloud" with nobody behind it, and taken off again. If the scan
///     tried to read that file it would fail or wait, not download anything.
/// </summary>
internal static partial class LiveChecks
{
    internal static void Run()
    {
        TheRecycleBin();
        ACloudFile();
    }

    private static void TheRecycleBin()
    {
        Section("Live: the Recycle Bin");
        using var box = new Sandbox();
        var mark = Guid.NewGuid().ToString("N");
        box.File("keep.htm", mark);
        var page = box.File("islet-check-page.htm", mark);
        var copy = box.File("islet-check-copy.txt", mark);
        var beside = box.File("islet-check-page_files\\picture.txt", "belongs to the page");

        var before = Recycler.StateOf(Recycler.VolumeOf(page)!);
        Ok($"the bin is one that keeps things ({FileWording.Size(before.Holds)} of {FileWording.Size(before.Capacity)})", before.Refusal(1000) is null);

        var report = DuplicateChecks.Scan(box.Root);
        string?[] went = [];
        var removal = new DuplicateRemoval(report, _ => false)
        {
            Send = (paths, owner) => { var to = Recycler.Send(paths, owner); went = [.. to]; return to; },
        };

        var result = removal.Remove(new HashSet<string> { page, copy }, IntPtr.Zero, null, CancellationToken.None);
        Ok("both went", result.Removed.Count == 2 && !File.Exists(page) && !File.Exists(copy), string.Join(" ", result.Kept));
        Ok("the one that stays stayed", File.ReadAllText(box.At("keep.htm")) == mark);
        Ok("so did the folder that goes with the page", File.Exists(beside));
        Ok("and they are in the bin, whole", went.Length == 2 && went.All(p => p!.Contains("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) && File.ReadAllText(p) == mark),
            string.Join(" ", went));
        Console.WriteLine("        (left in the Recycle Bin: islet-check-page.htm and islet-check-copy.txt)");
    }

    private static void ACloudFile()
    {
        Section("Live: a file that is only in the cloud");
        using var box = new Sandbox();
        var contents = new byte[200_000];
        box.Bytes("cloud\\here.bin", contents);
        var cloud = box.At("cloud");

        var error = Register(cloud);
        if (error != 0) { Skip($"Windows would not register a cloud folder (0x{error:X8})"); return; }

        try
        {
            error = Placeholder(cloud, "away.bin", contents.Length);
            Ok("a file with no contents here was made", error == 0, $"0x{error:X8}");
            var away = Path.Combine(cloud, "away.bin");
            var attributes = File.GetAttributes(away);
            Ok($"Windows marks it as fetched when read ({(uint)attributes:X})", ((uint)attributes & 0x00400000) != 0);

            var report = DuplicateChecks.Scan(cloud);
            Ok("the scan leaves it alone and says so", report is { Skipped.CloudOnly: 1, Skipped.Unreadable: 0, Groups.Count: 0, FilesSeen: 2 });
            Ok("asking its date does not fetch it", PhotoDate.Read(away) is null);
            Ok("it is still only in the cloud", ((uint)File.GetAttributes(away) & 0x00400000) != 0);
        }
        finally
        {
            File.Delete(Path.Combine(cloud, "away.bin"));
            Ok("the folder is an ordinary one again", CfUnregisterSyncRoot(cloud) == 0);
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
