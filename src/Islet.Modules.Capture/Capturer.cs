// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Capture.Recording;
using Microsoft.Win32;

namespace Islet.Modules.Capture;

/// <summary>
/// Runs one capture from start to finish. Between captures it holds nothing: no window, no
/// timer and no picture.
/// </summary>
internal sealed class Capturer : ICaptureActions
{
    private const string LeaveKeyId = "capture.leave";

    private readonly CaptureOptions _options;
    private readonly List<OverlayWindow> _windows = [];
    private CaptureSession? _session;
    private Countdown? _countdown;
    private bool _busy;
    private bool _borrowedEscape;

    internal Capturer(CaptureOptions options) => _options = options;

    internal bool IsOpen => _session is not null;

    internal IReadOnlyList<OverlayWindow> Windows => _windows;

    /// <summary>Asks where to save. Replaced by the checks, which open no dialogs.</summary>
    internal Func<Window?, string?> PickFolder { get; set; } = AskForFolder;

    /// <summary>What is to be recorded has been chosen, and everything here has closed.</summary>
    internal Action<RecordingTarget, string?>? Record { get; set; }

    // ---- starting ----

    /// <summary>
    /// Begins a capture. The same shortcut during the countdown calls it off, and while the
    /// screen is frozen it leaves.
    /// </summary>
    /// <param name="delay">Seconds, or null for what the settings say.</param>
    internal void Start(CaptureTool tool, CaptureAim aim = CaptureAim.Area, int? delay = null)
    {
        if (_countdown is not null)
        {
            _countdown.Close();
            return;
        }

        if (IsOpen)
        {
            Leave();
            return;
        }

        var wait = delay ?? (tool == CaptureTool.Screenshot ? _options.Delay : 0);
        if (wait <= 0)
        {
            Freeze(tool, aim);
            return;
        }

        _countdown = new Countdown(Core.Screens.FromCursor(), wait, () => Freeze(tool, aim));
        _countdown.Closed += (_, _) => _countdown = null;
        _countdown.Show();
    }

    private void Freeze(CaptureTool tool, CaptureAim aim)
    {
        Notice.CloseAny();
        LetTheScreenCatchUp();

        // Before the picture and not after: a window opened between the two would be offered
        // without being in it.
        var windows = WindowBoxes.Read();
        if (ScreenGrab.Freeze() is not { } screens)
        {
            Notice.Show("Windows would not give a picture of the screen.", "This happens while the screen is locked, or over some remote connections.");
            return;
        }

        var point = NativeMethods.GetCursorPos(out var cursor) ? cursor : default;
        Open(new CaptureSession(screens, windows, tool, aim, point.X, point.Y));
    }

