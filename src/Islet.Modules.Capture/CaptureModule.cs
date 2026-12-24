// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Capture.Recording;

namespace Islet.Modules.Capture;

/// <summary>
/// Screenshots, screen recording, text from the screen, a colour picker and a QR reader. Off
/// until somebody switches it on, and then it holds its names on the shortcuts page and
/// nothing else: no window, no timer, no thread, and no WinRT until it is first asked for.
/// </summary>
public sealed partial class CaptureModule : IModule, IConfigurableModule, IDisposable
{
    /// <summary>
    /// Stable: these go in the saved shortcuts file. None has a key to begin with. Windows,
    /// ShareX and PowerToys have the ones people would expect between them, and a key that
    /// Windows agrees to give is still not proof that no program was using it.
    /// </summary>
    internal static readonly (string Id, string Name, CaptureTool Tool, CaptureAim Aim)[] Actions =
    [
        ("capture.area", "Screenshot of an area", CaptureTool.Screenshot, CaptureAim.Area),
        ("capture.window", "Screenshot of a window", CaptureTool.Screenshot, CaptureAim.Window),
        ("capture.screen", "Screenshot of the whole screen", CaptureTool.Screenshot, CaptureAim.Screen),
        ("capture.text", "Copy text from the screen", CaptureTool.Text, CaptureAim.Area),
        ("capture.colour", "Pick a colour from the screen", CaptureTool.Colour, CaptureAim.Area),
        ("capture.qr", "Read a QR code on the screen", CaptureTool.QrCode, CaptureAim.Area),
    ];

    /// <summary>
    /// Under the same rule: no keys to begin with. While something is being recorded, each of
    /// the first three stops it, so that one key is enough for both.
    /// </summary>
    internal static readonly (string Id, string Name, CaptureAim? Aim)[] RecordingActions =
    [
        ("capture.record", "Record an area of the screen", CaptureAim.Area),
        ("capture.record-window", "Record a window", CaptureAim.Window),
        ("capture.record-screen", "Record the whole screen", CaptureAim.Screen),
        (StopId, "Stop recording the screen", null),
        (PauseId, "Pause recording the screen, or go on", null),
    ];

    internal const string StopId = "capture.record-stop";
    internal const string PauseId = "capture.record-pause";

    private CaptureOptions _options = new();
    private Capturer? _capturer;
    private RecordingControl? _recording;

    public string Id => "capture";

    public string Name => "Screenshots and screen recording";

    public string Description =>
        "Take a screenshot and draw on it, record the screen, copy text or a colour from it, and read a QR code.";

    public bool EnabledByDefault => false;

    internal CaptureOptions Options => _options;

    internal Capturer? Capturer => _capturer;

    internal RecordingControl? Recording => _recording;

    public void Start()
    {
        if (_capturer is not null) return;

        _options = CaptureOptions.Load();
        var recording = _recording = new RecordingControl(_options);
        _capturer = new Capturer(_options) { Record = recording.Begin };
        var dispatcher = Dispatcher.CurrentDispatcher;

        foreach (var (id, name, tool, aim) in Actions)
        {
            ShortcutRegistry.Shared.Add(
                new ShortcutAction(id, "Capture", name, default),

                // It arrives on the shortcut service's thread. At the highest priority, because
                // a menu that was open when the key was pressed may not be for much longer.
                () => dispatcher.BeginInvoke(DispatcherPriority.Send, () => _capturer?.Start(tool, aim)));
        }

        foreach (var (id, name, _) in RecordingActions)
        {
            ShortcutRegistry.Shared.Add(
                new ShortcutAction(id, "Capture", name, default), () => dispatcher.BeginInvoke(DispatcherPriority.Send, () => DoRecording(id)));
        }

        Rescue(_options.RecordingFolder, dispatcher);
    }

    /// <summary>
    /// If Islet or the computer stopped in the middle of a recording, what there is of it gets
    /// its name. One look in one folder, and only if something was ever recorded.
    /// </summary>
    private void Rescue(string folder, Dispatcher dispatcher)
    {
        if (folder.Length == 0) return;

        Task.Run(() =>
        {
            var found = RecordingFile.Rescue(folder);
            if (found.Count == 0) return;
            dispatcher.BeginInvoke(() =>
            {
                if (_recording is null) return;
                Notice.Show(
                    "A recording that was cut short has been saved", System.IO.Path.GetFileName(found[0]) + ". The last second may be missing.",
                    stay: true, ("Show in folder", () => Capturer.ShowInFolder(found[0])));
            });
        });
    }

    internal void DoRecording(string id)
    {
        if (_recording is not { } recording) return;

        if (id == PauseId)
        {
            recording.TogglePause();
        }
        else if (recording.IsBusy || id == StopId)
        {
            recording.Stop();
        }
        else if (_capturer is { IsOpen: true })
        {
            _capturer.Leave();
        }
        else if (recording.HasFolder())
        {
            var aim = Array.Find(RecordingActions, a => a.Id == id).Aim ?? CaptureAim.Area;
            if (aim != CaptureAim.Screen) _capturer?.Start(CaptureTool.Recording, aim);
            else if (Core.Screens.FromCursor() is { } screen) recording.Begin(new RecordingTarget(IntPtr.Zero, screen.Bounds));
        }
    }

    public void Stop()
    {
        if (_capturer is null) return;

        foreach (var action in Actions) ShortcutRegistry.Shared.Remove(action.Id);
        foreach (var action in RecordingActions) ShortcutRegistry.Shared.Remove(action.Id);
        _capturer.Leave();
        _capturer = null;

        // This waits for the file, for a moment. The program may be about to end.
        _recording?.Dispose();
        _recording = null;
        Notice.CloseAny();
    }

    /// <summary>The same as stopping. The host stops modules and never disposes them.</summary>
    public void Dispose() => Stop();

    public object CreateSettingsView()
    {
        // The page can be opened before the module has ever run.
        if (_capturer is null) _options = CaptureOptions.Load();
        return new CaptureSettingsView(_options);
    }
}
