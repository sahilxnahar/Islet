// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <summary>
/// Opens the preview, keeps it on the file that is selected, and closes it.
///
/// Everything that can take time is done elsewhere: asking File Explorer what is selected, and
/// reading the file. What comes back is thrown away if the selection has moved on meanwhile.
/// With no preview open there is nothing here but a few fields.
/// </summary>
internal sealed partial class Previewer : IDisposable
{
    /// <summary>Holding an arrow key down goes past thirty files a second. This is how long one must stay to be read.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(35);

    /// <summary>Most files are on screen before this. For the others the name goes up first.</summary>
    private const int Patience = 180;

    private readonly ISelection _selection;
    private readonly IOpener _opener;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>
    /// A share that has gone away holds on to whoever asks it for half a minute, and cannot be told to
    /// stop. No more than three may be waiting like that.
    /// </summary>
    private readonly SemaphoreSlim _reading = new(3);

    private readonly DispatcherTimer _settling;
    private readonly WinEventProc _heard;
    private PreviewWindow? _window;
    private CancellationTokenSource? _load;
    private FileList _list;
    private Selected _showing;
    private DateTime _written;
    private int _asked;

    /// <summary>Questions File Explorer has not answered. When it hangs, they must not pile up with every key.</summary>
    private int _waiting;

    private IntPtr _frontHook, _selectionHook;
    private ScreenRect? _lastPlace;
    private bool _placed, _movedByHand;

    internal Previewer(ISelection selection, IOpener opener)
    {
        _selection = selection;
        _opener = opener;
        _settling = new DispatcherTimer(DispatcherPriority.Input, _dispatcher) { Interval = Settle };
        _settling.Tick += (_, _) =>
        {
            _settling.Stop();
            Ask(0, opening: false);
        };
        _heard = Heard;
    }

    /// <summary>For the checks: everything but putting it on the screen and listening to Windows.</summary>
    internal bool OffScreen { get; init; }

    /// <summary>Where the keyboard is. A seam for the checks.</summary>
    internal Func<FileList> Now { get; init; } = Where.Now;

    internal bool IsOpen => _window is not null;

    internal PreviewWindow? Window => _window;

    internal event Action? OpenChanged;

    /// <summary>From asking for a file to having it on screen, the last time. For the measuring.</summary>
    internal TimeSpan Took { get; private set; }

    /// <summary>Raised when a file is on screen.</summary>
    internal event Action? Drawn;

    /// <summary>Whatever is selected there. Nothing happens if nothing is.</summary>
    /// <param name="keyboard">Whether the preview takes the keyboard. Space leaves it where it is.</param>
    internal void Show(FileList list, bool keyboard = false)
    {
        _list = list;
        Ask(0, opening: true, keyboard);
    }

    /// <summary>The selection may have changed.</summary>
    internal void Follow()
    {
        if (_window is null) return;
        _settling.Stop();
        _settling.Start();
    }

    internal void Close() => _window?.Close();

    /// <summary>Puts the keyboard in the preview that is open, or closes it if it is there already.</summary>
    internal void TakeKeyboardOrClose()
    {
        if (_window is null) return;
        if (_window.IsActive) _window.Close();
        else _window.Activate();
    }

