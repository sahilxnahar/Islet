// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Islet.Modules.TextReplace.Harness;

/// <summary>
/// Finds and answers a Win32 message box belonging to this process.
///
/// MessageBox.Show blocks the thread that calls it, so the only way to check the
/// first-run question from a test is to look for its window from another thread
/// and post the answer back.
/// </summary>
internal static partial class Dialogs
{
    private const string DialogClass = "#32770";
    private const int WmCommand = 0x0111;
    private const int Idno = 7;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(IntPtr hwnd, [Out] char[] buffer, int maxCount);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(IntPtr hwnd, [Out] char[] buffer, int maxCount);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Waits for a message box owned by this process, and returns its title and
    /// body text, or null if none appeared.
    /// </summary>
    internal static (IntPtr Handle, string Title)? WaitForOwnDialog(int timeoutMs)
    {
        var ownProcessId = (uint)Environment.ProcessId;
        var deadline = Environment.TickCount64 + timeoutMs;

        while (Environment.TickCount64 < deadline)
        {
            IntPtr found = IntPtr.Zero;
            var title = string.Empty;

            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;

                GetWindowThreadProcessId(hwnd, out var processId);
                if (processId != ownProcessId) return true;

                var classBuffer = new char[64];
                var classLength = GetClassName(hwnd, classBuffer, classBuffer.Length);
                if (classLength <= 0) return true;
                if (!new string(classBuffer, 0, classLength).Equals(DialogClass, StringComparison.Ordinal)) return true;

                var textBuffer = new char[512];
                var textLength = GetWindowText(hwnd, textBuffer, textBuffer.Length);

                found = hwnd;
                title = textLength > 0 ? new string(textBuffer, 0, textLength) : string.Empty;
                return false;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero) return (found, title);

            Thread.Sleep(200);
        }

        return null;
    }

    /// <summary>Answers "No" to a message box.</summary>
    internal static void AnswerNo(IntPtr dialog) =>
        PostMessage(dialog, WmCommand, new IntPtr(Idno), IntPtr.Zero);

    internal static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        var hash = System.Security.Cryptography.SHA256.HashData(stream);

        var text = new StringBuilder(hash.Length * 2);
        foreach (var b in hash) text.Append(b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        return text.ToString();
    }
}
