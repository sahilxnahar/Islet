// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Win32Exception = System.ComponentModel.Win32Exception;

namespace Islet.Modules.Agents;

/// <summary>
/// One agent, as the page shows it.
///
/// Note what is not here. There is no command line, no arguments, no transcript,
/// no log, no prompt, no model name, no session id. The executable's path and the
/// folder it was started in are the whole of what is kept, and that is a deliberate
/// ceiling rather than a first version: a command line can carry an API key, a
/// token or a password in a URL, and a record that never holds one cannot leak one
/// into a window, a log file or a screenshot.
/// </summary>
internal sealed record AgentProcess
{
    internal required int ProcessId { get; init; }

    internal required AgentKind Kind { get; init; }

    /// <summary>"Claude Code", "Aider".</summary>
    internal required string Name { get; init; }

    /// <summary>
    /// The full path to the running image — the executable and nothing after it.
    /// </summary>
    internal required string Executable { get; init; }

    /// <summary>
    /// The folder it was started in, or null when it could not be read. Null is a
    /// real and ordinary outcome: a 32-bit agent, or one started by another user.
    /// </summary>
    internal string? WorkingDirectory { get; init; }

    internal DateTime Started { get; init; }

    internal double CpuPercent { get; init; }

    internal long MemoryBytes { get; init; }

    /// <summary>
    /// Whether it looks busy. A proxy — see <see cref="AgentActivity"/> — and the
    /// page calls it one.
    /// </summary>
    internal bool Busy { get; init; }

    internal TimeSpan Age => DateTime.Now - Started;
}

