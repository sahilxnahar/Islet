// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;

namespace Islet.Core;

public sealed record ListeningPort(
    int Port,
    string Address,
    int ProcessId,
    string ProcessName,
    bool IsIpv6);

/// <summary>
/// What is listening on which port, and whose it is.
///
/// "Port 3000 is already in use" is one of the most common ways a developer's
/// day stalls, and Windows gives no built-in way to answer it short of
/// `netstat -ano` followed by reading a pid out of a wall of text and looking
/// it up by hand.
///
/// This uses GetExtendedTcpTable rather than shelling out to netstat: no
/// process spawn, no console window flicker, no output parsing that breaks in
/// another display language.
/// </summary>
public static partial class Ports
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;

    /// <summary>TCP_TABLE_OWNER_PID_LISTENER.</summary>
    private const int TableOwnerPidListener = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct TcpRowOwnerPid
    {
        public uint state;
        public uint localAddr;
        public uint localPort;
        public uint remoteAddr;
        public uint remotePort;
        public uint owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Tcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] localAddr;
        public uint localScopeId;
        public uint localPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] remoteAddr;
        public uint remoteScopeId;
        public uint remotePort;
        public uint state;
        public uint owningPid;
    }

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(
        IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order,
        int family, int tableClass, int reserved);

    /// <summary>Every TCP port currently being listened on, lowest first.</summary>
    public static IReadOnlyList<ListeningPort> Listening()
    {
        var found = new List<ListeningPort>();
        found.AddRange(Read(AfInet));
        found.AddRange(Read(AfInet6));

        // A service bound to both stacks shows up twice; one row per port is
        // what anyone actually wants to see.
        return [.. found
            .GroupBy(p => p.Port)
            .Select(g => g.First())
            .OrderBy(p => p.Port)];
    }

    private static List<ListeningPort> Read(int family)
    {
        var rows = new List<ListeningPort>();
        var size = 0;

        // First call asks how much room the table needs; it is expected to fail
        // with ERROR_INSUFFICIENT_BUFFER (122).
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, TableOwnerPidListener, 0);
        if (size <= 0) return rows;

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, family, TableOwnerPidListener, 0) != 0)
                return rows;

            var count = Marshal.ReadInt32(buffer);
            var cursor = IntPtr.Add(buffer, 4);
            var ipv6 = family == AfInet6;
            var stride = ipv6 ? Marshal.SizeOf<Tcp6RowOwnerPid>() : Marshal.SizeOf<TcpRowOwnerPid>();

            for (var i = 0; i < count; i++)
            {
                int port;
                uint pid;
                string address;

                if (ipv6)
                {
                    var row = Marshal.PtrToStructure<Tcp6RowOwnerPid>(cursor);
                    port = PortFrom(row.localPort);
                    pid = row.owningPid;
                    address = new IPAddress(row.localAddr).ToString();
                }
                else
                {
                    var row = Marshal.PtrToStructure<TcpRowOwnerPid>(cursor);
                    port = PortFrom(row.localPort);
                    pid = row.owningPid;
                    address = new IPAddress(row.localAddr).ToString();
                }

                rows.Add(new ListeningPort(port, address, (int)pid, NameOf((int)pid), ipv6));
                cursor = IntPtr.Add(cursor, stride);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return rows;
    }

    /// <summary>
    /// The port arrives as a DWORD holding two bytes in network order, so the
    /// low byte is the high half of the number. Reading it as a plain int gives
    /// nonsense like 47873 for port 443.
    /// </summary>
    private static int PortFrom(uint raw) => ((int)raw & 0xFF) << 8 | ((int)raw >> 8 & 0xFF);

    private static string NameOf(int pid)
    {
        if (pid <= 0) return "System";

        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // A process that exited between the table read and here, or one at a
            // higher integrity level than us.
            return "(pid " + pid.ToString(System.Globalization.CultureInfo.CurrentCulture) + ")";
        }
    }

    /// <summary>
    /// Ends the process holding a port. Asks politely first — a dev server given
    /// a chance to close usually cleans up its own child processes and temporary
    /// files, which a hard kill does not.
    /// </summary>
    public static (bool Ok, string Message) Free(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var name = process.ProcessName;

            if (process.CloseMainWindow() && process.WaitForExit(2000))
                return (true, $"{name} closed.");

            process.Kill(entireProcessTree: true);
            return process.WaitForExit(4000)
                ? (true, $"{name} stopped.")
                : (false, $"{name} did not stop.");
        }
        catch (ArgumentException)
        {
            return (true, "That process had already gone.");
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.ComponentModel.Win32Exception
                                       or NotSupportedException)
        {
            // Almost always a service or a process running as another user:
            // stopping it would need administrator, which Islet will not take.
            return (false, "Windows would not let Islet stop that one: " + ex.Message);
        }
    }
}
