// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Islet.Modules.Palette.Plugins;

/// <summary>How a run of a plug-in ended.</summary>
internal enum Ending
{
    Finished = 0,
    TooLong = 1,
    TooMuch = 2,

    /// <summary>Nobody wanted the answer any more.</summary>
    Stopped = 3,
    WouldNotStart = 4,
}

/// <param name="Error">Windows' reason for not starting it.</param>
internal sealed record Ran(Ending Ending, byte[] Output, int ExitCode = 0, int Error = 0);

/// <summary>
/// Runs a plug-in once: something in, something out, and then it is over, for it and for
/// everything it started.
///
/// By hand and not with <see cref="Process"/>, for two things that cannot do. The program is
/// in a job from its first instruction, so there is no moment in which it could start
/// something that is left behind. And it is given three handles and no others, where
/// Process gives a child whatever happens to be inheritable in all of Islet.
///
/// The job is not a cage. It ends what the program started in the ordinary way; one that
/// asks Windows to start something for it, as a scheduled task or a service, has got past
/// it. That is why the page says a plug-in can do anything, and does not say otherwise.
/// </summary>
internal static partial class PluginProcess
{
    /// <summary>Enough for a script that calls a few tools. A program that only starts itself stops here.</summary>
    internal const int MostPrograms = 16;

    private const long MostMemory = 512L * 1024 * 1024;

    /// <summary>What a pipe holds. More than is ever said to a plug-in, so that one that never reads holds nobody up.</summary>
    private const int PipeSize = 128 * 1024;

    /// <param name="program">The whole path. Nothing is searched for.</param>
    /// <param name="stale">Asked all the while whether anybody still wants this.</param>
    public static Ran Run(
        string program, string commandLine, string folder, ReadOnlySpan<byte> input, TimeSpan limit, int mostOutput, Func<bool> stale)
    {
        Debug.Assert(input.Length < PipeSize, "It would wait for somebody to read it.");

        using var job = Job();
        var (theirInput, input1) = Pipe(theyRead: true);
        var (output, theirOutput) = Pipe(theyRead: false);
        using var nowhere = Nowhere();

        using (theirInput)
        using (theirOutput)
        using (output)
        {
            using (input1)
            using (var writer = new FileStream(input1, FileAccess.Write, bufferSize: 0))
                writer.Write(input);

            var process = Start(program, commandLine, folder, job, [theirInput, theirOutput, nowhere], out var error);
            if (process is null) return new Ran(Ending.WouldNotStart, [], Error: error);

            using (process)
            {
                // Ours have to go, or the end of what it says would never come.
                theirInput.Dispose();
                theirOutput.Dispose();

                var ran = Listen(process, output, limit, mostOutput, stale);

                // And now all of it, whether or not it was done.
                TerminateJobObject(job, 1);
                _ = WaitForSingleObject(process, 1000);
                return ran;
            }
        }
    }

    private static Ran Listen(SafeProcessHandle process, SafeFileHandle output, TimeSpan limit, int most, Func<bool> stale)
    {
        const uint Signalled = 0;
        const int StillRunning = 259;

        var started = Stopwatch.GetTimestamp();
        using var pipe = new FileStream(output, FileAccess.Read, bufferSize: 0);
        var said = new MemoryStream();
        var ended = false;

        while (true)
        {
            // Looked at and not waited for, so there is no thread to be left hanging by a
            // program that keeps its end open.
            var open = PeekNamedPipe(output, 0, 0, 0, out var waiting, 0);
            while (open && waiting > 0)
            {
                var some = new byte[Math.Min(waiting, most + 1 - (int)said.Length)];
                var read = pipe.Read(some, 0, some.Length);
                said.Write(some, 0, read);
                if (said.Length > most) return new Ran(Ending.TooMuch, []);
                open = PeekNamedPipe(output, 0, 0, 0, out waiting, 0);
            }

            if (ended || !open)
            {
                GetExitCodeProcess(process, out var code);
                return new Ran(Ending.Finished, said.ToArray(), ExitCode: code == StillRunning ? 0 : code);
            }

            if (stale()) return new Ran(Ending.Stopped, []);
            if (Stopwatch.GetElapsedTime(started) > limit) return new Ran(Ending.TooLong, []);

            // Once more round after it has ended, for what it said last.
            ended = WaitForSingleObject(process, 10) == Signalled;
        }
    }

