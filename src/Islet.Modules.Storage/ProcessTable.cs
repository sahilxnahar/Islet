// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;

namespace Islet.Modules.Storage;

/// <summary>One running process.</summary>
/// <param name="Private">The memory that is in use by this one and by no other.</param>
internal readonly record struct ProcessRow(int Id, int Parent, long Started, string Name, string? Path, long Private);

/// <summary>
/// Every process and what it uses, in one call and without opening any of them.
///
/// Asked one by one, Windows refuses an ordinary program the elevated ones, and they would be
/// missing from the sum. The same table is where Task Manager has them from.
/// </summary>
internal sealed class ProcessTable
{
    private int _size = 1024 * 1024;

    /// <summary>
    /// The file of each program, by its number and when it started. That does not change while it
    /// runs, and asking for all of them each time was most of what the page cost.
    /// </summary>
    private Dictionary<(int, long), string?> _paths = [];
    private List<(string Device, string Letter)>? _drives;

    internal List<ProcessRow> Read()
    {
        // The offsets below are the 64-bit layout, which is all Islet ships.
        if (IntPtr.Size != 8) return [];

        for (var attempt = 0; attempt < 6; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(_size);
            try
            {
                var status = NativeMethods.NtQuerySystemInformation(NativeMethods.SystemProcessInformation, buffer, _size, out var needed);
                if (status == 0) return Rows(buffer);
                if (status != NativeMethods.LengthMismatch) return [];

                // Processes come and go between the two calls, hence the room to spare.
                _size = Math.Max(_size * 2, needed + (128 * 1024));
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return [];
    }

    private List<ProcessRow> Rows(IntPtr buffer)
    {
        _drives ??= Drives();
        var rows = new List<ProcessRow>(_paths.Count + 16);
        var paths = new Dictionary<(int, long), string?>(_paths.Count + 16);
        for (var at = buffer; ;)
        {
            // Nought is the one that stands for the processor having nothing to do.
            if ((int)Marshal.ReadInt64(at, 80) is var id and not 0)
            {
                var started = Marshal.ReadInt64(at, 32);
                var letters = Marshal.ReadInt16(at, 56) / 2;
                var name = letters > 0 && Marshal.ReadIntPtr(at, 64) is var text && text != IntPtr.Zero ? Marshal.PtrToStringUni(text, letters) : "";
                if (!_paths.TryGetValue((id, started), out var path)) path = PathOf(id);
                paths[(id, started)] = path;
                rows.Add(new ProcessRow(id, (int)Marshal.ReadInt64(at, 88), started, name, path, Marshal.ReadInt64(at, 8)));
            }

            var next = Marshal.ReadInt32(at, 0);
            if (next == 0) break;
            at += next;
        }

        _paths = paths;
        return rows;
    }

    /// <summary>Asked by number, so that no permission is needed.</summary>
    private string? PathOf(int id)
    {
        const int Bytes = 2048;
        var text = Marshal.AllocHGlobal(Bytes);
        try
        {
            var query = new NativeMethods.ProcessIdInformation { ProcessId = id, MaximumLength = Bytes, Buffer = text };
            if (NativeMethods.NtQueryProcessImage(NativeMethods.SystemProcessIdInformation, ref query, Marshal.SizeOf<NativeMethods.ProcessIdInformation>(), out _) != 0
                || query.Length == 0) return null;

            // Windows names a running program by device, and people by letter.
            var device = Marshal.PtrToStringUni(text, query.Length / 2);
            foreach (var (name, letter) in _drives!)
                if (device.StartsWith(name + @"\", StringComparison.OrdinalIgnoreCase)) return letter + device[name.Length..];

            // The parts of Windows that have no file are called by one word here.
            return Path.IsPathFullyQualified(device) ? device : null;
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    private static List<(string Device, string Letter)> Drives()
    {
        var drives = new List<(string, string)>();
        var target = new char[1024];
        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            if (NativeMethods.QueryDosDevice($"{letter}:", target, target.Length) > 0 && Array.IndexOf(target, '\0') is var end and > 0)
                drives.Add((new string(target, 0, end), $"{letter}:"));
        }

        return drives;
    }
}
