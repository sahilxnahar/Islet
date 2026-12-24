// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <summary>What the three buttons do. A seam: the checks open nothing.</summary>
internal interface IOpener
{
    /// <summary>What has to be asked before this is opened, or null.</summary>
    string? Question(Facts facts);

    /// <param name="done">Null when it went well, otherwise why not, as a sentence. On the thread that called.</param>
    void Open(Facts facts, Action<string?> done);

    void ShowInFolder(Facts facts, Action<string?> done);

    /// <returns>Why not, or null.</returns>
    string? CopyPath(Facts facts);
}

/// <param name="start">What does the starting. The checks pass one that only listens.</param>
internal sealed partial class Opener(Action<ProcessStartInfo>? start = null, bool? isElevated = null) : IOpener
{
    private const int NotFound = 2, NoPath = 3, Denied = 5, NoProgram = 1155, Cancelled = 1223;

    private readonly Action<ProcessStartInfo> _start = start ?? (static info => Process.Start(info)?.Dispose());
    private readonly bool _isElevated = isElevated ?? Environment.IsPrivilegedProcess;

    public string? Question(Facts facts)
    {
        if (facts.IsFolder) return null;
        if (facts.OnlineOnly) return Tr("Opening this downloads it first. Open it?");
        return CanRunSomething(facts.Ending) ? Tr("Opening this can run a program or change something on this PC. Open it anyway?") : null;
    }

    /// <summary>By our own list, and by the one Windows keeps for things that arrive by mail.</summary>
    internal static bool CanRunSomething(string ending) => Kinds.CanRunSomething(ending) || (ending.Length > 0 && AssocIsDangerous(ending));

    public void Open(Facts facts, Action<string?> done) => OnItsOwnThread(() =>
    {
        // Whatever it started would be an administrator too, and nobody asked for that.
        if (_isElevated) return Tr("Islet is running as administrator, and so would whatever it opened. Open it from File Explorer instead.");

        // The backslash matters. Without it Windows takes "Reports" for "Reports.exe" when both are there.
        var what = facts.IsFolder ? facts.Path.TrimEnd('\\') + '\\' : facts.Path;
        try
        {
            // By the shell, so that Windows still warns about something that was downloaded.
            _start(new ProcessStartInfo(what) { UseShellExecute = true, WorkingDirectory = facts.IsFolder ? "" : Path.GetDirectoryName(facts.Path) ?? "" });
            return null;
        }
        catch (Win32Exception ex)
        {
            return ex.NativeErrorCode switch
            {
                Cancelled => null,
                NotFound or NoPath => Tr("It is no longer there."),
                Denied => Tr("Windows would not allow it."),
                NoProgram => Tr("No program is set to open this kind of file."),
                _ => Tr("Windows could not open it."),
            };
        }
    }, done);

    public void ShowInFolder(Facts facts, Action<string?> done) => OnItsOwnThread(() =>
    {
        var failed = Tr("Windows could not show it in its folder.");
        if (SHParseDisplayName(facts.Path, IntPtr.Zero, out var item, 0, out _) != 0) return failed;
        try
        {
            return SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) == 0 ? null : failed;
        }
        finally
        {
            Marshal.FreeCoTaskMem(item);
        }
    }, done);

    public string? CopyPath(Facts facts)
    {
        try
        {
            Clipboard.SetDataObject(facts.Path, copy: true);
            return null;
        }
        catch (COMException)
        {
            // Another program is in the middle of using it.
            return Tr("The clipboard is busy. Try again.");
        }
    }

    /// <summary>
    /// A drive that has gone to sleep can take half a minute, and the shell wants a thread of a kind
    /// the thread pool does not have.
    /// </summary>
    private static void OnItsOwnThread(Func<string?> what, Action<string?> done)
    {
        var back = Dispatcher.CurrentDispatcher;
        var thread = new Thread(() =>
        {
            string? answer;
            try
            {
                answer = what();
            }
            catch (Exception ex)
            {
                // Out of a thread of its own it would end the whole app. The message has the path in it.
                Log.Write($"preview: something could not be opened ({ex.GetType().Name})");
                answer = Tr("Windows could not open it.");
            }

            back.BeginInvoke(() => done(answer));
        }) { IsBackground = true, Name = "Preview: open" }; // Not translated

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssocIsDangerous(string ending);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint want, out uint attributes);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);
}
