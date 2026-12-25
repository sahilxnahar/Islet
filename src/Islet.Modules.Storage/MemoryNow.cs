// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Storage;

/// <summary>What Windows says about its memory as a whole, in bytes.</summary>
/// <param name="Total">All that Windows can use.</param>
/// <param name="Cache">Holds files that were read before. Given up the moment something needs the room.</param>
internal readonly record struct MemoryLists(long Total, long Free, long Cache, long Installed);

/// <summary>
/// Where all the memory is, in parts that add up to the whole.
///
/// Four of them Windows counts itself, and the programs' own memory is a sum over the processes.
/// The fifth, Windows itself, is what is left: the kernel and its drivers, the graphics chip's
/// share, what several programs use together, and what is waiting to be written to the disk. Nothing an ordinary program may ask lists
/// those one by one, so the page says that it is the rest.
/// </summary>
internal sealed record MemoryNow(long Total, long Programs, long System, long Compressed, long Cache, long Free, long KeptForDevices)
{
    /// <summary>What Task Manager calls "in use".</summary>
    internal long InUse => Programs + System + Compressed;

    internal static MemoryNow From(MemoryLists lists, long programs, long compressed)
    {
        var cache = Math.Min(lists.Cache, lists.Total);
        var free = Math.Min(lists.Free, lists.Total - cache);
        var inUse = lists.Total - cache - free;

        // The parts were read a moment apart, so on a bad day they come to more than there is.
        compressed = Math.Min(compressed, inUse);
        programs = Math.Min(programs, inUse - compressed);
        return new MemoryNow(lists.Total, programs, inUse - compressed - programs, compressed, cache, free, Math.Max(0, lists.Installed - lists.Total));
    }

    internal static MemoryLists? Lists()
    {
        var status = new NativeMethods.MemoryStatus { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatus>() };
        if (!NativeMethods.GlobalMemoryStatus(ref status)) return null;
        var total = (long)status.TotalPhysical;
        _ = NativeMethods.GetPhysicallyInstalledSystemMemory(out var installed);

        // Counts of pages: empty, free, changed, changed and not to be written, broken, and then
        // the cache by how likely it is to be wanted again, in eight.
        const int Counts = 5 + 8;
        const int Bytes = (Counts + 8 + 1) * 8;
        var buffer = Marshal.AllocHGlobal(Bytes);
        try
        {
            if (NativeMethods.NtQuerySystemInformation(NativeMethods.SystemMemoryListInformation, buffer, Bytes, out _) != 0)
            {
                // Less is known then: what is free and what is cache are one figure.
                return new MemoryLists(total, 0, (long)status.AvailablePhysical, installed * 1024);
            }

            long Pages(int at) => Marshal.ReadInt64(buffer, at * 8) * Environment.SystemPageSize;
            var cache = 0L;
            for (var i = 5; i < Counts; i++) cache += Pages(i);
            return new MemoryLists(total, Pages(0) + Pages(1), cache, installed * 1024);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
