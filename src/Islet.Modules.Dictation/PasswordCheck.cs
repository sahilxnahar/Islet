// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Dictation;

/// <summary>
/// Whether the keyboard is in a password box, as far as Windows can say.
///
/// Older programs are asked directly. Everything else, browsers included, is asked through
/// UI Automation, which is what a screen reader uses. A program that tells neither of them
/// cannot be known about.
/// </summary>
internal static unsafe partial class PasswordCheck
{
    /// <summary>A program that is busy may not answer at all, and somebody is waiting for their text.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private static readonly Guid Automation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");

    internal static bool HasKeyboard(Target target)
    {
        if (OldKind(target.Thread)) return true;

        var asked = Task.Run(NewKind);
        if (asked.Wait(Patience)) return asked.Result;
        Log.Write("dictation: a program did not say whether it was a password box");
        return false;
    }

    private static bool OldKind(uint thread)
    {
        var info = new GuiThread { Size = sizeof(GuiThread) };
        if (GetGUIThreadInfo(thread, &info) == 0 || info.Focus == IntPtr.Zero) return false;

        var name = Desk.ClassOf(info.Focus);
        if (!name.Contains("Edit", StringComparison.OrdinalIgnoreCase)) return false;
        if ((GetWindowLong(info.Focus, Style) & PasswordStyle) != 0) return true;

        // Some mask what is typed without saying so in the style.
        _ = SendMessageTimeout(info.Focus, GetPasswordChar, IntPtr.Zero, IntPtr.Zero, AbortIfHung, 100, out var mask);
        return mask != IntPtr.Zero;
    }

    private static bool NewKind()
    {
        IntPtr automation = IntPtr.Zero, element = IntPtr.Zero;
        try
        {
            if (CoCreateInstance(in Automation, IntPtr.Zero, 1, in IidAutomation, out automation) < 0) return false;
            if (((delegate* unmanaged<IntPtr, IntPtr*, int>)Method(automation, 8))(automation, &element) < 0 || element == IntPtr.Zero) return false;

            int password;
            return ((delegate* unmanaged<IntPtr, int*, int>)Method(element, 35))(element, &password) >= 0 && password != 0;
        }
        finally
        {
            if (element != IntPtr.Zero) Marshal.Release(element);
            if (automation != IntPtr.Zero) Marshal.Release(automation);
        }
    }

    private static void* Method(IntPtr self, int slot) => (*(void***)self)[slot];

    private const int Style = -16;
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
    private static partial int GetGUIThreadInfo(uint thread, GuiThread* info);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static partial IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, IntPtr outer, int context, in Guid iid, out IntPtr made);
}
