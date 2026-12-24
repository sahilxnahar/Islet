// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// The things the island notices on its own, and the one rule that governs them all:
/// none of it may happen while the island is starting.
///
/// The island costs about half a second at login and all of it is WPF's first-window
/// tax — it is simply the first window the process creates, and somebody has to pay
/// for the framework to wake up. That number is the module's budget, it is in the
/// log every time Islet runs, and anything added here that reads a settings file,
/// starts a FileSystemWatcher or walks the device list during
/// <see cref="IslandWindow"/>'s constructor would show up in it immediately.
///
/// So this class is constructed and then does nothing for three seconds. The delay
/// is a one-shot timer at <see cref="DispatcherPriority.ApplicationIdle"/>, so it
/// cannot even run until WPF has finished everything it has queued, and by the time
/// it fires the island has been on screen for a while and <c>module.Start()</c>
/// returned long ago. The settings file is then read on the thread pool rather than
/// on the dispatcher, because <c>System.Text.Json</c>'s first use in a process is
/// tens of milliseconds and there is no reason for the UI thread to be the one to
/// pay it.
///
/// Every watcher is off by default. With them all off, the only thing that ever happens
/// here is one file read, three seconds after login, on a background thread.
/// </summary>
internal sealed class IslandExtras : IDisposable
{
    /// <summary>
    /// How long after the island appears before anything here starts.
    ///
    /// Three seconds is not a tuned number; it is "comfortably after everything else
    /// in the app has finished starting". Nothing here is time-critical — the
    /// downloads folder is not going anywhere and neither is the mouse's battery.
    /// </summary>
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(3);

    private readonly Dispatcher _dispatcher;
    private readonly Action<IslandNotice> _post;
    private readonly Func<bool> _use24Hour;

    private DispatcherTimer? _delay;
    private DownloadWatcher? _downloads;
    private DeviceBatteryWatcher? _batteries;
    private NotificationWatcher? _notifications;
    private MeetingWatcher? _meetings;
    private IslandExtrasOptions? _options;
    private bool _stopped;

    internal IslandExtras(Dispatcher dispatcher, Action<IslandNotice> post, Func<bool> use24Hour)
    {
        _dispatcher = dispatcher;
        _post = post;
        _use24Hour = use24Hour;
    }

    /// <summary>Queues the real start for later and returns immediately.</summary>
    internal void StartLater()
    {
        _delay = new DispatcherTimer(DispatcherPriority.ApplicationIdle, _dispatcher)
        {
            Interval = StartupDelay,
        };

        _delay.Tick += (_, _) =>
        {
            _delay?.Stop();
            _delay = null;
            _ = StartAsync();
        };

        _delay.Start();
    }

    public void Dispose()
    {
        _stopped = true;

        _delay?.Stop();
        _delay = null;

        _downloads?.Dispose();
        _downloads = null;

        _batteries?.Dispose();
        _batteries = null;

        _notifications?.Dispose();
        _notifications = null;

        _meetings?.Dispose();
        _meetings = null;
    }

    private async Task StartAsync()
    {
        try
        {
            var options = await Task.Run(IslandExtrasOptions.Load).ConfigureAwait(true);
            if (_stopped) return;

            _options = options;

            if (options.WatchDownloads)
            {
                _downloads = new DownloadWatcher(
                    options.ResolveFolder(),
                    TimeSpan.FromSeconds(options.SettleSeconds),
                    _dispatcher,
                    _post);
                _downloads.Start();
            }

            if (options.WatchDeviceBatteries)
            {
                _batteries = new DeviceBatteryWatcher(
                    options.DeviceBatteryThreshold,
                    TimeSpan.FromMinutes(options.BatteryPollMinutes),
                    options.WarnedDevices,
                    _dispatcher,
                    _post,
                    RememberWarned);
                _batteries.Start();

                Log.Write($"island: warning about device batteries at or below {_batteries.Threshold}%");
            }

            ApplyListeners(options);
        }
        catch (Exception ex)
        {
            // Detached from anything that would surface it. Without this, a failure
            // here is a task nobody awaits and nothing in the log at all.
            Log.Write($"island: extras failed to start: {ex}");
        }
    }

    /// <summary>
    /// Takes the settings file again, after the settings page has written to it.
    ///
    /// Notifications and meetings start, stop and change in place, because ticking a
    /// box about them is no reason to take the island down and put another up. The
    /// other two watchers are still built with the window.
    ///
    /// Before the first read there is nothing to do: that read will see the new file.
    /// </summary>
    internal async Task ReloadAsync()
    {
        if (_stopped || _options is null) return;

        try
        {
            var options = await Task.Run(IslandExtrasOptions.Load).ConfigureAwait(false);

            // An explicit hop, not the context this happened to be called with: the
            // timers and the notice belong to the dispatcher, and without a context to
            // come back to this would carry on from the thread pool.
            await _dispatcher.InvokeAsync(() =>
            {
                if (_stopped) return;

                _options = options;
                ApplyListeners(options);
            });
        }
        catch (Exception ex)
        {
            Log.Write($"island: extras failed to take new settings: {ex}");
        }
    }

    private void ApplyListeners(IslandExtrasOptions options)
    {
        if (!options.WatchNotifications)
        {
            _notifications?.Dispose();
            _notifications = null;
        }
        else if (_notifications is null)
        {
            _notifications = new NotificationWatcher(options, _dispatcher, _post);
            _notifications.Start();
        }
        else
        {
            _notifications.Use(options);
        }

        if (_meetings is not null && (!options.WatchMeetings || _meetings.CalendarFile != options.CalendarFile))
        {
            _meetings.Dispose();
            _meetings = null;
        }

        if (!options.WatchMeetings) return;

        if (_meetings is null)
        {
            _meetings = new MeetingWatcher(options, _dispatcher, _post, _use24Hour);
            _meetings.Start();
        }
        else
        {
            _meetings.Use(options);
        }
    }

    /// <summary>
    /// Writes the warned-device ledger back. Called only when it changes, which is a
    /// handful of times in the life of a battery.
    /// </summary>
    private void RememberWarned(IReadOnlyList<string> warned)
    {
        if (_options is null) return;

        _options.WarnedDevices = [.. warned];
        var options = _options;

        // Off the dispatcher: this is a file write, and nothing is waiting for it.
        _ = Task.Run(options.Save);
    }

    /// <summary>How long a notice stays up, read from the same file the watchers use.</summary>
    internal TimeSpan NoticeDuration =>
        TimeSpan.FromSeconds(_options?.NoticeSeconds ?? 8);
}
