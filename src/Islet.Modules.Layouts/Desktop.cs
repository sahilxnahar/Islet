// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>How putting one window back turned out.</summary>
internal enum MoveResult
{
    Moved,
    AlreadyThere,

    /// <summary>Windows does not let a program move the window of one with more rights.</summary>
    NeedsAdministrator,

    NotResponding,

    /// <summary>It was asked and is still where it was.</summary>
    Refused,

    /// <summary>Closed between being listed and being moved.</summary>
    Gone,
}

/// <summary>What a layout needs from the desktop. An interface so the checks can be one.</summary>
internal interface IDesktop
{
    IReadOnlyList<SavedScreen> Screens();

    /// <summary>The windows a person would call windows, front-most first.</summary>
    IReadOnlyList<OpenWindow> Windows();

    MoveResult Move(OpenWindow window, SavedWindow wanted, Placement place);

    /// <summary>Brings these forward, in this order, without giving any of them the keyboard.</summary>
    void Stack(IReadOnlyList<IntPtr> frontFirst);

    /// <summary>Starts a program with nothing open in it. False when it could not be.</summary>
    bool Start(SavedWindow window);

    IntPtr Foreground { get; set; }
}

/// <summary>
/// The real desktop. Every call can wait on another program, so none of it belongs on
/// the UI thread.
/// </summary>
/// <param name="only">
/// Restricts everything to some processes. The live harness passes the ones it started,
/// which is what makes it unable to touch anybody's windows.
/// </param>
internal sealed class Desktop(Func<uint, bool>? only = null) : IDesktop
{
    /// <summary>Reading a program's description means opening its file, so once each.</summary>
    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct Owner(string Path, long Started, string AppId);

    public IReadOnlyList<SavedScreen> Screens() => SavedScreen.Attached();

    public IntPtr Foreground
    {
        get => NativeMethods.GetForegroundWindow();
        set => _ = NativeMethods.SetForegroundWindow(value);
    }

    // ---- reading ----

    public IReadOnlyList<OpenWindow> Windows()
    {
        var handles = new List<IntPtr>(64);

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            handles.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        var owners = new Dictionary<uint, Owner>();
        var windows = new List<OpenWindow>();
        var screens = Core.Screens.All();

        foreach (var hwnd in handles)
        {
            if (IsOrdinary(hwnd) && Read(hwnd, owners, screens) is { } window) windows.Add(window);
        }

        return windows;
    }

    /// <summary>
    /// Whether this is somebody's window rather than a palette, a part of the shell or
    /// something Windows keeps alive unseen. Minimised windows count.
    ///
    /// The rules of the window switcher in the Snap module, except where a dialog is
    /// open: a switcher lists the dialog, and a layout wants the window behind it.
    ///
    /// A window on another virtual desktop is cloaked like a closed Store app is, so
    /// a layout covers the virtual desktop in front and no other.
    /// </summary>
    private bool IsOrdinary(IntPtr hwnd)
    {
        if (!NativeMethods.IsWindowVisible(hwnd) || hwnd == NativeMethods.GetShellWindow()) return false;

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var process);

        // Islet puts its own windows where they go.
        if (only is not null ? !only(process) : process == (uint)Environment.ProcessId) return false;

