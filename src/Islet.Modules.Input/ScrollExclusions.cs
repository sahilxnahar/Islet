// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;

namespace Islet.Modules.Input;

/// <summary>
/// Which program is under the pointer, and whether Islet should keep its hands off
/// its scrolling.
///
/// <para><b>Why this exists at all.</b> Smooth scrolling works by sending many
/// small wheel events in place of one. A browser does its own smoothing on top of
/// whatever it is sent, and the two compose badly: Chrome turns each of our eight
/// fragments into its own little animation, and the result is a page that lurches
/// rather than glides. Office does something similar and worse, because its
/// smoothing is per-control. The fix is not to out-smooth them, it is to leave
/// them alone — they already do the thing this feature exists to add.</para>
///
/// <para><b>Why the window under the pointer and not the foreground window.</b>
/// Since Windows 10, scrolling goes to whatever the pointer is over whether or not
/// it has focus. Asking about the foreground window would get the wrong answer
/// exactly when somebody is scrolling a reference window beside the one they are
/// typing in, which is the case this has to be right about.</para>
///
/// <para><b>Cost on the hook thread.</b> Three cheap Win32 calls —
/// <c>WindowFromPoint</c>, <c>GetAncestor</c>, <c>GetWindowThreadProcessId</c> —
/// and a dictionary lookup. The expensive part, turning a process id into a name,
/// happens once per process and is then remembered; a miss costs about thirty
/// microseconds, against the 300 ms a hook callback is allowed. Process ids are
/// reused by Windows eventually, which would mean a stale name for a new program;
/// the consequence is that one program scrolls like another for one session, so
/// the cache is simply capped and emptied rather than policed.</para>
/// </summary>
internal sealed class ScrollExclusions
{
    /// <summary>
    /// Past this the cache is emptied rather than grown. A machine does not have
    /// two hundred programs under the pointer in one session; if it looks like it
    /// does, process ids are being reused and the cache is worth less than the
    /// memory.
    /// </summary>
    internal const int CacheLimit = 256;

    /// <summary>
    /// The programs that already smooth their own scrolling. Browsers all do;
    /// Office does it per control; Acrobat does it in the page view. Names are
    /// without the extension and compared without case.
    /// </summary>
    internal static readonly string[] DefaultExcluded =
    [
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc",
        "winword", "excel", "powerpnt", "onenote", "outlook",
        "acrobat", "acrord32",
    ];

    private readonly ConcurrentDictionary<uint, string> _names = new();
    private HashSet<string> _excluded = new(DefaultExcluded, StringComparer.OrdinalIgnoreCase);

    /// <summary>The list as the settings page holds it, one name per line.</summary>
    internal string Text
    {
        get => string.Join(Environment.NewLine, _excluded.Order(StringComparer.OrdinalIgnoreCase));
        set => _excluded = Parse(value);
    }

    /// <summary>How many names are in the list.</summary>
    internal int Count => _excluded.Count;

    /// <summary>
    /// Who is under a point, for the checks. They have to be able to say "this click
    /// lands on a game" without a game, and nothing else sets it.
    /// </summary>
    internal Func<NativeMethods.Point, string?>? Pretend { get; set; }

    /// <summary>The last program this decided about, for the settings page.</summary>
    internal string LastProgram { get; private set; } = "";

    /// <summary>
    /// Reads a list a person typed. Blank lines, stray spaces and a trailing
    /// <c>.exe</c> are all forgiven, because all three are what somebody actually
    /// types into a box like this.
    /// </summary>
    internal static HashSet<string> Parse(string? text)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) return set;

        foreach (var raw in text.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var name = raw.Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            if (name.Length > 0) set.Add(name);
        }

        return set;
    }

    /// <summary>True when the program under this point is on the list.</summary>
    internal bool IsExcluded(NativeMethods.Point point)
    {
        if (_excluded.Count == 0) return false;

        var name = Pretend is { } pretend ? pretend(point) : ProgramAt(point);
        if (name is null) return false;

        LastProgram = name;
        return _excluded.Contains(name);
    }

    /// <summary>The program under a point, or null when Windows will not say.</summary>
    internal string? ProgramAt(NativeMethods.Point point)
    {
        var window = NativeMethods.WindowFromPoint(point);
        if (window == IntPtr.Zero) return null;

        var root = NativeMethods.GetAncestor(window, NativeMethods.GaRoot);
        if (root != IntPtr.Zero) window = root;

        if (NativeMethods.GetWindowThreadProcessId(window, out var processId) == 0) return null;
        if (processId == 0) return null;

        if (_names.TryGetValue(processId, out var cached)) return cached;

        var name = Resolve(processId);
        if (name is null) return null;

        if (_names.Count >= CacheLimit) _names.Clear();
        _names[processId] = name;
        return name;
    }

    /// <summary>Forgets every name. For the checks, and when the list is edited.</summary>
    internal void ClearCache() => _names.Clear();

    private static string? Resolve(uint processId)
    {
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessQueryLimitedInformation, false, processId);

        if (handle == IntPtr.Zero) return null;

        try
        {
            // A ushort buffer rather than a char one: LibraryImport will not marshal
            // char without runtime marshalling disabled for the whole assembly, and
            // reinterpreting the span afterwards costs nothing and copies nothing.
            var buffer = new ushort[260];
            var size = (uint)buffer.Length;
            if (!NativeMethods.QueryFullProcessImageName(handle, 0, ref buffer[0], ref size)) return null;

            var path = new string(MemoryMarshal.Cast<ushort, char>(buffer.AsSpan(0, (int)size)));
            return Path.GetFileNameWithoutExtension(path);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
