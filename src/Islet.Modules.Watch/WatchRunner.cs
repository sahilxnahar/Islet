// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.DynamicIsland;

namespace Islet.Modules.Watch;

/// <summary>
/// Keeps one watch running: finds its window, captures it, draws it in the island,
/// and says so when the window goes.
///
/// Everything with a lifetime lives here — the Direct3D device, the capture, the
/// panel in the island, the timer that goes looking for a window that has not turned
/// up yet. The module itself does almost nothing but hold one of these.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class WatchRunner : IDisposable
{
    /// <summary>
    /// How often to go looking for the watched window.
    ///
    /// Two seconds, which is slow enough to be free — enumerating the desktop's
    /// top-level windows takes well under a millisecond — and quick enough that
    /// reopening the thing you were watching feels like it just comes back. It is
    /// also the backstop for a window that closes without the capture item saying so,
    /// which does happen when a process is killed rather than closed.
    /// </summary>
    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// What the frame rate drops to while the island is a closed pill.
    ///
    /// Not zero, and not a teardown. The capture session and its frame pool stay up,
    /// because they are the expensive part and because stopping them would mean the
    /// first hover after a quiet hour showed an empty box while a new session started
    /// and waited for the window to present something. One frame a second keeps what
    /// is on screen at most a second stale for the price of a quarter of the work.
    /// </summary>
    private const int CollapsedFps = 1;

    private readonly WatchPanel _panel = new();
    private readonly TextBlock _pill;
    private readonly DispatcherTimer _look;
    private readonly Action _repaint;
    private readonly Action<byte[], int, int> _draw;

    private CaptureDevice? _device;
    private FrameGrabber? _grabber;
    private WatchEntry? _watch;

    private int _repaintQueued;
    private bool _stopped;
    private bool _wasEverAttached;

    public WatchRunner()
    {
        _pill = new TextBlock
        {
            // Segoe Fluent Icons: the eye. Matches the glyphs the island already uses
            // for its own readouts.
            Text = "\uE890",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "A watch is running",
        };
        _pill.SetResourceReference(TextBlock.ForegroundProperty, "GlassMuted");

        _look = new DispatcherTimer(DispatcherPriority.Background) { Interval = LookInterval };
        _look.Tick += (_, _) => Look();

        _repaint = Repaint;
        _draw = (pixels, width, height) => _panel.DrawFrame(pixels, width, height);

        IslandSurface.ExpandedChanged += OnIslandExpandedChanged;
    }

    /// <summary>The watch currently running, or null.</summary>
    public WatchEntry? Current => _watch;

    /// <summary>Raised when the picture or the status changes, so a settings page can follow along.</summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Starts, or switches to, a watch. Passing null stops everything and takes the
    /// panel out of the island.
    /// </summary>
    public void Show(WatchEntry? watch)
    {
        Detach();

        _watch = watch;
        _wasEverAttached = false;

        if (watch is null)
        {
            _look.Stop();
            ReleaseDevice();
            IslandSurface.Clear();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _panel.SetCaption(watch.Name);
        _panel.ShowMessage("Looking for the window…");
        _panel.SetStatus("waiting", "GlassFaint");
        _pill.SetResourceReference(TextBlock.ForegroundProperty, "GlassMuted");

        IslandSurface.Show(_panel, WatchPanel.TotalHeight, _pill);

        _look.Start();

        // Do not wait two seconds to try the first time. The window is usually
        // already open — somebody has just chosen it.
        Look();

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Re-reads a watch that has been edited while it is running.</summary>
    public void Refresh()
    {
        if (_watch is null) return;

        _panel.SetCaption(_watch.Name);

        if (_grabber is null) return;

        _grabber.SetRegion(_watch.Region);
        _grabber.Fps = IslandSurface.IsExpanded ? _watch.Fps : CollapsedFps;
    }

    /// <summary>
    /// One pass of the search. Attaches when the window is there, lets go when it is
    /// not, and says which in the island either way.
    /// </summary>
    private void Look()
    {
        if (_stopped || _watch is null) return;

        if (_grabber is not null)
        {
            // Still attached and still there: nothing to do. StillThere is the
            // backstop — a process that is killed outright does not always get the
            // capture item's Closed event delivered.
            if (!_grabber.SourceIsGone && WindowList.StillThere(_grabber.Window)) return;

            ReportGone();
            return;
        }

        var found = WindowList.FindMatch(_watch);
        if (found is null) return;

        Attach(found);
    }

    private void Attach(WindowEntry window)
    {
        _device ??= CaptureDevice.Create();
        if (_device is null)
        {
            _panel.ShowMessage("This machine cannot capture windows.");
            _panel.SetStatus("unavailable", "Bad");
            _look.Stop();
            return;
        }

        var fps = IslandSurface.IsExpanded ? _watch!.Fps : CollapsedFps;
        var grabber = FrameGrabber.Attach(_device, window.Handle, window.Title, _watch!.Region, fps);
        if (grabber is null) return;

        grabber.FrameReady += OnFrameReady;
        grabber.SourceClosed += OnSourceClosed;
        _grabber = grabber;
        _wasEverAttached = true;

        Log.Write($"watch: attached to \"{window.Title}\" ({window.Process})");

        _panel.ShowMessage("Waiting for the window to draw…");
        _panel.SetStatus("live", "Accent");
        _pill.SetResourceReference(TextBlock.ForegroundProperty, "Accent");

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The watched window has gone. Say so rather than leaving the last frame up, and
    /// keep looking: the thing people do with a window they have closed is open it
    /// again.
    /// </summary>
    private void ReportGone()
    {
        var title = _grabber?.Title;
        Detach();

        if (_watch is null) return;

        _panel.ShowMessage(title is null
            ? "That window has closed."
            : $"\u201c{title}\u201d has closed.\nStill watching for it to come back.");
        _panel.SetStatus("closed", "Bad");
        _pill.SetResourceReference(TextBlock.ForegroundProperty, "Bad");

        Log.Write($"watch: \"{title}\" closed; still looking");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSourceClosed(object? sender, EventArgs e)
    {
        // On a capture pool thread. Everything it leads to touches the island.
        _panel.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!_stopped) ReportGone();
        }));
    }

    private void OnFrameReady(object? sender, EventArgs e)
    {
        // Also on a pool thread, and up to four times a second. One repaint may be
        // queued at a time: if the UI thread is busy, the frames that pile up behind
        // it are dropped rather than queued, and the one that finally draws is the
        // newest. Queuing them all would turn a slow moment into a backlog of stale
        // pictures.
        FramesTaken++;

        if (Interlocked.Exchange(ref _repaintQueued, 1) == 1) return;

        _panel.Dispatcher.BeginInvoke(DispatcherPriority.Render, _repaint);
    }

    private void Repaint()
    {
        Interlocked.Exchange(ref _repaintQueued, 0);

        if (_stopped || _grabber is null) return;

        // Nothing is on screen while the island is a pill, so there is no reason to
        // push pixels into a bitmap nobody can see. The frame is still in the
        // grabber's buffer and will be drawn on the next hover.
        if (!IslandSurface.IsExpanded) return;

        _grabber.Read(_draw);
    }

    private void OnIslandExpandedChanged(object? sender, bool expanded)
    {
        if (_stopped || _grabber is null || _watch is null) return;

        _grabber.Fps = expanded ? _watch.Fps : CollapsedFps;

        // Show whatever was captured while the island was shut, straight away, rather
        // than leaving an empty box until the window next presents.
        if (expanded) _grabber.Read(_draw);
    }

    private void Detach()
    {
        var grabber = _grabber;
        _grabber = null;

        if (grabber is null) return;

        grabber.FrameReady -= OnFrameReady;
        grabber.SourceClosed -= OnSourceClosed;
        grabber.Dispose();
    }

    /// <summary>
    /// Lets the Direct3D device go.
    ///
    /// Separate from <see cref="Detach"/> because the two have different lifetimes: a
    /// window that closes should not cost the device, since the window is expected
    /// back. Stopping the module should.
    /// </summary>
    private void ReleaseDevice()
    {
        _device?.Dispose();
        _device = null;
    }

    /// <summary>
    /// The Direct3D device, made if it does not exist yet.
    ///
    /// The picker needs one to take its still, and it would be silly for it to make
    /// its own: a second device is a second driver instance, and the one here is
    /// about to be used by the watch the picker is creating.
    /// </summary>
    public CaptureDevice? EnsureDevice() => _device ??= CaptureDevice.Create();

    /// <summary>
    /// Drops the device if nothing is using it. Called when the picker is cancelled:
    /// the device was made for one still frame and there is no watch to keep it for.
    /// </summary>
    public void ReleaseIdleDevice()
    {
        if (_grabber is not null || _watch is not null) return;

        ReleaseDevice();
    }

    /// <summary>
    /// How many frames this runner has taken since it started. Diagnostics: it is
    /// the one number that says whether a watch is really live, as opposed to
    /// showing a picture that stopped changing an hour ago.
    /// </summary>
    public long FramesTaken { get; private set; }

    /// <summary>True once a window has been found, for the settings page to report.</summary>
    public bool IsAttached => _grabber is not null;

    /// <summary>What to tell someone looking at the settings page.</summary>
    public string Describe()
    {
        if (_watch is null) return "No watch is running.";
        if (_grabber is not null) return $"Watching \u201c{_grabber.Title}\u201d.";

        return _wasEverAttached
            ? "The window closed. Waiting for it to come back."
            : "Waiting for a window that matches.";
    }

    public void Dispose()
    {
        if (_stopped) return;
        _stopped = true;

        IslandSurface.ExpandedChanged -= OnIslandExpandedChanged;

        _look.Stop();
        Detach();
        ReleaseDevice();

        IslandSurface.Clear();

        StateChanged = null;
    }
}