    private async void Ask(int by, bool opening, bool keyboard = false)
    {
        var mine = ++_asked;
        var began = Stopwatch.GetTimestamp();

        // Explorer may have gone to another folder, tab or window since.
        if (!opening && Now() is { IsKnown: true } now) _list = now;
        var list = _list;
        if (!list.IsKnown || _waiting >= 3) return;

        Selected selected;
        try
        {
            _waiting++;
            selected = await OnAShellThread(() => by == 0 ? _selection.Read(list) : _selection.Move(list, by)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Log.Write($"preview: what is selected could not be found out ({ex.GetType().Name})");
            return;
        }
        finally
        {
            _waiting--;
        }

        // Nothing selected, or something that is not a file. What is on screen stays.
        if (mine != _asked || selected.Path is null || (!opening && _window is null)) return;
        await Load(selected, began, keyboard).ConfigureAwait(true);
    }

    /// <summary>
    /// File Explorer's windows answer only on a thread of the kind the shell uses itself. Asked from
    /// one of the pool's, they say that nothing is selected.
    /// </summary>
    private static Task<Selected> OnAShellThread(Func<Selected> ask)
    {
        var answer = new TaskCompletionSource<Selected>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { answer.SetResult(ask()); }
            catch (Exception ex) { answer.SetException(ex); }
        }) { IsBackground = true, Name = "Preview: selection" }; // Not translated
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return answer.Task;
    }

    private async Task Load(Selected selected, long began, bool keyboard)
    {
        // Explorer says the same thing several times over. A file saved again is not the same.
        if (_window is not null && selected == _showing && _window.Facts is not null && await Task.Run(() => WrittenAt(selected.Path!)).ConfigureAwait(true) == _written) return;

        _load?.Cancel();
        _load?.Dispose();
        var load = _load = new CancellationTokenSource();
        var stop = load.Token;
        _showing = selected;

        var box = Screens.FromWindow(_list.Top) is { } screen ? Math.Max(screen.WorkArea.Width, screen.WorkArea.Height) : 1920;
        var reading = Task.Run(() => Read(selected.Path!, box, stop), CancellationToken.None);

        using (var enough = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            await Task.WhenAny(reading, Task.Delay(Patience, enough.Token)).ConfigureAwait(true);
            await enough.CancelAsync().ConfigureAwait(true);
        }

        if (!reading.IsCompleted && !stop.IsCancellationRequested)
        {
            Prepare(keyboard).ShowWaiting(Path.GetFileName(selected.Path!.TrimEnd('\\')) is { Length: > 0 } name ? name : selected.Path);
            PutOnScreen(null, keyboard);
        }

        var read = await reading.ConfigureAwait(true);
        if (stop.IsCancellationRequested || read is not var (facts, content))
        {
            if (read is { } late) Discard(late.Content);
            return;
        }

        _written = facts.Modified;
        Prepare(keyboard).Show(facts, content, selected.Count);
        PutOnScreen(content, keyboard);
        Took = Stopwatch.GetElapsedTime(began);
        Drawn?.Invoke();

        if (content.Later is { } later)
        {
            var window = _window!;
            _ = Task.Run(
                () =>
                {
                    try { later(about => _dispatcher.BeginInvoke(() => { if (window.Shown == content) window.ShowAbout(about); }), stop); }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { Log.Write($"preview: a folder could not be counted ({ex.GetType().Name})"); }
                },
                CancellationToken.None);
        }
    }

    private static DateTime WrittenAt(string path)
    {
        try { return File.GetLastWriteTime(Disk.Exact(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    /// <summary>Null when it was called off. Whatever goes wrong with the file is a card that says so.</summary>
    private async Task<(Facts Facts, Content Content)?> Read(string path, int box, CancellationToken stop)
    {
        try
        {
            await _reading.WaitAsync(stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        try
        {
            stop.ThrowIfCancellationRequested();
            Facts facts;
            try
            {
                facts = Disk.FactsOf(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                facts = new Facts(path) { Name = Path.GetFileName(path) };
                return (facts, new CardContent([]) { Note = Say.Why(ex) });
            }

            return (facts, Loader.Load(facts, box, stop));
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            // Nothing a file does may end the whole app, not even what nobody has thought of.
            Log.Write($"preview: a file could not be looked at ({ex.GetType().Name}, 0x{ex.HResult:X8})");
            return (new Facts(path) { Name = Path.GetFileName(path) }, new CardContent([]) { Note = Tr("Windows could not read it.") });
        }
        finally
        {
            _reading.Release();
        }
    }

    private static void Discard(Content content) => (content as PdfContent)?.Pages.Dispose();

    // ---- the window ----

    private PreviewWindow Prepare(bool keyboard)
    {
        if (_window is not null) return _window;

        _window = new PreviewWindow(_opener) { ShowActivated = keyboard };
        _window.Step += by => Ask(by, opening: false);
        _window.Closed += (_, _) => OnClosed();
        _window.Activated += (_, _) => _window!.Topmost = false;
        _placed = _movedByHand = false;
        Listen();
        OpenChanged?.Invoke();
        return _window;
    }

    /// <param name="content">Null while it is still being read.</param>
    private void PutOnScreen(Content? content, bool keyboard)
    {
        var window = _window!;
        var handle = new WindowInteropHelper(window).EnsureHandle();

        // Once somebody has given it a place and a size it keeps them, until it is closed.
        if (_placed && !_movedByHand && window.WindowState == System.Windows.WindowState.Normal && _lastPlace is { } last && PlaceOf(handle) != last) _movedByHand = true;

        if (!_movedByHand && window.WindowState == System.Windows.WindowState.Normal && (content is not null || !_placed) &&
            (_placed ? Screens.FromWindow(handle) : Screens.FromWindow(_list.Top) ?? Screens.Primary()) is { } screen)
        {
            var size = Place.Wanted(content ?? new CardContent([]), screen.Scale, new System.Windows.Size(screen.WorkArea.Width / screen.Scale, screen.WorkArea.Height / screen.Scale));
            var at = Place.Middle(size, screen.Scale, screen.WorkArea);

            // Twice the first time: arriving on a monitor with another scale makes Windows resize it.
            Move(handle, at);
            if (!_placed) Move(handle, at);
            _placed = true;
        }

        if (!window.IsVisible && !OffScreen)
        {
            window.Topmost = !keyboard;
            window.Show();
            if (keyboard) window.Activate();
        }

        _lastPlace = PlaceOf(handle);
    }

    private void OnClosed()
    {
        var hadKeyboard = _window?.IsActive == true || Where.GetForegroundWindow() == IntPtr.Zero;
        _asked++;
        _settling.Stop();
        _load?.Cancel();
        _load?.Dispose();
        _load = null;
        _window = null;
        _showing = default;
        Unhook();

        // Back to the files, or the next Space would go nowhere.
        if (hadKeyboard && _list.IsKnown && !OffScreen) SetForegroundWindow(_list.Top);

        Tidy.Soon();
        OpenChanged?.Invoke();
    }

    public void Dispose()
    {
        Close();
        _asked++;
        _load?.Cancel();
        Unhook();
    }

    // ---- keeping up with File Explorer, only while a preview is open ----

    private const uint Foreground = 0x0003, FocusChanged = 0x8005, SelectionLast = 0x8009;

    private void Listen()
    {
        const uint OutOfContext = 0, SkipOwnProcess = 2;
        if (OffScreen) return;
        _frontHook = SetWinEventHook(Foreground, Foreground, IntPtr.Zero, _heard, 0, 0, OutOfContext);
        _ = Where.GetWindowThreadProcessId(_list.Top, out var explorer);
        if (explorer != 0) _selectionHook = SetWinEventHook(FocusChanged, SelectionLast, IntPtr.Zero, _heard, explorer, 0, OutOfContext | SkipOwnProcess);
    }

    private void Unhook()
    {
        if (_frontHook != IntPtr.Zero) UnhookWinEvent(_frontHook);
        if (_selectionHook != IntPtr.Zero) UnhookWinEvent(_selectionHook);
        _frontHook = _selectionHook = IntPtr.Zero;
    }

    private void Heard(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time)
    {
        if (_window is null) return;
        if (what == Foreground) InFront(window);
        else Follow();
    }

    /// <summary>
    /// Above File Explorer while that is what somebody is using. Turning to another program closes a
    /// preview nobody has touched, and leaves one they have clicked in where it is, as a window like
    /// any other.
    /// </summary>
    private void InFront(IntPtr window)
    {
        var handle = new WindowInteropHelper(_window!).Handle;
        if (window == handle || window == IntPtr.Zero) return;

        if (Where.IsExplorer(window))
        {
            _window!.Topmost = true;
            Follow();
        }
        else if (_window!.WasTouched)
        {
            _window.Topmost = false;
        }
        else
        {
            Close();
        }
    }

    private static ScreenRect? PlaceOf(IntPtr window) =>
        GetWindowRect(window, out var at) ? new ScreenRect(at.Left, at.Top, at.Right, at.Bottom) : null;

    private static void Move(IntPtr window, ScreenRect to)
    {
        const uint NoZOrder = 0x4, NoActivate = 0x10;
        SetWindowPos(window, IntPtr.Zero, to.Left, to.Top, to.Width, to.Height, NoZOrder | NoActivate);
    }

    private delegate void WinEventProc(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(IntPtr hook);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Rect at);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}

/// <summary>
/// Hands back what a preview took. A photo is ten megabytes, a page four, and the runtime collects
/// when it next needs room, which an application that then sits idle never does. The same as
/// <c>Tidy</c> in Capture, which is internal there.
/// </summary>
internal static class Tidy
{
    internal static void Soon() =>
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, static () => Task.Run(Now));

    internal static void Now()
    {
        // Twice, because a picture's own memory goes when it is finalised, after the first.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
