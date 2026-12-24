// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using Islet.Core;

namespace Islet.Modules.Camera;

/// <summary>
/// A floating live picture of the webcam, on a shortcut.
///
/// <para>
/// The camera is opened only while the window is open. Starting this module opens
/// nothing and lights no indicator — it registers a shortcut and stops. That is
/// the whole privacy design: the hardware light means Islet is showing you
/// yourself, and nothing else in the module can turn the camera on.
/// </para>
/// </summary>
public sealed partial class CameraModule : IConfigurableModule, IDisposable
{
    internal const string ShortcutId = "camera.toggle";

    private CameraOptions _options = new();
    private CameraWindow? _window;

    public string Id => "camera";

    public string Name => "Camera preview";

    public string Description =>
        "A live picture of your webcam in a small floating window. Never records.";

    // Switching it on claims a shortcut and nothing else: the webcam is not opened
    public bool EnabledByDefault => true;

    public void Start()
    {
        _options = CameraOptions.Load();

        ShortcutRegistry.Shared.Add(
            new ShortcutAction(
                ShortcutId,
                Group: Name,
                Name: "Show or hide the camera preview",
                Default: new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Alt, 0x43)),
            Toggle);
    }

    public void Stop()
    {
        ShortcutRegistry.Shared.Remove(ShortcutId);

        // Closing the window is what releases the camera. Leaving it open after the
        // module is switched off would leave the indicator lit by a module the user
        // believes is off, which is the worst state this feature could be in.
        Close();
    }

    internal void Toggle()
    {
        // A WPF Window can only be constructed on an STA thread with a dispatcher,
        // and whoever calls this need not be on one — a hot key handler, a tray
        // menu, or a test. Getting this wrong throws "the calling thread must be
        // STA" from deep inside the framework, with nothing in the message naming
        // the camera, so it is marshalled here rather than left to each caller.
        var ui = Application.Current?.Dispatcher;
        if (ui is not null && !ui.CheckAccess()) { ui.Invoke(Toggle); return; }

        if (_window is not null) { Close(); return; }

        _window = new CameraWindow(_options);
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }

    private void Close()
    {
        if (_window is null) return;

        // Stop() can arrive off the UI thread; the window must close on its own.
        if (_window.Dispatcher.CheckAccess()) _window.Close();
        else _window.Dispatcher.Invoke(() => _window?.Close());

        _window = null;
    }


    /// <summary>
    /// Owning a window that owns a camera makes this disposable too. It does the
    /// same thing Stop does, because for this module there is nothing to release
    /// except the device, and there is no state worth keeping once it is gone.
    /// </summary>
    public void Dispose() => Close();
    public object CreateSettingsView() => new CameraSettingsView(_options);
}
