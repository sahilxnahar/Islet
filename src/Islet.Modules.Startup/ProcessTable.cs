// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Islet.Modules.Startup;

/// <summary>
/// Every running process and what it has used so far, in one call.
///
/// <c>NtQuerySystemInformation</c> rather than <c>Process</c>: asked process by
/// process, Windows refuses the elevated ones to an unelevated program, and those
/// include two of the startup programs on the laptop this was written on. The single
/// table has the counters for all of them, which is how Task Manager lists them too.
/// It also opens nothing, so nothing has to be closed.
/// </summary>
internal static partial class ProcessTable
{
    private const int SystemProcessInformation = 5;
    private const int SystemProcessIdInformation = 88;
    private const int LengthMismatch = unchecked((int)0xC0000004);

    internal static List<ProcessRow> Read()
    {
        // The offsets below are the 64-bit layout, which is all Islet ships.
        if (IntPtr.Size != 8) return [];

        var drives = Drives();
        var size = 1024 * 1024;

        for (var attempt = 0; attempt < 6; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, buffer, size, out var needed);
                if (status == LengthMismatch)
                {
                    // Processes come and go between the two calls, hence the room to spare.
                    size = Math.Max(size * 2, needed + (128 * 1024));
                    continue;
                }

                return status == 0 ? Rows(buffer, drives) : [];
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return [];
    }

    private static List<ProcessRow> Rows(IntPtr buffer, List<(string Device, string Letter)> drives)
    {
        var rows = new List<ProcessRow>(512);

        for (var at = buffer; ;)
        {
            var id = (int)Marshal.ReadInt64(at, 80);

            // 0 is the idle process, which has no name and is not a program.
            if (id != 0)
            {
                var nameBytes = Marshal.ReadInt16(at, 56);
                var namePointer = Marshal.ReadIntPtr(at, 64);
                var name = nameBytes > 0 && namePointer != IntPtr.Zero
                    ? Marshal.PtrToStringUni(namePointer, nameBytes / 2)
                    : "";

                rows.Add(new ProcessRow(
                    id,
                    (int)Marshal.ReadInt64(at, 88),
                    Marshal.ReadInt32(at, 100),
                    name,
                    ImagePath(id, drives),
                    DateTime.FromFileTimeUtc(Math.Max(0, Marshal.ReadInt64(at, 32))),
                    TimeSpan.FromTicks(Marshal.ReadInt64(at, 40) + Marshal.ReadInt64(at, 48)),
                    Marshal.ReadInt64(at, 232),
                    Marshal.ReadInt64(at, 200),
                    Marshal.ReadInt64(at, 8)));
            }

            var next = Marshal.ReadInt32(at, 0);
            if (next == 0) return rows;
            at += next;
        }
    }

    /// <summary>The program file, asked by number so no handle and no permission is needed.</summary>
    private static string? ImagePath(int id, List<(string Device, string Letter)> drives)
    {
        const int Bytes = 2048;
        var text = Marshal.AllocHGlobal(Bytes);
        try
        {
            var query = new ProcessIdInformation { ProcessId = id, MaximumLength = Bytes, Buffer = text };
            if (NtQueryProcessImage(SystemProcessIdInformation, ref query, Marshal.SizeOf<ProcessIdInformation>(), out _) != 0
                || query.Length == 0) return null;

            var device = Marshal.PtrToStringUni(text, query.Length / 2);
            foreach (var (name, letter) in drives)
            {
                if (device.StartsWith(name + @"\", StringComparison.OrdinalIgnoreCase)) return letter + device[name.Length..];
            }

            return device;
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>Windows names a running program by device; people and the registry name it by drive letter.</summary>
    private static List<(string Device, string Letter)> Drives()
    {
        var drives = new List<(string, string)>();
        var target = new char[1024];

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            var length = QueryDosDevice($"{letter}:", target, target.Length);
            if (length <= 0) continue;

            var end = Array.IndexOf(target, '\0');
            if (end > 0) drives.Add((new string(target, 0, end), $"{letter}:"));
        }

        return drives;
    }

    /// <summary>The session this program is in, and when the person signed in to it.</summary>
    internal static (int Session, DateTime? SignedInUtc) SignIn()
    {
        const int SessionInfo = 24;
        const int CurrentSession = -1;
        const int LogonTimeOffset = 200;

        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var session = self.SessionId;

        if (!WTSQuerySessionInformation(IntPtr.Zero, CurrentSession, SessionInfo, out var buffer, out var bytes))
        {
            Core.Log.Write($"startup: no sign-in time: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
            return (session, null);
        }

        try
        {
            if (bytes < LogonTimeOffset + 8) return (session, null);
            var time = Marshal.ReadInt64(buffer, LogonTimeOffset);
            return (session, time > 0 ? DateTime.FromFileTimeUtc(time) : null);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessIdInformation
    {
        public nint ProcessId;
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQuerySystemInformation(int kind, IntPtr buffer, int length, out int needed);

    [LibraryImport("ntdll.dll", EntryPoint = "NtQuerySystemInformation")]
    private static partial int NtQueryProcessImage(int kind, ref ProcessIdInformation buffer, int length, out int needed);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int QueryDosDevice(string device, [Out] char[] target, int length);

    [LibraryImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformation(IntPtr server, int session, int kind, out IntPtr buffer, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(IntPtr buffer);
}