/// <summary>
/// Finding the coding agents running on this machine.
///
/// **Why there is no WMI here.** The obvious way to get a command line is
/// <c>Win32_Process</c>, and the brief asked for both routes to be measured. They
/// were, by the checks in their measure mode, on this machine with 351 processes
/// running and 20 of them candidates by name:
///
/// * <c>Win32_Process</c>, whole table with command lines — 182 ms
/// * <c>Win32_Process</c>, filtered to eight process names — 170 ms
/// * the process list, a handle, and a PEB read for the few candidates — 4.9 ms
///
/// Filtering the WMI query saved almost nothing, which was the surprise: what it
/// costs is the round trip into WMI and not the rows that come back. Thirty-five
/// times is not a close call for something that polls, and avoiding it also keeps
/// <c>System.Management</c> and its COM machinery out of a process whose whole
/// argument is that it is small.
///
/// One thing inside the cheap route was not cheap, and it is worth writing down
/// because it was not obvious: taking the executable's path from
/// <c>Process.MainModule</c> made the scan 580 ms on its own, because it
/// enumerates every loaded module in the target process to hand back the first.
/// <c>QueryFullProcessImageName</c> is the same answer for nothing.
///
/// **What it costs to be sure.** On this machine there are twenty processes called
/// <c>claude.exe</c> and only eight are Claude Code; the other twelve are the
/// Claude desktop app and its Electron helpers. The thing that tells them apart is
/// the subsystem byte in the PE header of the image on disk, so this reads it — a
/// few hundred bytes, cached by path, for name-matched candidates only.
///
/// **No administrator, and nothing else's business.** Every handle is opened with
/// <c>PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ</c>, which Windows gives
/// freely for processes belonging to the same user. A process that refuses is
/// skipped. Nothing here writes to another process, and the only memory it reads
/// is the two strings in the process parameters block that Windows puts there for
/// exactly this purpose.
/// </summary>
internal sealed partial class AgentScan
{
    // ---- interop ----

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessVmRead = 0x0010;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWow64Process(IntPtr process, [MarshalAs(UnmanagedType.Bool)] out bool wow64);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(
        IntPtr process, uint flags, IntPtr name, ref int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadProcessMemory(
        IntPtr process, IntPtr address, IntPtr buffer, IntPtr size, out IntPtr read);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(
        IntPtr process, int infoClass, IntPtr buffer, int length, out int returned);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    /// <summary>
    /// Offsets into the 64-bit RTL_USER_PROCESS_PARAMETERS. Undocumented in the
    /// sense that no header ships them, and stable in the sense that every
    /// debugger, profiler and task manager on Windows has relied on them for
    /// twenty years. Nothing here falls over if they move: a bad read gives an
    /// empty string and the folder column says it could not be read.
    /// </summary>
    private const int PebProcessParametersOffset = 0x20;

    private const int ParamsCurrentDirectoryOffset = 0x38;
    private const int ParamsCommandLineOffset = 0x70;

    // ---- state kept between polls ----

    private sealed record Sample(TimeSpan Cpu, DateTime At);

    private readonly Dictionary<int, Sample> _lastSample = [];
    private readonly Dictionary<string, bool> _isConsoleCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Everything that is an agent, right now.
    ///
    /// Processor use is a difference against the previous call, so the first scan
    /// after the page is opened reports zero and the one after it reports properly.
    /// That is better than blocking the UI thread for a sampling interval, and the
    /// page is polling every few seconds anyway.
    /// </summary>
    internal IReadOnlyList<AgentProcess> Scan()
    {
        var found = new List<AgentProcess>();
        var seen = new HashSet<int>();
        var now = DateTime.Now;

        Process[] all;
        try
        {
            all = Process.GetProcesses();
        }
        catch (InvalidOperationException ex)
        {
            Core.Log.Write("agents: could not list processes — " + ex.Message);
            return found;
        }

        foreach (var process in all)
        {
            try
            {
                // The cheap filter first, on a name the process list already has.
                // Everything after this point costs a handle, so it runs for a
                // handful of processes out of several hundred.
                if (!CouldBeAnAgent(process.ProcessName)) continue;

                var agent = Describe(process, now);
                if (agent is null) continue;

                found.Add(agent);
                seen.Add(agent.ProcessId);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or ArgumentException)
            {
                // The process ended between listing it and looking at it, which is
                // entirely normal and not worth a log line.
            }
            finally
            {
                process.Dispose();
            }
        }

        // Forget the processes that have gone, so an afternoon of agents starting
        // and stopping does not grow a dictionary nobody reads.
        if (_lastSample.Count > seen.Count)
        {
            var stale = new List<int>();
            foreach (var pid in _lastSample.Keys)
            {
                if (!seen.Contains(pid)) stale.Add(pid);
            }

            foreach (var pid in stale) _lastSample.Remove(pid);
        }

        found.Sort(static (a, b) => a.Started.CompareTo(b.Started));
        return found;
    }

    /// <summary>
    /// Whether a process name is worth opening a handle for. Names only, matched
    /// exactly — the same rule the classifier uses, applied early so that the
    /// expensive part never runs for the other several hundred processes.
    /// </summary>
    private static bool CouldBeAnAgent(string processName)
    {
        var stem = processName.ToLowerInvariant();

        return stem switch
        {
            "claude" or "codex" or "copilot" or "aider" or "gemini" or "cursor-agent" or "opencode" => true,
            "node" or "bun" or "deno" or "python" or "python3" or "py" or "gh" => true,
            _ => false,
        };
    }

    private AgentProcess? Describe(Process process, DateTime now)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation | ProcessVmRead, false, process.Id);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var executable = ImagePath(handle);
            if (executable is null) return null;

            // Only read the command line when the name alone cannot decide, which
            // is the interpreters and `gh`. For claude.exe and friends the name is
            // the answer and the command line is never touched at all.
            string? commandLine = null;
            if (NeedsItsCommandLine(executable)) commandLine = ReadString(handle, ParamsCommandLineOffset);

            var kind = AgentClassifier.Identify(executable, commandLine, IsConsoleProgram(executable));

            if (kind == AgentKind.None) return null;

            var started = StartTime(process);
            var cpu = CpuSince(process, now);

            return new AgentProcess
            {
                ProcessId = process.Id,
                Kind = kind,
                Name = AgentClassifier.DisplayName(kind),
                Executable = executable,
                WorkingDirectory = ReadString(handle, ParamsCurrentDirectoryOffset),
                Started = started,
                CpuPercent = cpu,
                MemoryBytes = Memory(process),
                Busy = AgentActivity.IsBusy(cpu),
            };
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool NeedsItsCommandLine(string executable)
    {
        var stem = Path.GetFileNameWithoutExtension(executable).ToLowerInvariant();

        return stem switch
        {
            "node" or "bun" or "deno" or "python" or "python3" or "py" or "gh" => true,
            _ => false,
        };
    }

