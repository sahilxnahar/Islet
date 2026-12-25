// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Presenter;

/// <summary>
/// Whether the keyboard is in a password box, asked before a shortcut is shown to a room.
///
/// The question dictation asks, with the opposite answer when nobody can say. There, somebody
/// is waiting for their own text. Here the worst that can happen by saying nothing is that a
/// shortcut is not shown.
/// </summary>
internal static partial class PasswordCheck
{
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(300);

    private static readonly Guid Automation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");

    /// <summary>One question at a time: a program that never answers must not collect them.</summary>
    private static Task? _asking;

    /// <summary>True only when Windows says that it is something else.</summary>
    internal static async Task<bool> IsSafe()
    {
        if (_asking is { IsCompleted: false }) return false;
        var asked = Task.Run(Ask);
        _asking = asked;
        try
        {
            // WaitAsync stops its timer when the answer comes. Task.WhenAny with Task.Delay does not.
            return await asked.WaitAsync(Patience).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    internal static bool Ask()
    {
        var thread = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out _);
        return thread != 0 && !IsOldKind(thread) && IsPassword() == false;
    }

    private static unsafe bool IsOldKind(uint thread)
    {
        var info = new GuiThread { Size = sizeof(GuiThread) };
        if (GetGUIThreadInfo(thread, &info) == 0 || info.Focus == IntPtr.Zero) return false;

        var name = new char[64];
        var length = NativeMethods.GetClassName(info.Focus, name, name.Length);
        if (!new string(name, 0, length).Contains("Edit", StringComparison.OrdinalIgnoreCase)) return false;
        if ((NativeMethods.GetWindowLong(info.Focus, NativeMethods.GwlStyle) & PasswordStyle) != 0) return true;

        // Some mask what is typed without saying so in the style.
        _ = SendMessageTimeout(info.Focus, GetPasswordChar, IntPtr.Zero, IntPtr.Zero, AbortIfHung, 100, out var mask);
        return mask != IntPtr.Zero;
    }

    /// <summary>What a screen reader would be told. Null when nobody says.</summary>
    private static unsafe bool? IsPassword()
    {
        IntPtr automation = IntPtr.Zero, element = IntPtr.Zero;
        try
        {
            if (CoCreateInstance(in Automation, IntPtr.Zero, 1, in IidAutomation, out automation) < 0) return null;
            if (((delegate* unmanaged<IntPtr, IntPtr*, int>)Method(automation, 8))(automation, &element) < 0 || element == IntPtr.Zero) return null;

            int password;
            return ((delegate* unmanaged<IntPtr, int*, int>)Method(element, 35))(element, &password) >= 0 ? password != 0 : null;
        }
        finally
        {
            if (element != IntPtr.Zero) Marshal.Release(element);
            if (automation != IntPtr.Zero) Marshal.Release(automation);
        }
    }

    private static unsafe void* Method(IntPtr self, int slot) => (*(void***)self)[slot];

    private const int PasswordStyle = 0x0020;
    private const uint GetPasswordChar = 0x00D2;
    private const uint AbortIfHung = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetGUIThreadInfo(uint thread, GuiThread* info);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static partial IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, IntPtr outer, int context, in Guid iid, out IntPtr made);
}