    /// <summary>
    /// The command palette, the countdown and the last notice have been told to go, and are
    /// still on the screen until it is next drawn.
    /// </summary>
    private static void LetTheScreenCatchUp()
    {
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Loaded);
        _ = NativeMethods.DwmFlush();
        _ = NativeMethods.DwmFlush();
    }

    internal void Open(CaptureSession session, bool takeKeyboard = true)
    {
        _session = session;
        session.Settled += OnSettled;

        foreach (var screen in session.Screens.Screens)
        {
            var window = new OverlayWindow(session, screen, this, () => _options.ColourFormat);
            window.Activated += (_, _) => GiveBackEscape();
            window.Deactivated += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.Background, OnMaybeLeft);
            _windows.Add(window);
            window.Show();
        }

        if (!takeKeyboard) return;

        var home = _windows.First(w => w.Screen == session.Screen);
        home.Activate();
        home.Focus();

        // After a delay another program is in front, and Windows does not let this one take
        // the keyboard from it. The mouse works regardless. Escape is borrowed until the
        // first click, so that nobody is left looking at a screen that will not go away.
        if (OwnsTheKeyboard()) return;
        _borrowedEscape = HotKeys.Shared.Register(LeaveKeyId, new HotKey(HotKeyModifiers.None, 0x1B), Leave).Ok;
    }

    private static bool OwnsTheKeyboard()
    {
        _ = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out var process);
        return process == (uint)Environment.ProcessId;
    }

    private void GiveBackEscape()
    {
        if (!_borrowedEscape) return;
        _borrowedEscape = false;
        HotKeys.Shared.Unregister(LeaveKeyId);
    }

    /// <summary>
    /// Somebody has gone to another program, with Alt+Tab perhaps. This covers whatever they
    /// went to, so it goes, unless they have drawn something they would lose.
    /// </summary>
    private void OnMaybeLeft()
    {
        if (_session is null || _busy || _windows.Any(w => w.IsActive) || _session.Drawing.Marks.Count > 0) return;
        if (_windows.Any(w => w.Entry is not null) || OwnsTheKeyboard()) return;
        Leave();
    }

    /// <summary>Closes everything, whatever stage it is at.</summary>
    public void Leave()
    {
        _countdown?.Close();
        GiveBackEscape();

        if (_session is null) return;
        _session.Settled -= OnSettled;
        _session = null;

        var windows = _windows.ToList();
        _windows.Clear();
        foreach (var window in windows) window.Close();
        Tidy.Soon();
    }

    // ---- what is done with it ----

    private void OnSettled()
    {
        if (_session is not { } session) return;

        switch (session.Tool)
        {
            case CaptureTool.Colour:
                TakeColour(session.Screens.ColourAt(session.X, session.Y));
                break;

            // The window first and the overlay after: Windows lets a program open one in
            // front only while the program is in front itself.
            case CaptureTool.Text:
                new TextWindow(session.Screens.Crop(session.Area), _options, WindowBoxes.Warning(session.Windows, session.Area)).Show();
                Leave();
                break;

            case CaptureTool.QrCode:
                new QrWindow(session.Screens.Crop(session.Area)).Show();
                Leave();
                break;

            case CaptureTool.Recording:
                var window = session.Aim == CaptureAim.Window ? session.Hovered?.Handle ?? IntPtr.Zero : IntPtr.Zero;
                var warning = WindowBoxes.Warning(session.Windows, session.Area);
                Leave();
                Record?.Invoke(new RecordingTarget(window, session.Area), warning);
                break;
        }
    }

    private void TakeColour(Rgb colour)
    {
        var text = ColourText.Write(colour, _options.ColourFormat);
        Leave();

        if (!ClipboardCopy.Put(text))
        {
            Notice.Show("The clipboard is busy. Try again.");
            return;
        }

        _options.Remember(colour);
        _options.Save();
        Notice.Show($"Copied {text}");
    }

    public PictureFormat Format
    {
        get => _options.Format;
        set
        {
            _options.Format = value;
            _options.Save();
        }
    }

    public void Copy()
    {
        if (Finish() is not { } picture) return;

        // Closed only once it has worked: until then this is the only copy there is.
        if (!ClipboardCopy.Put(picture))
        {
            Say("The clipboard is busy. Try again.");
            return;
        }

        var size = OverlaySurface.Size(_session!.Area);
        var warning = WindowBoxes.Warning(_session.Windows, _session.Area);
        Leave();
        Notice.Show($"Screenshot copied, {size}", warning);
    }

    public void Save()
    {
        if (Finish() is not { } picture || _busy) return;

        if (string.IsNullOrEmpty(_options.Folder) || !Directory.Exists(_options.Folder))
        {
            _busy = true;
            var chosen = PickFolder(_windows.FirstOrDefault(w => w.IsActive) ?? _windows.FirstOrDefault());
            _busy = false;
            if (chosen is null || _session is null) return;

            _options.Folder = chosen;
            _options.Save();
        }

        string path;
        try
        {
            path = PictureFile.Save(picture, _options.Folder, _options.Format, DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Write($"capture: a picture could not be saved ({ex.GetType().Name})");
            Say("It could not be saved in that folder. Choose another on the Capture page, or copy it instead.");
            return;
        }

        var warning = WindowBoxes.Warning(_session!.Windows, _session.Area);
        Leave();
        Notice.Show(
            "Screenshot saved", warning is null ? Path.GetFileName(path) : Path.GetFileName(path) + ". " + warning,
            ("Show in folder", () => ShowInFolder(path)));
    }

    private BitmapSource? Finish()
    {
        if (_session is not { IsSettled: true, Tool: CaptureTool.Screenshot } session) return null;
        foreach (var window in _windows) window.CommitText();
        return FinishedPicture.Make(session.Screens.Crop(session.Area), session.Area, session.Drawing.Marks);
    }

    private void Say(string message)
    {
        foreach (var window in _windows) window.Say(message);
    }

    internal static string? AskForFolder(Window? owner) => AskForFolder(owner, "Where screenshots are saved");

    internal static string? AskForFolder(Window? owner, string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true ? dialog.FolderName : null;
    }

    internal static void ShowInFolder(string path)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Log.Write($"capture: the folder could not be opened ({ex.GetType().Name})");
        }
    }
}
