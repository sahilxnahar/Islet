// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Threading;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// When the background update check runs, and how rarely.
///
/// <para>
/// Five rules, each of them a promise the rest of the app already makes:
/// </para>
/// <list type="bullet">
///   <item>Nothing happens unless <see cref="Settings.CheckForUpdates"/> is on, and it
///   is off until the user turns it on. An app that claims no telemetry does not
///   contact a server on its own the first time it runs.</item>
///   <item>Nothing happens for the first two minutes. Islet starts at login, and login
///   is the one moment a machine is busiest; a network call there is felt.</item>
///   <item>Nothing happens more than once a day, counted across restarts. A laptop
///   opened and closed six times a day should ask GitHub once, not six times.</item>
///   <item>Nothing happens on a metered connection, where it can be told. The check is
///   a few kilobytes, but it is a few kilobytes nobody asked for.</item>
///   <item>Nothing is downloaded. The background check finds out that a release exists
///   and says so; every byte after that follows a button press.</item>
/// </list>
/// <para>
/// The loop wakes hourly so that switching the setting on takes effect without a
/// restart; the daily interval is enforced inside the check rather than by the sleep.
/// </para>
/// </summary>
internal sealed class UpdateScheduler : IDisposable
{
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    private static readonly TimeSpan Wake = TimeSpan.FromHours(1);

    private readonly Settings _settings;
    private readonly UpdateController _updates;
    private readonly Action<UpdateInfo> _found;
    private readonly CancellationTokenSource _stopping = new();

    public UpdateScheduler(Settings settings, UpdateController updates, Action<UpdateInfo> found)
    {
        _settings = settings;
        _updates = updates;
        _found = found;
    }

    public void Start() => _ = RunAsync(_stopping.Token);

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(FirstDelay, cancellationToken).ConfigureAwait(true);

            while (!cancellationToken.IsCancellationRequested)
            {
                await CheckOnceAsync(cancellationToken).ConfigureAwait(true);
                await Task.Delay(Wake, cancellationToken).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // Islet is closing. Nothing to report.
        }
        catch (Exception ex)
        {
            Log.Write($"The update scheduler stopped: {ex.Message}");
        }
    }

    private async Task CheckOnceAsync(CancellationToken cancellationToken)
    {
        if (!_settings.CheckForUpdates) return;
        if (_updates.Busy || _updates.State == UpdateState.Ready) return;

        var last = _settings.LastUpdateCheckUtc;
        var now = DateTime.UtcNow;

        // A clock that has gone backwards — a laptop that woke up in another time
        // zone, a machine whose time was wrong until NTP fixed it — would otherwise
        // park a "last checked" stamp in the future and stop checking for good.
        if (last is { } stamp && stamp <= now && now - stamp < Interval) return;

        if (MeteredConnection.IsMetered())
        {
            // Not stamped as checked: the moment the machine is back on a connection
            // somebody is not paying by the megabyte for, the next wake-up tries again.
            Log.Write("Skipping the update check: this connection is metered.");
            return;
        }

        _settings.LastUpdateCheckUtc = now;
        _settings.Save();

        await _updates.CheckAsync(userAsked: false, cancellationToken).ConfigureAwait(true);

        if (_updates is { State: UpdateState.Available, Found: { } update }) _found(update);
    }

    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }
}
