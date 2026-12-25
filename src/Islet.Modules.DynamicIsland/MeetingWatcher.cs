// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Keeps the next day of meetings to hand, and wakes when one of them is due.
///
/// One timer, set each time for when there is next something to do. With nothing
/// coming up that is every five minutes, to look at the calendar again; a file that has
/// not changed costs one question about its date.
/// </summary>
internal sealed class MeetingWatcher : IDisposable
{
    private static readonly TimeSpan LookAgain = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WhileQuiet = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Ahead = TimeSpan.FromHours(24);

    private readonly ICalendarSource _source;
    private readonly Action<IslandNotice> _post;
    private readonly Func<bool> _quiet;
    private readonly Func<bool> _use24Hour;
    private readonly DispatcherTimer _timer;
    private readonly MeetingClock _clock;

    private IReadOnlyList<Meeting> _meetings = [];
    private DateTimeOffset _looked = DateTimeOffset.MinValue;
    private string _trouble = "";
    private bool _busy;
    private bool _stopped;

    internal MeetingWatcher(
        IslandExtrasOptions options,
        Dispatcher dispatcher,
        Action<IslandNotice> post,
        Func<bool> use24Hour,
        ICalendarSource? source = null,
        Func<bool>? quiet = null)
    {
        CalendarFile = options.CalendarFile;
        _source = source ?? Open(options.CalendarFile);
        _post = post;
        _use24Hour = use24Hour;
        _quiet = quiet ?? QuietMoment.IsNow;
        _clock = new MeetingClock(TimeSpan.FromMinutes(options.MeetingLeadMinutes));

        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _timer.Tick += (_, _) => _ = LookAsync();
    }

    /// <summary>The file this was opened on, so that choosing another is noticed. Empty for Windows' own.</summary>
    internal string CalendarFile { get; }

    private static ICalendarSource Open(string file) => file.Length > 0 ? new FileCalendar(file) : new WindowsCalendar();

    internal void Start()
    {
        Log.Write($"island: watching {(CalendarFile.Length > 0 ? "a calendar file" : "the Windows calendar")} for the next meeting");
        _ = LookAsync();
    }

    internal void Use(IslandExtrasOptions options)
    {
        _clock.Use(TimeSpan.FromMinutes(options.MeetingLeadMinutes));
        _ = LookAsync();
    }

    public void Dispose()
    {
        _stopped = true;
        _timer.Stop();
    }

    internal async Task LookAsync()
    {
        if (_stopped || _busy) return;

        _busy = true;
        _timer.Stop();

        try
        {
            var now = DateTimeOffset.Now;

            // Also when the clock has gone backwards, or the machine has slept: either
            // makes what is in hand the wrong day.
            if (now - _looked >= LookAgain || now < _looked)
            {
                await ReadAsync(now).ConfigureAwait(true);
                if (_stopped) return;

                now = DateTimeOffset.Now;
            }

            // Whether it is quiet matters only when there is something to say, which is
            // a few times a day.
            var waiting = _meetings.Any(m => m.Start > now && m.Start - now <= TimeSpan.FromHours(2));
            var quiet = waiting && _quiet();

            if (_clock.Say(_meetings, now, quiet, _use24Hour()) is { } notice) _post(notice);

            Sleep(now, quiet);
        }
        catch (Exception ex)
        {
            // Not the message: it could quote the calendar.
            Log.Write($"island: the next meeting could not be worked out ({ex.GetType().Name} 0x{ex.HResult:X8})");
            if (!_stopped) Sleep(DateTimeOffset.Now, quiet: false);
        }
        finally
        {
            _busy = false;
        }
    }

    private void Sleep(DateTimeOffset now, bool quiet)
    {
        var wait = quiet ? WhileQuiet : LookAgain;

        if (_clock.Next(_meetings, now) is { } due && due - now < wait) wait = due - now;

        // A little late rather than a little early, which would wake twice.
        _timer.Interval = wait + TimeSpan.FromMilliseconds(50);
        _timer.Start();
    }

    private async Task ReadAsync(DateTimeOffset now)
    {
        _looked = now;

        try
        {
            _meetings = await Task.Run(() => _source.BetweenAsync(now, now + Ahead)).ConfigureAwait(true);
            _trouble = "";
        }
        catch (Exception ex)
        {
            // What was read last time is kept. A file being replaced is gone for a
            // moment, and that is not a reason to miss a meeting.
            var trouble = ex.GetType().Name;
            if (trouble != _trouble) Log.Write($"island: the calendar could not be read ({trouble} 0x{ex.HResult:X8})");
            _trouble = trouble;
        }
    }

    /// <summary>
    /// What the settings page says when asked. Times and counts, not titles: it is one
    /// glance from anybody standing behind the person asking.
    /// </summary>
    internal static async Task<string> DescribeAsync(string file, bool use24Hour)
    {
        var now = DateTimeOffset.Now;

        try
        {
            var trouble = "";
            IReadOnlyList<Meeting> found;

            if (file.Length > 0)
            {
                var calendar = CalendarFileReader(file);
                if (!calendar.IsCalendar) return "That file is not a calendar. Islet needs an .ics file.";

                found = calendar.Between(now, now.AddDays(7));

                if (calendar.Unreadable > 0)
                    trouble += $" {Count(calendar.Unreadable, "event has", "events have")} a date or a repeat rule Islet cannot read.";
                if (calendar.UnknownZones > 0)
                    trouble += $" {Count(calendar.UnknownZones, "event names", "events name")} a time zone Windows does not know, and is read as local time.";
            }
            else
            {
                found = await new WindowsCalendar().BetweenAsync(now, now.AddDays(7)).ConfigureAwait(false);
            }

            if (found.Count == 0)
            {
                return file.Length > 0
                    ? "Nothing in that file starts in the next seven days." + trouble
                    : "The Windows calendar has nothing in the next seven days. Outlook and Google Calendar " +
                      "usually keep their events to themselves; for those, export an .ics file and choose it here.";
            }

            var next = found[0].Start.ToLocalTime();
            var when = next.ToString(use24Hour ? "dddd HH:mm" : "dddd h:mm tt", CultureInfo.CurrentCulture);
            return $"{Count(found.Count, "event", "events")} in the next seven days. The next is on {when}.{trouble}";
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return "The calendar file is not there any more.";
        }
        catch (UnauthorizedAccessException)
        {
            return file.Length > 0
                ? "Windows would not let Islet open that file."
                : "Windows did not open the calendar. It is allowed or refused in Settings, under Privacy & security, Calendar.";
        }
        catch (InvalidDataException)
        {
            return "That file is too large to be a calendar.";
        }
    }

    private static Shared.CalendarFile CalendarFileReader(string file) => Shared.CalendarFile.Load(file);

    private static string Count(int number, string one, string many) =>
        number.ToString(CultureInfo.CurrentCulture) + " " + (number == 1 ? one : many);
}
