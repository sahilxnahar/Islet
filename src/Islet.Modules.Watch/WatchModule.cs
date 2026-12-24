// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using Islet.Core;

namespace Islet.Modules.Watch;

/// <summary>
/// Keeps part of another window visible in the island while that window is buried.
///
/// This is the one thing in the suite that Windows has no answer to at all. Always
/// On Top keeps a whole window in front of everything, which is not what anybody
/// wants when the interesting part is a progress bar twenty pixels tall; picture-in-
/// picture exists for video and nothing else. So a build log, a render, a download or
/// a long test run is either in front of your work or invisible, and people solve it
/// by alt-tabbing every thirty seconds.
///
/// It starts enabled, because on its own it does nothing: with no watches saved there
/// is no capture, no Direct3D device and no timer — the module is an object with four
/// fields. Capture starts when somebody picks a window, and stops when they stop it.
///
/// Nothing captured is written anywhere. The pixels go from the compositor to a
/// buffer to the island and are overwritten by the next frame; <c>watch.json</c>
/// holds a title pattern, a process name and four numbers.
/// </summary>
public sealed partial class WatchModule : IModule, IWorkspaceModule, IDisposable
{
    private WatchOptions _options = new();
    private WatchRunner? _runner;
    private bool _running;

    public string Id => "watch";

    public string Name => "Watch";

    public string Description =>
        "Keeps a corner of another window \u2014 a progress bar, a build log \u2014 visible in the island while it is buried.";

    public bool IsAvailable => Capture.IsSupported;

    public string? UnavailableReason => IsAvailable
        ? null
        : "Needs Windows 10 version 2004 or newer, on a machine where Windows' own window capture is available. " +
          $"This is {WindowsVersion.Describe()}.";

    /// <summary>
    /// On by default. It watches nothing until a window is picked, and it changes
    /// nothing about the machine when it does — it reads a window the compositor is
    /// already drawing.
    /// </summary>
    public bool EnabledByDefault => true;

    /// <summary>Segoe Fluent Icons: the eye.</summary>
    public string Glyph => "\uE890";

    public void Start()
    {
        if (_running || !Capture.IsSupported) return;
        _running = true;

        _options = WatchOptions.Load();
        _runner = new WatchRunner();

        // Only if one was left running. A saved watch that is not the active one
        // costs nothing but its five lines in a JSON file.
        if (_options.Active is { } active)
        {
            Log.Write($"watch: resuming \u201c{active.Name}\u201d");
            _runner.Show(active);
        }
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        // The guard is for the platform analyser as much as for the machine: the
        // runner holds Windows 10 2004 capture types, and nothing can have created
        // one unless Start got past the same check.
        if (Capture.IsSupported) _runner?.Dispose();
        _runner = null;
    }

    public object CreateWorkspaceView() => new WatchWorkspaceView(this);

    // ---- what the workspace page drives ----

    internal IReadOnlyList<WatchEntry> Watches => _options.Watches;

    internal WatchRunner? Runner => _runner;

    /// <summary>
    /// Saves a watch and makes it the one the island shows.
    ///
    /// Separate from the picker so that a watch can be added without one  14 which is
    /// how the live harness drives this module without a person in front of it.
    /// </summary>
    internal void AddWatch(WatchEntry watch)
    {
        ArgumentNullException.ThrowIfNull(watch);

        if (!_options.Watches.Exists(w => w.Id == watch.Id)) _options.Watches.Add(watch);

        _options.ActiveId = watch.Id;
        _options.Save();

        if (Capture.IsSupported) _runner?.Show(_options.Active);
    }

    internal string? ActiveId => _options.ActiveId;

    internal string Describe()
    {
        if (!Capture.IsSupported) return "Window capture is not available on this machine.";
        if (_runner is null) return "The module is switched off.";

        return _runner.Describe();
    }

    /// <summary>Makes a watch the one the island shows, or stops it if it already was.</summary>
    internal void SetActive(string? id)
    {
        _options.ActiveId = id;
        _options.Save();

        if (!Capture.IsSupported || _runner is null) return;

        _runner.Show(_options.Active);
    }

    internal void Remove(string id)
    {
        _options.Watches.RemoveAll(w => w.Id == id);

        if (_options.ActiveId == id) _options.ActiveId = null;
        _options.Save();

        if (!Capture.IsSupported || _runner is null) return;

        _runner.Show(_options.Active);
    }

    /// <summary>
    /// Opens the picker, and saves whatever comes back.
    ///
    /// A new watch is made the active one straight away: somebody who has just chosen
    /// a window and drawn a box on it means to see it now, and making them press
    /// Show afterwards would be a step for the sake of consistency.
    /// </summary>
    internal bool PickWatch(Window? owner, WatchEntry? editing)
    {
        if (!Capture.IsSupported || _runner is null) return false;

        var device = _runner.EnsureDevice();
        if (device is null)
        {
            Log.Write("watch: no capture device, so the picker cannot show anything");
            return false;
        }

        var picker = new WatchPicker(device, editing) { Owner = owner };
        var chose = picker.ShowDialog() == true;

        if (!chose)
        {
            // Nothing came of it. If no watch is running, the device the picker needed
            // has no reason to stay: it was created for one still frame.
            _runner.ReleaseIdleDevice();
            return false;
        }

        AddWatch(picker.Result);
        return true;
    }

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}