        if ((NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle) & NativeMethods.WsChild) != 0) return false;

        var extended = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle);
        if ((extended & NativeMethods.WsExAppWindow) == 0)
        {
            if ((extended & (NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate)) != 0) return false;

            var owner = NativeMethods.GetWindow(hwnd, NativeMethods.GwOwner);
            if (owner != IntPtr.Zero && NativeMethods.IsWindowVisible(owner)) return false;
        }

        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int)) == 0 &&
            cloaked != 0)
        {
            return false;
        }

        return ClassOf(hwnd) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "MultitaskingViewFrame" or "ForegroundStaging"
            or "XamlExplorerHostIslandWindow" or "Shell_InputSwitchTopLevelWindow"
            or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland");
    }

    private static OpenWindow? Read(
        IntPtr hwnd, Dictionary<uint, Owner> owners, IReadOnlyList<ScreenInfo> screens)
    {
        var title = TitleOf(hwnd);
        if (title.Length == 0 || TryState(hwnd, screens) is not { } state) return null;

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var process);
        if (!owners.TryGetValue(process, out var owner)) owners[process] = owner = OwnerOf(process);

        // With no program to its name a window can never be found again.
        if (owner.Path.Length == 0) return null;

        var screen = Core.Screens.FromWindow(hwnd);
        if (state.Shown == ShownAs.Minimised) screen = Holding(state.Bounds, screens) ?? screen;

        var appId = AppIdentity.OfWindow(hwnd);
        if (appId.Length == 0) appId = owner.AppId;

        return new OpenWindow
        {
            Handle = hwnd,
            Title = title,
            Facts = new SavedWindow
            {
                Program = owner.Path,
                AppId = appId,
                AppName = NameOf(owner.Path, appId),
                Kind = ProgramName.Kind(ClassOf(hwnd)),
                Identity = new WindowIdentity(hwnd, process, owner.Started),
                Shown = state.Shown,
                OpensMaximised = state.OpensMaximised,
                Bounds = state.Bounds,
                Border = BorderOf(hwnd, state.Shown, screen?.Scale ?? 1.0),
                Resizable = IsResizable(hwnd),
                ScreenId = screen?.Id ?? "",
            },
        };
    }

    private readonly record struct State(ShownAs Shown, bool OpensMaximised, ScreenRect Bounds);

    /// <summary>
    /// How a window is shown and its rectangle when it is neither maximised nor minimised.
    ///
    /// A window in the normal state is measured where it stands. Its "normal position"
    /// is not the same thing: Windows keeps the size from before a window was snapped to
    /// half the screen there, and a layout saved from it would lose every snapped window.
    /// </summary>
    private static State? TryState(IntPtr hwnd, IReadOnlyList<ScreenInfo> screens)
    {
        var shown = NativeMethods.IsIconic(hwnd) ? ShownAs.Minimised
            : NativeMethods.IsZoomed(hwnd) ? ShownAs.Maximised
            : ShownAs.Normal;

        if (shown == ShownAs.Normal)
        {
            return NativeMethods.GetWindowRect(hwnd, out var rect)
                ? new State(shown, false, ToRect(rect))
                : null;
        }

        var placement = NewPlacement();
        if (!NativeMethods.GetWindowPlacement(hwnd, ref placement)) return null;

        return new State(
            shown,
            shown == ShownAs.Minimised && (placement.Flags & NativeMethods.RestoreToMaximized) != 0,
            FromWorkspace(ToRect(placement.NormalPosition), screens, IsToolWindow(hwnd)));
    }

    /// <summary>
    /// How far a window's rectangle reaches past what is drawn.
    ///
    /// Measured where there is something drawn to measure. A minimised window has
    /// nothing and a maximised one is drawn differently, so for those it is the width
    /// Windows gives the frame at that scale. The top edge has no invisible part.
    /// </summary>
    private static Edges BorderOf(IntPtr hwnd, ShownAs shown, double scale)
    {
        if (shown == ShownAs.Normal)
        {
            if (!NativeMethods.GetWindowRect(hwnd, out var outer) ||
                NativeMethods.DwmGetWindowAttribute(
                    hwnd, NativeMethods.DwmwaExtendedFrameBounds, out NativeMethods.Rect seen,
                    Marshal.SizeOf<NativeMethods.Rect>()) != 0)
            {
                return default;
            }

            var border = new Edges(
                seen.Left - outer.Left, seen.Top - outer.Top, outer.Right - seen.Right, outer.Bottom - seen.Bottom);

            return border is { Left: >= 0, Top: >= 0, Right: >= 0, Bottom: >= 0 } ? border : default;
        }

        if (!IsResizable(hwnd)) return default;

        var dpi = (uint)Math.Round(96 * scale);
        var padding = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SmCxPaddedBorder, dpi);

        // One pixel of the frame is the line that is drawn.
        var across = Math.Max(0, NativeMethods.GetSystemMetricsForDpi(NativeMethods.SmCxSizeFrame, dpi) + padding - 1);
        var down = Math.Max(0, NativeMethods.GetSystemMetricsForDpi(NativeMethods.SmCySizeFrame, dpi) + padding - 1);
        return new Edges(across, 0, across, down);
    }

    private static Owner OwnerOf(uint processId)
    {
        var process = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return new Owner(string.Empty, 0, string.Empty);

        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;

            var path = NativeMethods.QueryFullProcessImageName(process, 0, buffer, ref size)
                ? new string(buffer, 0, size)
                : string.Empty;

            var started = NativeMethods.GetProcessTimes(process, out var created, out _, out _, out _) ? created : 0;
            return new Owner(path, started, AppIdentity.OfProcess(process));
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    private static string NameOf(string path, string appId) =>
        Names.GetOrAdd(path + "|" + appId, _ =>
        {
            // The Start menu's name first where there is an id: the description of the
            // frame host is "Application Frame Host", whichever app it is showing.
            var name = appId.Contains('!', StringComparison.Ordinal) ? AppIdentity.DisplayName(appId) : string.Empty;
            if (name.Length > 0) return name;

            try
            {
                if (FileVersionInfo.GetVersionInfo(path).FileDescription is { } text && !string.IsNullOrWhiteSpace(text))
                    return text.Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // It still has a file name.
            }

            return Path.GetFileNameWithoutExtension(path);
        });

    // ---- moving ----

    public MoveResult Move(OpenWindow window, SavedWindow wanted, Placement place)
    {
        var hwnd = window.Handle;
        var screens = Core.Screens.All();

        if (!NativeMethods.IsWindow(hwnd) || TryState(hwnd, screens) is not { } now) return MoveResult.Gone;
        if (IsThere(hwnd, now, wanted, place)) return MoveResult.AlreadyThere;
        if (Unwilling(hwnd) is { } why) return why;

        switch (wanted.Shown)
        {
            case ShownAs.Minimised:
                return Show(hwnd, NativeMethods.SwShowMinNoActive, place.Bounds, screens, wanted.OpensMaximised)
                    ? MoveResult.Moved
                    : Failure();

            case ShownAs.Maximised:
                // Windows maximises a window on the monitor it is already on, so it has
                // to be carried there as an ordinary window first.
                var put = PutNormally(hwnd, now, place, screens);
                if (put is not (MoveResult.Moved or MoveResult.AlreadyThere)) return put;

                return Show(hwnd, NativeMethods.SwShowMaximized, place.Bounds, screens, false)
                    ? MoveResult.Moved
                    : Failure();

            default:
                return PutNormally(hwnd, now, place, screens);
        }
    }

    /// <summary>
    /// A maximised window on the right monitor is left alone even if the size it would
    /// go back to is not the saved one: changing that activates the window, which is a
    /// high price for something nobody can see.
    /// </summary>
    private static bool IsThere(IntPtr hwnd, State now, SavedWindow wanted, Placement place)
    {
        if (now.Shown != wanted.Shown) return false;

        return now.Shown switch
        {
            ShownAs.Maximised => string.Equals(
                Core.Screens.FromWindow(hwnd)?.Id, place.Screen.Id, StringComparison.OrdinalIgnoreCase),
            ShownAs.Minimised => now.Bounds == place.Bounds && now.OpensMaximised == wanted.OpensMaximised,
            _ => now.Bounds == place.Bounds,
        };
    }

    private static MoveResult PutNormally(
        IntPtr hwnd, State now, Placement place, IReadOnlyList<ScreenInfo> screens)
    {
        if (now.Shown != ShownAs.Normal &&
            !Show(hwnd, NativeMethods.SwShowNoActivate, place.Bounds, screens, false))
        {
            return Failure();
        }

        const uint Quietly = NativeMethods.SwpNoZOrder | NativeMethods.SwpNoOwnerZOrder | NativeMethods.SwpNoActivate;

        var target = place.Bounds;
        var actual = now.Bounds;

        // More than once, because of scaling. Crossing to a monitor with another scale
        // tells the window to resize itself, and it does that after the first move and
        // on top of it. By the second it has arrived and the size holds.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (!NativeMethods.SetWindowPos(
                    hwnd, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height, Quietly))
            {
                return Failure();
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return MoveResult.Gone;
            actual = ToRect(rect);
            if (actual == target) return MoveResult.Moved;
        }

        // Some windows have a smallest size and keep to it. That can leave one hanging
        // off the edge of a smaller monitor, so it is brought in at the size it insists on.
        var inside = WindowPlacer.KeepOn(actual, place.Border, resizable: false, place.Screen);

        if (inside != actual)
        {
            _ = NativeMethods.SetWindowPos(
                hwnd, IntPtr.Zero, inside.Left, inside.Top, 0, 0, Quietly | NativeMethods.SwpNoSize);
        }

        return NativeMethods.GetWindowRect(hwnd, out var last) && ToRect(last) == now.Bounds && now.Shown == ShownAs.Normal
            ? MoveResult.Refused
            : MoveResult.Moved;
    }

    /// <summary>
    /// Asks a window whether it is answering, before a call that would wait for it.
    /// Null means go on.
    /// </summary>
    private static MoveResult? Unwilling(IntPtr hwnd)
    {
        if (NativeMethods.IsHungAppWindow(hwnd)) return MoveResult.NotResponding;

        const uint WmNull = 0;
        if (NativeMethods.SendMessageTimeout(
                hwnd, WmNull, IntPtr.Zero, IntPtr.Zero, NativeMethods.SmtoAbortIfHung, 700, out _) != IntPtr.Zero)
        {
            return null;
        }

        return Marshal.GetLastPInvokeError() == NativeMethods.ErrorAccessDenied
            ? MoveResult.NeedsAdministrator
            : MoveResult.NotResponding;
    }

    /// <summary>What the last refused call meant. Call it straight after one.</summary>
    private static MoveResult Failure() =>
        Marshal.GetLastPInvokeError() == NativeMethods.ErrorAccessDenied
            ? MoveResult.NeedsAdministrator
            : MoveResult.Refused;

    private static bool Show(
        IntPtr hwnd, int command, ScreenRect bounds, IReadOnlyList<ScreenInfo> screens, bool opensMaximised)
    {
        var placement = NewPlacement();
        if (!NativeMethods.GetWindowPlacement(hwnd, ref placement)) return false;

        var normal = ToWorkspace(bounds, screens, IsToolWindow(hwnd));
        placement.Flags = opensMaximised ? NativeMethods.RestoreToMaximized : 0;
        placement.ShowCommand = command;
        placement.NormalPosition = new NativeMethods.Rect
        {
            Left = normal.Left, Top = normal.Top, Right = normal.Right, Bottom = normal.Bottom,
        };

        return NativeMethods.SetWindowPlacement(hwnd, ref placement);
    }

    public void Stack(IReadOnlyList<IntPtr> frontFirst)
    {
        // Back to front, each on top of the last.
        for (var i = frontFirst.Count - 1; i >= 0; i--)
        {
            if (NativeMethods.IsHungAppWindow(frontFirst[i])) continue;

            _ = NativeMethods.SetWindowPos(
                frontFirst[i], IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        }
    }

    // ---- starting ----

    public bool Start(SavedWindow window)
    {
        try
        {
            // A packaged app has to be started by its id. Running its file directly is
            // refused, and its path has the version in it.
            if (window.AppId.Contains('!', StringComparison.Ordinal))
            {
                using var _ = Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + window.AppId));
                return true;
            }

            if (!MayStart(window.Program) || !File.Exists(window.Program)) return false;

            using var started = Process.Start(new ProcessStartInfo(window.Program)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(window.Program) ?? "",
            });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            // Including a program that wants administrator and was told no.
            Log.Write($"layouts: a program did not start ({ex.GetType().Name})");
            return false;
        }
    }

    /// <summary>
    /// A layout file can come from a backup or another person, and this runs what it
    /// names. A program on a drive of this machine, and nothing else: no share, no
    /// script, no document, no relative path.
    /// </summary>
    internal static bool MayStart(string path) =>
        path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' &&
        Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    // ---- small things ----

    /// <summary>
    /// A window's normal position is kept in "workspace" coordinates: moved by whatever
    /// a task bar, or Islet's own menu bar, takes off the top and left of that monitor.
    /// Ignoring that shifts a window by the height of the bar at every save and restore.
    /// Tool windows are the exception, and use the screen's own.
    /// </summary>
    internal static ScreenRect FromWorkspace(ScreenRect rect, IReadOnlyList<ScreenInfo> screens, bool toolWindow) =>
        Shifted(rect, screens, toolWindow, 1);

    internal static ScreenRect ToWorkspace(ScreenRect rect, IReadOnlyList<ScreenInfo> screens, bool toolWindow) =>
        Shifted(rect, screens, toolWindow, -1);

    private static ScreenRect Shifted(ScreenRect rect, IReadOnlyList<ScreenInfo> screens, bool toolWindow, int way)
    {
        if (toolWindow || Holding(rect, screens) is not { } screen) return rect;

        var x = way * (screen.WorkArea.Left - screen.Bounds.Left);
        var y = way * (screen.WorkArea.Top - screen.Bounds.Top);
        return new ScreenRect(rect.Left + x, rect.Top + y, rect.Right + x, rect.Bottom + y);
    }

    /// <summary>The monitor with most of a rectangle on it, or the nearest when none has any.</summary>
    internal static ScreenInfo? Holding(ScreenRect rect, IReadOnlyList<ScreenInfo> screens)
    {
        ScreenInfo? best = null;
        var most = long.MinValue;

        foreach (var screen in screens)
        {
            var width = Math.Min(rect.Right, screen.Bounds.Right) - Math.Max(rect.Left, screen.Bounds.Left);
            var height = Math.Min(rect.Bottom, screen.Bounds.Bottom) - Math.Max(rect.Top, screen.Bounds.Top);

            // Negative widths are gaps, so a rectangle on no monitor scores by distance.
            var score = width > 0 && height > 0 ? (long)width * height : Math.Min(0, width) + Math.Min(0, height);
            if (score <= most) continue;

            most = score;
            best = screen;
        }

        return best;
    }

    private static NativeMethods.WindowPlacement NewPlacement() =>
        new() { Length = Marshal.SizeOf<NativeMethods.WindowPlacement>() };

    private static bool IsResizable(IntPtr hwnd) =>
        (NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle) & NativeMethods.WsThickFrame) != 0;

    private static bool IsToolWindow(IntPtr hwnd) =>
        (NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle) & NativeMethods.WsExToolWindow) != 0;

    private static ScreenRect ToRect(NativeMethods.Rect r) => new(r.Left, r.Top, r.Right, r.Bottom);

    private static string ClassOf(IntPtr hwnd)
    {
        var buffer = new char[256];
        var length = NativeMethods.GetClassName(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    private static string TitleOf(IntPtr hwnd)
    {
        var buffer = new char[512];
        var length = NativeMethods.GetWindowText(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length).Trim() : string.Empty;
    }
}