    private static SafeProcessHandle? Start(
        string program, string commandLine, string folder, SafeFileHandle job, SafeHandle[] given, out int error)
    {
        const int HandleList = 0x00020002, JobList = 0x0002000D;
        const uint HasAttributes = 0x00080000, NoWindow = 0x08000000, BelowNormal = 0x00004000;
        const int UseHandles = 0x100, NoBusyPointer = 0x80;

        nint size = 0;
        InitializeProcThreadAttributeList(0, 2, 0, ref size);
        var attributes = Marshal.AllocHGlobal(size);
        var handles = Marshal.AllocHGlobal(nint.Size * given.Length);
        var jobs = Marshal.AllocHGlobal(nint.Size);
        var line = Marshal.StringToHGlobalUni(commandLine);

        try
        {
            if (!InitializeProcThreadAttributeList(attributes, 2, 0, ref size)) throw new Win32Exception();

            for (var i = 0; i < given.Length; i++) Marshal.WriteIntPtr(handles, i * nint.Size, given[i].DangerousGetHandle());
            Marshal.WriteIntPtr(jobs, job.DangerousGetHandle());

            if (!UpdateProcThreadAttribute(attributes, 0, HandleList, handles, nint.Size * given.Length, 0, 0)
                || !UpdateProcThreadAttribute(attributes, 0, JobList, jobs, nint.Size, 0, 0)) throw new Win32Exception();

            var info = new StartupInfo
            {
                Size = Marshal.SizeOf<StartupInfo>(),
                Flags = UseHandles | NoBusyPointer,
                Input = given[0].DangerousGetHandle(),
                Output = given[1].DangerousGetHandle(),
                Error = given[2].DangerousGetHandle(),
                Attributes = attributes,
            };

            // Below normal, since it is started while somebody is typing.
            if (!CreateProcessW(program, line, 0, 0, true, HasAttributes | NoWindow | BelowNormal, 0, folder, in info, out var made))
            {
                error = Marshal.GetLastPInvokeError();
                return null;
            }

            CloseHandle(made.Thread);
            error = 0;
            return new SafeProcessHandle(made.Process, ownsHandle: true);
        }
        finally
        {
            DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(jobs);
            Marshal.FreeHGlobal(line);
        }
    }

    /// <summary>
    /// What ends when it is closed, which Windows does as well if Islet itself goes down.
    /// </summary>
    private static SafeFileHandle Job()
    {
        const int Extended = 9;
        const uint MostAtOnce = 0x8, MemoryOfAll = 0x200, NoCrashDialog = 0x400, EndWithUs = 0x2000;

        var job = CreateJobObjectW(0, 0);
        if (job.IsInvalid) throw new Win32Exception();

        var limits = new JobLimits
        {
            Flags = MostAtOnce | MemoryOfAll | NoCrashDialog | EndWithUs,
            MostProcesses = MostPrograms,
            JobMemory = (nuint)MostMemory,
        };

        if (!SetInformationJobObject(job, Extended, in limits, Marshal.SizeOf<JobLimits>()))
        {
            var error = new Win32Exception();
            job.Dispose();
            throw error;
        }

        return job;
    }

    private static (SafeFileHandle Read, SafeFileHandle Write) Pipe(bool theyRead)
    {
        const int Inherit = 1;

        var inheritable = Inheritable();
        if (!CreatePipe(out var read, out var write, in inheritable, PipeSize)) throw new Win32Exception();

        // Our end stays with us.
        if (!SetHandleInformation(theyRead ? write : read, Inherit, 0)) throw new Win32Exception();
        return (read, write);
    }

    /// <summary>Where its complaints go. Whoever is making it sees them by running it by hand.</summary>
    private static SafeFileHandle Nowhere()
    {
        const uint Write = 0x40000000, Shared = 3, Existing = 3;

        var inheritable = Inheritable();
        var nowhere = CreateFileW("NUL", Write, Shared, in inheritable, Existing, 0, 0);
        return nowhere.IsInvalid ? throw new Win32Exception() : nowhere;
    }

    private static SecurityAttributes Inheritable() => new() { Size = Marshal.SizeOf<SecurityAttributes>(), Inherit = 1 };

    // ---- interop ----

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Size;
        public nint Descriptor;
        public int Inherit;
    }

    /// <summary>STARTUPINFOEXW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2Size;
        public nint Reserved2, Input, Output, Error, Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMade
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint LeastWorkingSet, MostWorkingSet;
        public int MostProcesses;
        public nuint Affinity;
        public int Priority, Scheduling;
        public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeFileHandle CreateJobObjectW(nint attributes, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int kind, in JobLimits limits, int size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, in SecurityAttributes attributes, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(SafeFileHandle handle, int mask, int flags);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(
        string name, uint access, uint share, in SecurityAttributes attributes, uint how, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekNamedPipe(SafeFileHandle pipe, nint buffer, int size, nint read, out int waiting, nint left);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returned);

    [LibraryImport("kernel32.dll")]
    private static partial void DeleteProcThreadAttributeList(nint list);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(
        string program, nint commandLine, nint processAttributes, nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inherit,
        uint flags, nint environment, string folder, in StartupInfo info, out ProcessMade made);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out int code);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
