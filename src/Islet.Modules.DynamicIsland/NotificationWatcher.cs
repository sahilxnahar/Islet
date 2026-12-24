// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Looks in the notification centre now and then, and says what is new.
///
/// Polling, because Windows leaves nothing else: the change event is refused to a
/// program that is not packaged. But what is polled is <see cref="NotificationStamp"/>,
/// the time of a file, and the notification centre itself is only read when that has
/// moved and there is nothing to say it should stay quiet.
/// </summary>
internal sealed class NotificationWatcher : IDisposable
{
    internal static readonly TimeSpan Often = TimeSpan.FromSeconds(2);

    /// <summary>Where there is no file to ask about, and every look is a dear one.</summary>
    internal static readonly TimeSpan Seldom = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A look regardless, in case a Windows to come keeps the file and stops using it.
    /// </summary>
    private static readonly TimeSpan Anyway = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Looks that may fail in a row before this slows right down. Windows restarts the
    /// service behind it now and then, which is a few.
    /// </summary>
    private const int Patience = 5;

    private readonly Func<INotificationSource> _open;
    private readonly Func<bool> _quiet;
    private readonly Func<DateTime?> _stamp;
    private readonly Action<IslandNotice> _post;
    private readonly NotificationSieve _sieve = new();
    private readonly DispatcherTimer _timer;

    private INotificationSource? _source;
    private IslandExtrasOptions _options;
    private DateTime? _seenStamp;
    private DateTime _lookedAt;
    private bool _lookAgain;
    private int _failures;
    private bool _looking;
    private bool _stopped;

    internal NotificationWatcher(
        IslandExtrasOptions options,
        Dispatcher dispatcher,
        Action<IslandNotice> post,
        Func<INotificationSource>? open = null,
        Func<bool>? quiet = null,
        Func<DateTime?>? stamp = null)
    {
        _options = options;
        _post = post;
        _open = open ?? (static () => new WindowsNotifications());
        _quiet = quiet ?? QuietMoment.IsNow;
        _stamp = stamp ?? NotificationStamp.Read;

        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = Often };
        _timer.Tick += (_, _) => _ = LookAsync();
    }

    internal void Start()
    {
        _timer.Start();
        _ = LookAsync();
        Log.Write("island: showing notifications from other apps");
    }

    /// <summary>Takes new settings without starting again, so nothing is missed in between.</summary>
    internal void Use(IslandExtrasOptions options) => _options = options;

    public void Dispose()
    {
        _stopped = true;
        _timer.Stop();
    }

    /// <summary>How long until the next look.</summary>
    internal TimeSpan Interval => _timer.Interval;

    /// <summary>One look. Internal so that the checks can take one without waiting for a timer.</summary>
    internal async Task LookAsync()
    {
        if (_stopped || _looking) return;

        _looking = true;
        try
        {
            // On the pool: the first look loads the projection, and every one of them is
            // a round trip to another process.
            var notice = await Task.Run(NextAsync).ConfigureAwait(true);
            if (_stopped) return;

            _failures = 0;
            if (notice is not null) _post(notice);

            _timer.Interval = _seenStamp is null ? Seldom : Often;
        }
        catch (Exception ex)
        {
            // The type and the code, never the message: this path handles other
            // people's words and the log is a file somebody may attach to an issue.
            if (++_failures == 1) Log.Write($"island: notifications could not be read ({ex.GetType().Name} 0x{ex.HResult:X8})");

            // Whatever was missed is still there to be read.
            _lookAgain = true;
            _timer.Interval = _failures < Patience ? Often : Anyway;
        }
        finally
        {
            _looking = false;
        }
    }

    /// <summary>
    /// Whether the notification centre can have anything new in it.
    ///
    /// The file's time moves a few hundredths of a second before what was written can
    /// be read back, so a look can come between the two and find nothing. Every change
    /// is therefore looked at twice, the second time on the next tick.
    /// </summary>
    private bool WorthLooking()
    {
        var stamp = _stamp();
        var moved = stamp is null || stamp != _seenStamp;
        _seenStamp = stamp;

        var look = moved || _lookAgain || !_sieve.HasBaseline || DateTime.UtcNow - _lookedAt > Anyway;
        _lookAgain = moved;
        return look;
    }

    private async Task<IslandNotice?> NextAsync()
    {
        if (!WorthLooking()) return null;

        if (_quiet())
        {
            // Without a baseline the next tick is worth looking at whatever the file
            // says, so a new one is taken as soon as the quiet is over.
            _sieve.Forget();
            return null;
        }

        _source ??= _open();

        // Allowed when the switch was turned on, and taken back since in Windows'
        // settings. Asking again from here would be a prompt out of nowhere.
        if (!_source.IsAllowed())
        {
            _sieve.Forget();
            return null;
        }

        _lookedAt = DateTime.UtcNow;

        var options = _options;
        var fresh = _sieve.Fresh(await _source.IdsAsync().ConfigureAwait(false));
        var notice = fresh.Count == 0
            ? null
            : NotificationSieve.Say(
                fresh.Select(_source.Read).OfType<AppNotification>(),
                options.NotificationNameOnly,
                options.NotificationLeaveOut);

        (_source as WindowsNotifications)?.Release();
        return notice;
    }
}
