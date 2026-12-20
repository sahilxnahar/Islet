// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Islet.Modules.Snap.Harness;

/// <summary>One probe window, and the process behind it.</summary>
internal sealed record Probe(Process Process, IntPtr Hwnd, string Title);

/// <summary>
/// Starting and stopping the windows the live checks experiment on.
///
/// These are windows this harness owns outright — see <c>probe\</c> for why
/// Notepad would not do. Everything here is written so that a run which dies
/// halfway leaves nothing behind: the probe gives up on its own after five
/// minutes, and <see cref="CloseAll"/> is called from a finally.
/// </summary>
internal static class Probes
{
    private static readonly List<Probe> Started = [];

    /// <summary>
    /// Where the probe was built. Beside the harness itself, since the two are
    /// built together and into sibling folders.
    /// </summary>
    internal static string ExecutablePath
    {
        get
        {
            // ...\harness\bin\Debug\net10.0-windows10.0.19041.0\, so the probe is
            // five levels up and back down its own identical path. Worked out
            // rather than hard-coded, because the framework folder's name changes
            // with the target and the configuration changes with the build.
            var framework = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var build = framework.Parent;
            var bin = build?.Parent;
            var harnessRoot = bin?.Parent;

            if (build is null || harnessRoot is null) return string.Empty;

            return Path.Combine(
                harnessRoot.FullName, "probe", "bin", build.Name, framework.Name,
                "Islet.Modules.Snap.Probe.exe");
        }
    }

    /// <summary>
    /// Opens a probe window and waits for it to appear. Null when it did not,
    /// which the caller reports rather than carrying on against a null handle.
    /// </summary>
    /// <param name="linger">
    /// True to make it behave like a tray application: closing its window leaves
    /// the process running. What quit on close exists for.
    /// </param>
    internal static Probe? Start(string title, int x, int y, int width, int height, bool linger = false)
    {
        var exe = ExecutablePath;
        if (!File.Exists(exe)) return null;

        var arguments = new List<string>
        {
            title,
            x.ToString(CultureInfo.InvariantCulture),
            y.ToString(CultureInfo.InvariantCulture),
            width.ToString(CultureInfo.InvariantCulture),
            height.ToString(CultureInfo.InvariantCulture),
        };

        if (linger) arguments.Add("--linger");

        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        var process = Process.Start(info);
        if (process is null) return null;

        var hwnd = WaitForTitle(title, 15000);
        if (hwnd == IntPtr.Zero)
        {
            TryKill(process);
            return null;
        }

        // A window exists before WPF has finished its first layout, and a
        // measurement taken in that gap is a measurement of a window still
        // settling into its size.
        Thread.Sleep(700);

        var probe = new Probe(process, hwnd, title);
        Started.Add(probe);
        return probe;
    }

    /// <summary>The probe's own window, found by its title. Probe titles are unique per run.</summary>
    internal static IntPtr WaitForTitle(string title, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;

        while (Environment.TickCount64 < deadline)
        {
            var found = IntPtr.Zero;

            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (!NativeMethods.IsWindowVisible(hwnd)) return true;
                if (!string.Equals(WindowList.TitleOf(hwnd), title, StringComparison.Ordinal)) return true;

                found = hwnd;
                return false;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero) return found;

            Thread.Sleep(100);
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Asks a probe to close and waits for its process to go. Returns true when it
    /// did — which is the assertion for quit on close, so this never kills
    /// anything to make the answer come out right.
    /// </summary>
    internal static bool CloseAndWait(Probe probe, int timeoutMs)
    {
        ArgumentNullException.ThrowIfNull(probe);

        if (NativeMethods.IsWindow(probe.Hwnd))
        {
            NativeMethods.PostMessage(probe.Hwnd, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
        }

        return WaitForExit(probe, timeoutMs);
    }

    internal static bool WaitForExit(Probe probe, int timeoutMs)
    {
        ArgumentNullException.ThrowIfNull(probe);

        try
        {
            return probe.Process.WaitForExit(timeoutMs);
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    /// <summary>
    /// Everything this run started, gone. Called from a finally: a probe left on
    /// somebody's desktop is this harness's mess, not theirs.
    /// </summary>
    internal static void CloseAll()
    {
        foreach (var probe in Started)
        {
            try
            {
                if (probe.Process.HasExited) continue;
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (NativeMethods.IsWindow(probe.Hwnd))
            {
                NativeMethods.PostMessage(probe.Hwnd, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
            }

            // Every top-level window it has, including the hidden one a lingering
            // probe keeps: the same thing quit on close does.
            foreach (var hwnd in WindowList.WindowsOf((uint)probe.Process.Id))
            {
                NativeMethods.PostMessage(hwnd, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
            }

            if (!WaitForExit(probe, 4000)) TryKill(probe.Process);
        }

        Started.Clear();
    }

    /// <summary>
    /// The last resort, and only ever for a process this harness started itself.
    /// Nothing in the module does this to anybody.
    /// </summary>
    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It went on its own between the check and the kill. Nothing to do.
        }
    }
}
