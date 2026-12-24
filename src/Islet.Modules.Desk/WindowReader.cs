// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;

namespace Islet.Modules.Desk;

/// <summary>Reads another program's window. Changes nothing.</summary>
internal static class WindowReader
{
    private const uint OwnerOf = 4;
    private const uint TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;

    private static readonly int OwnLevel = LevelOf((uint)Environment.ProcessId) ?? 0;

    internal static WindowFacts Facts(IntPtr hwnd)
    {
        if (!NativeMethods.IsWindow(hwnd)) return default;

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var process);
        _ = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetShellWindow(), out var shell);
        var owner = NativeMethods.GetWindow(hwnd, OwnerOf);
        var style = (uint)NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlStyle);
        var exStyle = (uint)NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle);

        return new WindowFacts
        {
            Exists = true,
            Visible = NativeMethods.IsWindowVisible(hwnd),
            ClassName = NativeMethods.ClassOf(hwnd),
            Ours = process == (uint)Environment.ProcessId,
            OfTheShell = shell != 0 && process == shell,
            OutOfReach = LevelOf(process) is not { } level || level > OwnLevel,
            Responding = !NativeMethods.IsHungAppWindow(hwnd),

            // Plenty of programs own their main window with an invisible one. Only an
            // owner somebody can see makes this a part of something else.
            HasOwner = owner != IntPtr.Zero && NativeMethods.IsWindowVisible(owner),
            Disabled = (style & NativeMethods.WsDisabled) != 0,
            ToolWindow = (exStyle & NativeMethods.WsExToolWindow) != 0,
            OnTop = (exStyle & NativeMethods.WsExTopmost) != 0,
        };
    }

    /// <summary>What to call a window on a page. Never written down.</summary>
    internal static string NameOf(IntPtr hwnd)
    {
        var title = NativeMethods.TitleOf(hwnd).Trim();
        return title.Length == 0 ? "A window with no title" : title;
    }

    /// <summary>What to write down about a window, or null if it is not there.</summary>
    internal static HiddenWindow? Identify(IntPtr hwnd)
    {
        if (!NativeMethods.IsWindow(hwnd)) return null;

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var process);
        return new HiddenWindow(hwnd, process, StartOf(process), NativeMethods.ClassOf(hwnd));
    }

    private static long StartOf(uint process) =>
        With(process, handle => NativeMethods.GetProcessTimes(handle, out var created, out _, out _, out _) ? created : 0L);

    /// <summary>
    /// How much a program is trusted: 0x2000 for an ordinary one, 0x3000 for one running
    /// as administrator. Null when Windows will not say, which it only refuses to do for
    /// something more trusted than whoever is asking.
    /// </summary>
    internal static int? LevelOf(uint process) => With<int?>(process, handle =>
    {
        if (!NativeMethods.OpenProcessToken(handle, TokenQuery, out var token)) return null;

        var buffer = IntPtr.Zero;
        try
        {
            _ = NativeMethods.GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out var size);
            if (size <= 0) return null;

            buffer = Marshal.AllocHGlobal(size);
            if (!NativeMethods.GetTokenInformation(token, TokenIntegrityLevel, buffer, size, out _)) return null;

            var sid = Marshal.ReadIntPtr(buffer);
            var last = Marshal.ReadByte(NativeMethods.GetSidSubAuthorityCount(sid)) - 1;
            return Marshal.ReadInt32(NativeMethods.GetSidSubAuthority(sid, (uint)last));
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            NativeMethods.CloseHandle(token);
        }
    });

    private static T? With<T>(uint process, Func<IntPtr, T> read)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, process);
        if (handle == IntPtr.Zero) return default;

        try { return read(handle); }
        finally { NativeMethods.CloseHandle(handle); }
    }

    /// <summary>
    /// The picture for the tray. Asked of the window first, which may be busy, so with a
    /// limit on how long it may take to answer.
    /// </summary>
    internal static IntPtr IconOf(IntPtr hwnd)
    {
        const uint getIcon = 0x007F, abortIfHung = 0x0002;
        const int classSmall = -34, classLarge = -14, application = 32512;

        foreach (var size in new[] { 2, 0, 1 })
        {
            _ = NativeMethods.SendMessageTimeout(hwnd, getIcon, size, IntPtr.Zero, abortIfHung, 50, out var icon);
            if (icon != IntPtr.Zero) return icon;
        }

        var ofClass = NativeMethods.GetClassLongPtr(hwnd, classSmall);
        if (ofClass == IntPtr.Zero) ofClass = NativeMethods.GetClassLongPtr(hwnd, classLarge);
        return ofClass != IntPtr.Zero ? ofClass : NativeMethods.LoadIcon(IntPtr.Zero, application);
    }
}
