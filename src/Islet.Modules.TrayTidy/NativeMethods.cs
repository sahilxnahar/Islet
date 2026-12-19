// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// The Win32 surface this module needs.
///
/// Nothing here writes to another process or reads another process's memory. The
/// classic way to drive the notification area — opening Explorer with
/// <c>OpenProcess</c> and pulling <c>TBBUTTON</c> structures out of its address
/// space — is deliberately absent: see the README for the measurement that ruled
/// it out on Windows 11.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>Message-only window parent: no pixels, but it still receives messages.</summary>
    internal static readonly IntPtr HwndMessage = new(-3);

    internal const int WmHotkey = 0x0312;

    internal const uint ModAlt = 0x0001;
    internal const uint ModControl = 0x0002;
    internal const uint ModShift = 0x0004;
    internal const uint ModWin = 0x0008;

    /// <summary>Stops the hotkey repeating while the key is held down.</summary>
    internal const uint ModNorepeat = 0x4000;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(IntPtr hwnd, int id);

    /// <summary>
    /// Turns a KNOWNFOLDERID into a path. The notification-area registry stores
    /// executables as <c>{GUID}\relative\path.exe</c> so that an entry survives a
    /// machine where Program Files sits on another drive; without this the paths
    /// read back as nonsense.
    /// </summary>
    [LibraryImport("shell32.dll", EntryPoint = "SHGetKnownFolderPath")]
    internal static partial int SHGetKnownFolderPath(
        in Guid folderId, uint flags, IntPtr token, out IntPtr path);

    [LibraryImport("ole32.dll", EntryPoint = "CoTaskMemFree")]
    internal static partial void CoTaskMemFree(IntPtr mem);
}