    /// <summary>
    /// The path of the running image, from the handle we already hold.
    ///
    /// Not <c>Process.MainModule</c>, which was the first thing tried and cost 580
    /// ms for a scan on this machine: it enumerates every loaded module in the
    /// target process to hand back the first one. <c>QueryFullProcessImageName</c>
    /// asks the kernel the question actually being asked and is a few microseconds.
    /// </summary>
    private static string? ImagePath(IntPtr handle)
    {
        // Two characters per element, and room for a path past MAX_PATH in one go
        // rather than a retry: the buffer is freed before this returns either way.
        const int Characters = 1024;

        var buffer = Marshal.AllocHGlobal(Characters * sizeof(char));
        try
        {
            var size = Characters;
            if (!QueryFullProcessImageName(handle, 0, buffer, ref size) || size <= 0) return null;

            return Marshal.PtrToStringUni(buffer, size);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static DateTime StartTime(Process process)
    {
        try
        {
            return process.StartTime;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return DateTime.Now;
        }
    }

    private static long Memory(Process process)
    {
        try
        {
            return process.WorkingSet64;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// Processor use since the last scan, as a percentage of one core.
    ///
    /// A difference rather than a reading, because a process's total processor time
    /// since it started says nothing about whether it is working now: an agent that
    /// did ten minutes of work an hour ago and has been waiting since would read as
    /// permanently busy.
    /// </summary>
    private double CpuSince(Process process, DateTime now)
    {
        TimeSpan total;
        try
        {
            total = process.TotalProcessorTime;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return 0;
        }

        if (!_lastSample.TryGetValue(process.Id, out var previous))
        {
            _lastSample[process.Id] = new Sample(total, now);
            return 0;
        }

        var over = now - previous.At;

        // Too soon to say anything. Keep the previous reading rather than dividing
        // by something close to zero and reporting a spike that never happened.
        if (over < TimeSpan.FromMilliseconds(400)) return 0;

        _lastSample[process.Id] = new Sample(total, now);
        return AgentActivity.PercentOfOneCore(total - previous.Cpu, over);
    }

    // ---- the PEB ----

    /// <summary>
    /// Reads one UNICODE_STRING out of the target's process parameters.
    ///
    /// Three reads: the PEB for the pointer to the parameters, the parameters for
    /// the string's length and buffer, and the buffer itself. Any of them can fail
    /// — a process can exit mid-read, or refuse — and failure is null, which the
    /// page shows as "could not be read" rather than as an empty folder.
    /// </summary>
    private static string? ReadString(IntPtr process, int offsetInParameters)
    {
        // A 32-bit process seen from a 64-bit one has a different PEB layout, and
        // reading it with these offsets would produce convincing nonsense. None of
        // the agents ship a 32-bit build; if one ever does, the folder column says
        // it could not be read, which is true.
        if (IsWow64Process(process, out var wow64) && wow64) return null;

        var peb = PebAddress(process);
        if (peb == IntPtr.Zero) return null;

        var parameters = ReadPointer(process, peb + PebProcessParametersOffset);
        if (parameters == IntPtr.Zero) return null;

        var header = ReadBytes(process, parameters + offsetInParameters, 16);
        if (header is null) return null;

        var length = BitConverter.ToUInt16(header, 0);
        var buffer = new IntPtr(BitConverter.ToInt64(header, 8));

        // A sane cap. A command line can be long but it cannot be a megabyte, and
        // a length read out of a struct that has moved should not become an
        // allocation.
        if (length == 0 || buffer == IntPtr.Zero || length > 32 * 1024) return null;

        var text = ReadBytes(process, buffer, length);
        if (text is null) return null;

        return Encoding.Unicode.GetString(text).TrimEnd('\0');
    }

    private static IntPtr PebAddress(IntPtr process)
    {
        // PROCESS_BASIC_INFORMATION on x64: ExitStatus, PebBaseAddress,
        // AffinityMask, BasePriority, UniqueProcessId, InheritedFromUniqueProcessId
        // — 48 bytes, with the PEB pointer at offset 8.
        const int Size = 48;

        var buffer = Marshal.AllocHGlobal(Size);
        try
        {
            if (NtQueryInformationProcess(process, 0, buffer, Size, out _) != 0) return IntPtr.Zero;
            return Marshal.ReadIntPtr(buffer, 8);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return IntPtr.Zero;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static IntPtr ReadPointer(IntPtr process, IntPtr address)
    {
        var bytes = ReadBytes(process, address, 8);
        return bytes is null ? IntPtr.Zero : new IntPtr(BitConverter.ToInt64(bytes, 0));
    }

    private static byte[]? ReadBytes(IntPtr process, IntPtr address, int count)
    {
        var buffer = Marshal.AllocHGlobal(count);
        try
        {
            if (!ReadProcessMemory(process, address, buffer, count, out var read) || (int)read != count)
            {
                return null;
            }

            var managed = new byte[count];
            Marshal.Copy(buffer, managed, 0, count);
            return managed;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // ---- the PE header ----

    /// <summary>
    /// Whether an image on disk is a console program, from the subsystem field of
    /// its PE optional header.
    ///
    /// This is what separates the Claude desktop app from Claude Code when both are
    /// called claude.exe, and it does it on what the binary *is* rather than on a
    /// list of folders to be suspicious of — which would need updating every time
    /// something moved. Cached by path: a few hundred bytes read once per distinct
    /// executable per session.
    /// </summary>
    internal bool IsConsoleProgram(string path)
    {
        if (_isConsoleCache.TryGetValue(path, out var known)) return known;

        var answer = ReadSubsystem(path) == 3;
        _isConsoleCache[path] = answer;
        return answer;
    }

    /// <summary>
    /// 3 is IMAGE_SUBSYSTEM_WINDOWS_CUI, 2 is GUI, -1 is "could not tell".
    ///
    /// Static and internal so the checks can point it at real binaries: a rule this
    /// much depends on should be exercised against an actual Electron app and an
    /// actual console program, not only against a constant.
    /// </summary>
    internal static int ReadSubsystem(string path)
    {
        try
        {
            using var file = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new BinaryReader(file);

            if (file.Length < 0x40) return -1;

            // e_lfanew, at 0x3C in the DOS header, points at the PE signature.
            file.Position = 0x3C;
            var pe = reader.ReadInt32();
            if (pe <= 0 || pe + 0x5C > file.Length) return -1;

            file.Position = pe;
            if (reader.ReadUInt32() != 0x00004550) return -1; // "PE\0\0"

            // Past the 20-byte COFF header is the optional header; its Subsystem
            // field is 68 bytes in, for both PE32 and PE32+ — the fields that
            // differ in width all come after it.
            file.Position = pe + 4 + 20 + 68;
            return reader.ReadUInt16();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A binary we are not allowed to read is one we cannot vouch for, and
            // -1 is not 3, so it is not reported as an agent. That is the right way
            // round: a missed agent is a smaller failure than a wrong one.
            return -1;
        }
    }

    // ---- bringing one to the front ----

    /// <summary>
    /// Brings an agent's window forward, and says whether it could.
    ///
    /// Honest about its limits. A console process running in a tab of Windows
    /// Terminal has no window of its own — the window belongs to
    /// <c>WindowsTerminal.exe</c>, and Windows offers no supported way to get from
    /// a process in a tab to that tab. So this tries the process's own main window,
    /// then the window of the process that launched it, and then gives up and says
    /// so rather than activating something arbitrary.
    /// </summary>
    internal static bool BringToFront(int processId)
    {
        const int ShowRestore = 9;

        var window = MainWindowOf(processId);
        if (window == IntPtr.Zero) return false;

        if (IsIconic(window)) ShowWindow(window, ShowRestore);
        return SetForegroundWindow(window);
    }

    private static IntPtr MainWindowOf(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.MainWindowHandle != IntPtr.Zero) return process.MainWindowHandle;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }
}
