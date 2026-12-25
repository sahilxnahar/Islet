// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.DynamicIsland.Tests;

/// <summary>
/// Checks for app notifications and the next meeting.
///
/// The notification centre is a list typed out here and the calendars are text. No
/// real notification is read, no real calendar is opened, and Do Not Disturb is a
/// variable.
/// </summary>
internal static partial class Checks
{
    private static void ListeningChecks()
    {
        SieveChecks();
        NoticeTextChecks();
        QuietChecks();
        NotificationWatcherChecks();
        RuleChecks();
        ZoneChecks();
        CalendarFileChecks();
        SeriesChecks();
        MeetingClockChecks();
        ListeningOptionsChecks();
    }

    // ------------------------------------------------------------------
    // Notifications.

    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static AppNotification From(string app, string title, int second = 0) =>
        new(app.ToLowerInvariant() + ".id", app, title, Noon.AddSeconds(second));

    private static void SieveChecks()
    {
        Section("Which notifications are new");

        var sieve = new NotificationSieve();
        Eq("what was already there is not news", 0, sieve.Fresh([1, 2, 3]).Count);
        Eq("nor is it the second time", 0, sieve.Fresh([1, 2, 3]).Count);
        Eq("one that arrives is", "4", string.Join(",", sieve.Fresh([1, 2, 3, 4])));
        Eq("once", 0, sieve.Fresh([1, 2, 3, 4]).Count);
        Eq("clearing them says nothing", 0, sieve.Fresh([]).Count);
        Eq("and the next one is still seen", "5", string.Join(",", sieve.Fresh([5])));

        sieve.Forget();
        Eq("after a quiet spell, what piled up is not replayed", 0, sieve.Fresh([5, 6, 7]).Count);
        Eq("and what comes next is news again", "8", string.Join(",", sieve.Fresh([5, 6, 7, 8])));
    }

    private static void NoticeTextChecks()
    {
        Section("What the island says about them");

        Eq("nothing new, nothing said", null, NotificationSieve.Say([], false, []));

        var one = NotificationSieve.Say([From("Slack", "Priya")], false, []);
        Eq("the app is the title", "Slack", one?.Title);
        Eq("the notification's title is the detail", "Priya", one?.Detail);
        Eq("and there is no file to open", null, one?.FilePath);

        var hidden = NotificationSieve.Say([From("Slack", "Priya")], true, []);
        Eq("app names only: still says which app", "Slack", hidden?.Title);
        Eq("and not a word of the rest", "New notification", hidden?.Detail);

        var burst = NotificationSieve.Say(
            [From("Mail", "Second", 2), From("Slack", "Newest", 9), From("Mail", "First", 1)], false, []);
        Eq("a burst shows the newest, whatever order they came in", "Slack", burst?.Title);
        Eq("and counts the others", "Newest (and 2 more)", burst?.Detail);

        Eq("a burst from one app, names only", "3 new notifications",
            NotificationSieve.Say([From("Mail", "a"), From("Mail", "b", 1), From("Mail", "c", 2)], true, [])?.Detail);
        Eq("a burst from several, names only", "New notification (and 1 more)",
            NotificationSieve.Say([From("Mail", "a"), From("Slack", "b", 1)], true, [])?.Detail);

        QuietApp[] leaveOut = [new("MAIL.ID", "Mail")];
        Eq("an app that is left out says nothing", null, NotificationSieve.Say([From("Mail", "x")], false, leaveOut));
        Eq("and is not in the count either", "Priya",
            NotificationSieve.Say([From("Slack", "Priya"), From("Mail", "x", 5)], false, leaveOut)?.Detail);
        Eq("Islet does not repeat itself", null, NotificationSieve.Say([From("Islet", "Battery low")], false, []));

        Eq("no title at all", "New notification", NotificationSieve.Say([From("Mail", "  ")], false, [])?.Detail);
        Eq("an app with no name", "An app",
            NotificationSieve.Say([new AppNotification("x", "", "Hi", Noon)], false, [])?.Title);

        Eq("lines are run together", "two lines", NotificationSieve.OneLine(" two\r\n\tlines "));
        Eq("a very long title is cut", 121, NotificationSieve.OneLine(new string('x', 500)).Length);
        Eq("and never through an emoji", new string('x', 119) + "…",
            NotificationSieve.OneLine(new string('x', 119) + "\U0001F600 and more"));
    }

    private static void QuietChecks()
    {
        Section("When to say nothing");

        True("locked, or a screen saver", QuietMoment.SaysBusy(1));
        True("a full-screen program", QuietMoment.SaysBusy(2));
        True("a full-screen game", QuietMoment.SaysBusy(3));
        True("a presentation", QuietMoment.SaysBusy(4));
        False("ordinary use", QuietMoment.SaysBusy(5));
        False("a Store app being open", QuietMoment.SaysBusy(7));
        False("Windows not answering", QuietMoment.SaysBusy(0));

        var screen = new ScreenRect(0, 0, 1920, 1080);
        const uint borderless = 0x94000000, maximised = 0x15CF0000;

        True("a borderless window over the whole screen", QuietMoment.IsFullScreen(screen, screen, borderless, "Game"));
        False("one that stops short of it",
            QuietMoment.IsFullScreen(new ScreenRect(0, 0, 1920, 1040), screen, borderless, "Game"));
        False("a maximised window, with the taskbar hidden",
            QuietMoment.IsFullScreen(new ScreenRect(-8, -8, 1928, 1088), screen, maximised, "Notepad"));
        False("the desktop", QuietMoment.IsFullScreen(screen, screen, borderless, "WorkerW"));
        True("on a second screen to the left",
            QuietMoment.IsFullScreen(new ScreenRect(-1920, 0, 0, 1080), new ScreenRect(-1920, 0, 0, 1080), borderless, "Game"));

        // Resolves every import and both interfaces for real. The answer is this
        // machine's business; that there is one is the check.
        var asked = Record(() => QuietMoment.IsNow());
        Eq("asking the real Windows does not throw", "", asked);
        Eq("nor does the older way of asking about Do Not Disturb", "", Record(() => QuietMoment.ModeChosen()));
        Eq("nor the documented one", "", Record(() => QuietMoment.ModeInForce()));
    }

    private static string Record(Action action)
    {
        try
        {
            action();
            return "";
        }
        catch (Exception ex)
        {
            return ex.GetType().Name;
        }
    }

    private sealed class FakeCentre : INotificationSource
    {
        internal readonly Dictionary<uint, AppNotification> Now = [];
        internal bool Allowed = true;
        internal bool Broken;
        internal int Looks, Reads;

        public bool IsAllowed() => Allowed;

        public Task<IReadOnlyList<uint>> IdsAsync()
        {
            Looks++;
            if (Broken) throw new InvalidOperationException("a private message");
            return Task.FromResult<IReadOnlyList<uint>>([.. Now.Keys]);
        }

        public AppNotification? Read(uint id)
        {
            Reads++;
            return Now[id];
        }
    }

    private static void NotificationWatcherChecks()
    {
        Section("Looking in the notification centre");

        var centre = new FakeCentre();
        var quiet = false;
        var opened = 0;
        var written = 0;

        // Moves whenever something is put in the notification centre, like the real one.
        DateTime? Stamp() => Noon.UtcDateTime.AddSeconds(centre.Now.Count + written);
        var said = new List<IslandNotice>();

        centre.Now[1] = From("Mail", "from this morning");

        using var watcher = new NotificationWatcher(
            new IslandExtrasOptions { WatchNotifications = true },
            Dispatcher.CurrentDispatcher,
            said.Add,
            () => { opened++; return centre; },
            () => quiet,
            Stamp);

        void Look() => watcher.LookAsync().GetAwaiter().GetResult();

        Look();
        Eq("the first look announces nothing", 0, said.Count);
        Eq("and reads nobody's messages", 0, centre.Reads);

        centre.Now[2] = From("Slack", "Priya");
        Look();
        Eq("the next one is shown", "Priya", said.Count == 1 ? said[0].Detail : "");
        Eq("having read that one and no other", 1, centre.Reads);

        // The file moves a moment before what was written can be read, so one look is
        // not enough. After that there is no reason for another.
        var looks = centre.Looks;
        for (var i = 0; i < 20; i++) Look();
        Eq("one more look, and then none until something changes", looks + 1, centre.Looks);

        written++;
        Look();
        centre.Now[20] = From("Slack", "slow to appear");
        written--;
        Look();
        Eq("one that could not be read at first is caught by the second look", "slow to appear", said[^1].Detail);
        said.RemoveAt(said.Count - 1);

        Look();
        looks = centre.Looks;
        quiet = true;
        centre.Now[3] = From("Slack", "during a film");
        Look();
        Look();
        Eq("while it is quiet nothing is shown", 1, said.Count);
        Eq("and Windows is not even asked", looks, centre.Looks);

        quiet = false;
        Look();
        Eq("nor is it shown afterwards", 1, said.Count);

        centre.Now[4] = From("Slack", "after it");
        Look();
        Eq("but the next one is", "after it", said[^1].Detail);

        watcher.Use(new IslandExtrasOptions { NotificationNameOnly = true });
        centre.Now[5] = From("Slack", "secret");
        Look();
        Eq("names only takes effect without starting again", "New notification", said[^1].Detail);

        centre.Allowed = false;
        centre.Now[6] = From("Slack", "x");
        looks = centre.Looks;
        Look();
        Eq("access taken back stops it", 3, said.Count);
        Eq("without another look", looks, centre.Looks);

        centre.Allowed = true;
        centre.Broken = true;
        looks = centre.Looks;
        Look();
        Eq("a source that fails is tried again soon", NotificationWatcher.Often, watcher.Interval);
        for (var i = 0; i < 9; i++) Look();
        Eq("every time, since what was missed is still there", looks + 10, centre.Looks);
        Eq("but one that goes on failing is left for five minutes", TimeSpan.FromMinutes(5), watcher.Interval);

        centre.Broken = false;
        watcher.Use(new IslandExtrasOptions());
        Look();
        centre.Now[7] = From("Slack", "back again");
        Look();
        Eq("and it carries on when Windows does", "back again", said[^1].Detail);
        Eq("at the usual pace", NotificationWatcher.Often, watcher.Interval);
        Eq("the source is opened once", 1, opened);

        var never = 0;
        using (var silent = new NotificationWatcher(
                   new IslandExtrasOptions(), Dispatcher.CurrentDispatcher, said.Add,
                   () => { never++; return centre; }, () => true, Stamp))
        {
            silent.LookAsync().GetAwaiter().GetResult();
        }

        Eq("started during a film, the projection is not loaded at all", 0, never);

        var blind = new FakeCentre();
        using (var watching = new NotificationWatcher(
                   new IslandExtrasOptions(), Dispatcher.CurrentDispatcher, said.Add,
                   () => blind, () => false, () => null))
        {
            for (var i = 0; i < 4; i++) watching.LookAsync().GetAwaiter().GetResult();
        }

        Eq("with no file to go by, it looks every time", 4, blind.Looks);
        Eq("asking the real file does not throw", "", Record(() => NotificationStamp.Read()));

        var log = Path.Combine(Log.Directory, "log.txt");
        var logged = System.IO.File.Exists(log) ? System.IO.File.ReadAllText(log) : "";
        True("the failure is in the log", logged.Contains("notifications could not be read", StringComparison.Ordinal));
        False("and what it was about is not", logged.Contains("private message", StringComparison.Ordinal));
        False("nor is any title",
            logged.Contains("Priya", StringComparison.Ordinal) || logged.Contains("secret", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------
    // Repeat rules. Most of these are the worked examples from RFC 5545.

    private static string Dates(string rule, DateTime start, int take, int years = 60)
    {
        var parsed = RecurrenceRule.TryParse(rule, start);
        return parsed is null
            ? "refused"
            : string.Join(" ", parsed.From(start, start.AddYears(years)).Take(take)
                .Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    private static void RuleChecks()
    {
        Section("Repeat rules");

        var tuesday = new DateTime(1997, 9, 2, 9, 0, 0);

        Eq("every day", "1997-09-02 1997-09-03 1997-09-04", Dates("FREQ=DAILY", tuesday, 3));
        Eq("a count includes the first", "1997-09-02 1997-09-03 1997-09-04", Dates("FREQ=DAILY;COUNT=3", tuesday, 9));
        Eq("every tenth day", "1997-09-02 1997-09-12 1997-09-22", Dates("FREQ=DAILY;INTERVAL=10;COUNT=3", tuesday, 9));
        Eq("weekdays, written as a daily rule", "1997-09-04 1997-09-05 1997-09-08",
            Dates("FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR", new DateTime(1997, 9, 4), 3));
        Eq("Tuesdays and Thursdays", "1997-09-02 1997-09-04 1997-09-09 1997-09-11",
            Dates("FREQ=WEEKLY;BYDAY=TU,TH", tuesday, 4));
        Eq("every other week, three days of it",
            "1997-09-01 1997-09-03 1997-09-05 1997-09-15 1997-09-17",
            Dates("FREQ=WEEKLY;INTERVAL=2;WKST=SU;BYDAY=MO,WE,FR", new DateTime(1997, 9, 1), 5));

        // The pair the standard gives to show why the first day of the week matters.
        var august = new DateTime(1997, 8, 5, 9, 0, 0);
        Eq("weeks that start on Monday", "1997-08-05 1997-08-10 1997-08-19 1997-08-24",
            Dates("FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=MO", august, 9));
        Eq("weeks that start on Sunday", "1997-08-05 1997-08-17 1997-08-19 1997-08-31",
            Dates("FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=SU", august, 9));

        Eq("the first Friday", "1997-09-05 1997-10-03 1997-11-07",
            Dates("FREQ=MONTHLY;BYDAY=1FR", new DateTime(1997, 9, 5), 3));
        Eq("the last Friday but one", "1997-09-22 1997-10-20 1997-11-17",
            Dates("FREQ=MONTHLY;BYDAY=-2MO", new DateTime(1997, 9, 22), 3));
        Eq("the last day of the month", "2027-01-31 2027-02-28 2027-03-31",
            Dates("FREQ=MONTHLY;BYMONTHDAY=-1", new DateTime(2027, 1, 31), 3));
        Eq("the 31st, in months that have one", "2027-01-31 2027-03-31 2027-05-31",
            Dates("FREQ=MONTHLY", new DateTime(2027, 1, 31), 3));
        Eq("Friday the 13th", "1998-02-13 1998-03-13 1998-11-13 1999-08-13",
            Dates("FREQ=MONTHLY;BYDAY=FR;BYMONTHDAY=13", new DateTime(1998, 2, 13), 4));
        Eq("the last working day", "1997-09-30 1997-10-31 1997-11-28",
            Dates("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1", new DateTime(1997, 9, 30), 3));
        Eq("the third of three weekdays", "1997-09-04 1997-10-07 1997-11-06",
            Dates("FREQ=MONTHLY;COUNT=3;BYDAY=TU,WE,TH;BYSETPOS=3", new DateTime(1997, 9, 4), 9));

        Eq("a birthday on the 29th of February", "2024-02-29 2028-02-29 2032-02-29",
            Dates("FREQ=YEARLY", new DateTime(2024, 2, 29), 3));
        Eq("June and July", "1997-06-10 1997-07-10 1998-06-10",
            Dates("FREQ=YEARLY;BYMONTH=6,7", new DateTime(1997, 6, 10), 3));
        Eq("the twentieth Monday of the year", "1997-05-19 1998-05-18 1999-05-17",
            Dates("FREQ=YEARLY;BYDAY=20MO", new DateTime(1997, 5, 19), 3));
        Eq("election day", "1996-11-05 2000-11-07 2004-11-02",
            Dates("FREQ=YEARLY;INTERVAL=4;BYMONTH=11;BYDAY=TU;BYMONTHDAY=2,3,4,5,6,7,8", new DateTime(1996, 11, 5), 3));

        Eq("a rule that never happens ends", "2027-01-30", Dates("FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=30", new DateTime(2027, 1, 30), 9));
        Eq("a rule that began long ago reaches today", "2026-12-24",
            RecurrenceRule.TryParse("FREQ=DAILY", DateTime.MinValue.AddYears(1900))!
                .From(DateTime.MinValue.AddYears(1900), new DateTime(2026, 12, 24)).Last()
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        Eq("hourly is refused", "refused", Dates("FREQ=HOURLY", tuesday, 3));
        Eq("so are week numbers", "refused", Dates("FREQ=YEARLY;BYWEEKNO=20", tuesday, 3));
        Eq("and the second Tuesday of a week", "refused", Dates("FREQ=WEEKLY;BYDAY=2TU", tuesday, 3));
        Eq("and an interval of nought, which would never end", "refused", Dates("FREQ=DAILY;INTERVAL=0", tuesday, 3));
        Eq("and nonsense", "refused", Dates("every so often", tuesday, 3));
        Eq("the start time spelt out again is fine", "1997-09-02 1997-09-03",
            Dates("FREQ=DAILY;BYHOUR=9;BYMINUTE=0", tuesday, 2));
        Eq("a different one is not", "refused", Dates("FREQ=DAILY;BYHOUR=9,17", tuesday, 2));
    }

    // ------------------------------------------------------------------

    private static string Utc(DateTimeOffset? when) =>
        when?.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "none";

    private static void ZoneChecks()
    {
        Section("Time zones");

        var summer = new DateTime(2026, 7, 1, 9, 0, 0);
        var winter = new DateTime(2026, 12, 1, 9, 0, 0);

        foreach (var name in new[]
                 {
                     "America/New_York", "Eastern Standard Time", "/mozilla.org/20050126_1/America/New_York",
                     TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time").DisplayName,
                 })
        {
            Eq($"'{name}' in summer", "2026-07-01 13:00", Utc(CalendarZone.Named(name)?.At(summer)));
            Eq("  and in winter", "2026-12-01 14:00", Utc(CalendarZone.Named(name)?.At(winter)));
        }

        Eq("half-hour zones", "2026-12-01 03:30", Utc(CalendarZone.Named("Asia/Kolkata")?.At(winter)));
        Eq("a zone nobody has", null, CalendarZone.Named("Somewhere/Else"));

        var newYork = CalendarZone.Named("America/New_York")!;
        Eq("an hour the clocks skip is read as before the change", "2026-03-08 07:30",
            Utc(newYork.At(new DateTime(2026, 3, 8, 2, 30, 0))));
        Eq("an hour they repeat is the first of the two", "2026-11-01 05:30",
            Utc(newYork.At(new DateTime(2026, 11, 1, 1, 30, 0))));

        // The same zone, from its description alone. It has to agree with Windows
        // everywhere, including inside both changes.
        var described = new DescribedZone(
        [
            new ZoneChange(new DateTime(1601, 1, 1, 2, 0, 0), TimeSpan.FromHours(-4), TimeSpan.FromHours(-5),
                RecurrenceRule.TryParse("FREQ=YEARLY;BYDAY=1SU;BYMONTH=11", new DateTime(1601, 1, 1, 2, 0, 0))),
            new ZoneChange(new DateTime(1601, 1, 1, 2, 0, 0), TimeSpan.FromHours(-5), TimeSpan.FromHours(-4),
                RecurrenceRule.TryParse("FREQ=YEARLY;BYDAY=2SU;BYMONTH=3", new DateTime(1601, 1, 1, 2, 0, 0))),
        ], new DateTime(2029, 1, 1));

        var different = 0;
        for (var t = new DateTime(2026, 1, 1); t.Year < 2028; t = t.AddMinutes(30))
        {
            if (described.At(t) != newYork.At(t)) different++;
        }

        Eq("a zone described in a file agrees with Windows, every half hour for two years", 0, different);

        Eq("offsets", TimeSpan.FromMinutes(330), CalendarFile.ParseOffset("+0530"));
        Eq("behind", TimeSpan.FromMinutes(-210), CalendarFile.ParseOffset("-0330"));
        Eq("with seconds, from another century", new TimeSpan(-4, -56, 0), CalendarFile.ParseOffset("-045602"));
        Eq("nonsense", null, CalendarFile.ParseOffset("0530"));
    }

    private static readonly DateTime Today = new(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);

    private static CalendarFile Calendar(params string[] body) =>
        CalendarFile.Read(new StringReader(string.Join("\r\n", ["BEGIN:VCALENDAR", .. body, "END:VCALENDAR"])), Today);

    private static string[] Event(params string[] body) => ["BEGIN:VEVENT", .. body, "END:VEVENT"];

    /// <summary>Everything that starts within so many days of the 24th.</summary>
    private static string Listed(CalendarFile file, int days = 7) =>
        string.Join(" | ", file.Between(new DateTimeOffset(Today), new DateTimeOffset(Today.AddDays(days)))
            .Select(m => $"{m.Start.UtcDateTime.ToString("dd HH:mm", CultureInfo.InvariantCulture)} {m.Title}".Trim()));

    private static void CalendarFileChecks()
    {
        Section("Calendar files");

        Eq("one event", "24 15:00 Review", Listed(Calendar(Event("DTSTART:20261224T150000Z", "SUMMARY:Review"))));
        Eq("in a zone", "24 14:00 Call",
            Listed(Calendar(Event("DTSTART;TZID=America/New_York:20261224T090000", "SUMMARY:Call"))));
        Eq("in a zone with a colon in its name", "24 14:00 Call",
            Listed(Calendar(Event("DTSTART;TZID=\"(UTC-05:00) Eastern Time (US & Canada)\":20261224T090000", "SUMMARY:Call"))));

        var local = new DateTimeOffset(new DateTime(2026, 12, 25, 9, 0, 0)).UtcDateTime;
        Eq("with no zone it is local time",
            local.ToString("dd HH:mm", CultureInfo.InvariantCulture) + " Here",
            Listed(Calendar(Event("DTSTART:20261225T090000", "SUMMARY:Here"))));

        Eq("a folded line", "24 15:00 Quarterly planning",
            Listed(Calendar(Event("DTSTART:20261224T150000Z", "SUMMARY:Quarterly pl", " anning"))));
        Eq("escaped characters", "24 15:00 Tea, cake; and \\ more",
            Listed(Calendar(Event("DTSTART:20261224T150000Z", @"SUMMARY:Tea\, cake\; and\n\\ more"))));
        Eq("a colon in the title", "24 15:00 1:1 with Sam",
            Listed(Calendar(Event("DTSTART:20261224T150000Z", "SUMMARY:1:1 with Sam"))));
        Eq("the place", "Room 4",
            Calendar(Event("DTSTART:20261224T150000Z", "LOCATION:Room 4"))
                .Between(new DateTimeOffset(Today), new DateTimeOffset(Today.AddDays(1)))[0].Place);
        Eq("an alarm's words are not the event's", "24 15:00 Real",
            Listed(Calendar(Event("DTSTART:20261224T150000Z", "SUMMARY:Real",
                "BEGIN:VALARM", "SUMMARY:Alarm", "DTSTART:20261225T000000Z", "END:VALARM"))));

        Eq("all-day events are left out", "", Listed(Calendar(Event("DTSTART;VALUE=DATE:20261225", "SUMMARY:Christmas"))));
        Eq("so are cancelled ones", "",
            Listed(Calendar(Event("DTSTART:20261224T150000Z", "SUMMARY:Off", "STATUS:CANCELLED"))));
        Eq("and what is over", "", Listed(Calendar(Event("DTSTART:20261201T150000Z", "SUMMARY:Past"))));
        Eq("the same event exported twice is one", "24 15:00 Twice",
            Listed(Calendar([.. Event("UID:1", "DTSTART:20261224T150000Z", "SUMMARY:Twice"),
                             .. Event("UID:2", "DTSTART:20261224T150000Z", "SUMMARY:Twice")])));

        // The zone's own dates: Windows has no "Head Office", so only the file can say.
        string[] headOffice =
        [
            "BEGIN:VTIMEZONE", "TZID:Head Office",
            "BEGIN:STANDARD", "DTSTART:16010101T030000", "TZOFFSETFROM:+0200", "TZOFFSETTO:+0100",
            "RRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=10", "END:STANDARD",
            "BEGIN:DAYLIGHT", "DTSTART:16010101T020000", "TZOFFSETFROM:+0100", "TZOFFSETTO:+0200",
            "RRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=3", "END:DAYLIGHT",
            "END:VTIMEZONE",
        ];
        var office = Calendar([.. headOffice, .. Event("DTSTART;TZID=Head Office:20261224T090000", "SUMMARY:HQ")]);
        Eq("a zone only the file knows", "24 08:00 HQ", Listed(office));
        Eq("is not reported as unknown", 0, office.UnknownZones);

        var lost = Calendar(Event("DTSTART;TZID=Nowhere:20261225T090000", "SUMMARY:Lost"));
        Eq("a zone nobody knows is reported", 1, lost.UnknownZones);
        Eq("and read as local time", local.ToString("dd HH:mm", CultureInfo.InvariantCulture) + " Lost", Listed(lost));

        var hourly = Calendar(Event("DTSTART:20261224T150000Z", "SUMMARY:Odd", "RRULE:FREQ=HOURLY"));
        Eq("a rule it cannot read is reported", 1, hourly.Unreadable);
        Eq("and the date the file states still counts", "24 15:00 Odd", Listed(hourly));

        False("a file that is something else", CalendarFile.Read(new StringReader("<html>\n"), Today).IsCalendar);
        Eq("and an event with no end does not break it", "",
            Listed(CalendarFile.Read(new StringReader("BEGIN:VCALENDAR\nBEGIN:VEVENT\nDTSTART:20261224T150000Z"), Today)));

        var path = Path.Combine(Log.Directory, "check.ics");
        Directory.CreateDirectory(Log.Directory);
        string[] first = ["BEGIN:VCALENDAR", .. Event("DTSTART:20991224T150000Z", "SUMMARY:One"), "END:VCALENDAR"];
        System.IO.File.WriteAllLines(path, first);

        var source = new FileCalendar(path);
        var then = new DateTimeOffset(2099, 12, 24, 0, 0, 0, TimeSpan.Zero);
        string Titles() => string.Join(",", source.BetweenAsync(then, then.AddDays(2)).GetAwaiter().GetResult().Select(m => m.Title));

        Eq("from a real file", "One", Titles());

        System.IO.File.WriteAllLines(path,
            [.. first[..^1], .. Event("DTSTART:20991225T150000Z", "SUMMARY:Two"), "END:VCALENDAR"]);
        Eq("which is read again when it changes", "One,Two", Titles());

        System.IO.File.Delete(path);
        Eq("and is missed when it goes", "FileNotFoundException", Record(() => Titles()));
        Eq("which the settings page says in words", "The calendar file is not there any more.",
            MeetingWatcher.DescribeAsync(path, true).GetAwaiter().GetResult());
    }

    private static void SeriesChecks()
    {
        Section("Repeating events");

        string[] standup =
            ["UID:standup", "SUMMARY:Standup", "DTSTART;TZID=America/New_York:20260105T090000", "RRULE:FREQ=DAILY"];

        Eq("a daily one, begun in January", "24 14:00 Standup | 25 14:00 Standup | 26 14:00 Standup",
            Listed(Calendar(Event(standup)), 3));

        Eq("with a day taken out", "24 14:00 Standup | 26 14:00 Standup",
            Listed(Calendar(Event([.. standup, "EXDATE;TZID=America/New_York:20261225T090000"])), 3));
        Eq("taken out in another zone", "24 14:00 Standup | 26 14:00 Standup",
            Listed(Calendar(Event([.. standup, "EXDATE:20261225T140000Z"])), 3));
        Eq("taken out by date alone", "24 14:00 Standup | 26 14:00 Standup",
            Listed(Calendar(Event([.. standup, "EXDATE;VALUE=DATE:20261225"])), 3));
        Eq("with an extra one", "24 14:00 Standup | 24 20:00 Standup",
            Listed(Calendar(Event([.. standup, "RDATE:20261224T200000Z"])), 1));

        string[] moved = Event("UID:standup", "SUMMARY:Standup, late", "RECURRENCE-ID;TZID=America/New_York:20261225T090000",
            "DTSTART;TZID=America/New_York:20261225T113000");
        Eq("one of them moved", "24 14:00 Standup | 25 16:30 Standup, late | 26 14:00 Standup",
            Listed(Calendar([.. Event(standup), .. moved]), 3));
        Eq("whichever comes first in the file", "24 14:00 Standup | 25 16:30 Standup, late | 26 14:00 Standup",
            Listed(Calendar([.. moved, .. Event(standup)]), 3));
        Eq("one of them cancelled", "24 14:00 Standup | 26 14:00 Standup",
            Listed(Calendar([.. Event(standup), .. Event("UID:standup", "STATUS:CANCELLED",
                "RECURRENCE-ID:20261225T140000Z", "DTSTART:20261225T140000Z")]), 3));
        Eq("one of them moved into the past", "24 14:00 Standup | 26 14:00 Standup",
            Listed(Calendar([.. Event(standup), .. Event("UID:standup",
                "RECURRENCE-ID:20261225T140000Z", "DTSTART:20261201T140000Z")]), 3));
        Eq("another series with the same times is left alone",
            "24 14:00 Standup | 25 14:00 Other | 25 14:00 Standup",
            Listed(Calendar([.. Event(standup), .. Event("UID:other", "SUMMARY:Other",
                "RECURRENCE-ID:20261225T140000Z", "DTSTART:20261225T140000Z")]), 2));

        Eq("until a moment, which is included", "24 14:00 S | 25 14:00 S",
            Listed(Calendar(Event("SUMMARY:S", "DTSTART;TZID=America/New_York:20261201T090000",
                "RRULE:FREQ=DAILY;UNTIL=20261225T140000Z"))));
        Eq("until a moment in UTC that is earlier than it looks", "24 14:00 S",
            Listed(Calendar(Event("SUMMARY:S", "DTSTART;TZID=America/New_York:20261201T090000",
                "RRULE:FREQ=DAILY;UNTIL=20261225T100000Z"))));
        Eq("until a date, which is all of it", "24 14:00 S | 25 14:00 S",
            Listed(Calendar(Event("SUMMARY:S", "DTSTART;TZID=America/New_York:20261201T090000",
                "RRULE:FREQ=DAILY;UNTIL=20261225"))));
        Eq("a series that is over", "",
            Listed(Calendar(Event("SUMMARY:S", "DTSTART:20261201T090000Z", "RRULE:FREQ=DAILY;COUNT=5"))));

        // Nine o'clock stays nine o'clock, which in UTC is a different hour either side
        // of the change.
        var across = CalendarFile.Read(new StringReader(string.Join("\n",
            ["BEGIN:VCALENDAR", .. Event("SUMMARY:S", "DTSTART;TZID=Europe/London:20260323T090000", "RRULE:FREQ=WEEKLY"), "END:VCALENDAR"])),
            new DateTime(2026, 3, 20, 0, 0, 0, DateTimeKind.Utc));
        Eq("a weekly one keeps its hour when the clocks change", "2026-03-23 09:00, 2026-03-30 08:00",
            string.Join(", ", across.Between(new DateTimeOffset(2026, 3, 22, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero)).Select(m => Utc(m.Start))));
    }

    // ------------------------------------------------------------------

    private static void MeetingClockChecks()
    {
        Section("When to mention a meeting");

        var start = Noon.AddHours(1);
        Meeting[] one = [new(start, "Standup", "Room 4")];
        var clock = new MeetingClock(TimeSpan.FromMinutes(10));

        IslandNotice? Say(MeetingClock c, IReadOnlyList<Meeting> m, TimeSpan before, bool quiet = false) =>
            c.Say(m, start - before, quiet, use24Hour: true);

        var at = start.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

        Eq("an hour before, nothing", null, Say(clock, one, TimeSpan.FromHours(1)));
        Eq("and it next matters ten minutes before", start.AddMinutes(-10), clock.Next(one, Noon));

        var ahead = Say(clock, one, TimeSpan.FromMinutes(10));
        Eq("ten minutes before, its name", "Standup", ahead?.Title);
        Eq("and when and where", $"In 10 minutes, at {at} · Room 4", ahead?.Detail);
        Eq("said once", null, Say(clock, one, TimeSpan.FromMinutes(9)));
        Eq("then it matters a minute before", start.AddMinutes(-1), clock.Next(one, start.AddMinutes(-9)));

        var last = Say(clock, one, TimeSpan.FromSeconds(60));
        Eq("in the last minute it counts down", start, last?.CountsDownTo);
        Eq("also once", null, Say(clock, one, TimeSpan.FromSeconds(30)));
        Eq("nothing once it has begun", null, Say(clock, one, TimeSpan.FromSeconds(-1)));
        Eq("and nothing left to wake for", null, clock.Next(one, start));

        var film = new MeetingClock(TimeSpan.FromMinutes(10));
        Eq("in quiet, nothing", null, Say(film, one, TimeSpan.FromMinutes(10), quiet: true));
        Eq("but it is said when the quiet ends in time", $"In 4 minutes, at {at} · Room 4",
            Say(film, one, TimeSpan.FromMinutes(4))?.Detail);

        Eq("starting up with seconds to go is the countdown, not both", start,
            Say(new MeetingClock(TimeSpan.FromMinutes(10)), one, TimeSpan.FromSeconds(20))?.CountsDownTo);

        Meeting[] two = [new(start, "A", ""), new(start, "B", "")];
        var together = new MeetingClock(TimeSpan.FromMinutes(10));
        Eq("two at once are one notice", "A (and 1 more)", Say(together, two, TimeSpan.FromMinutes(5))?.Title);
        Eq("and not a second", null, Say(together, two, TimeSpan.FromMinutes(5)));

        Meeting[] after = [new(start, "A", ""), new(start.AddMinutes(5), "B", "")];
        var backToBack = new MeetingClock(TimeSpan.FromMinutes(10));
        Eq("back to back: the first", "A", Say(backToBack, after, TimeSpan.FromMinutes(10))?.Title);
        Eq("then the second in its turn", "B", Say(backToBack, after, TimeSpan.FromMinutes(5))?.Title);
        Eq("then the first one's countdown", start, Say(backToBack, after, TimeSpan.FromMinutes(1))?.CountsDownTo);

        Eq("with no title", "A calendar event",
            Say(new MeetingClock(TimeSpan.FromMinutes(10)), [new(start, "", "")], TimeSpan.FromMinutes(5))?.Title);

        Eq("the countdown", "Starts in 0:45", MeetingClock.CountdownText(TimeSpan.FromSeconds(44.2)));
        Eq("does not show nought early", "Starts in 0:01", MeetingClock.CountdownText(TimeSpan.FromMilliseconds(5)));
        Eq("and in words", "Starts in 45 seconds", MeetingClock.CountdownWords(TimeSpan.FromSeconds(44.2)));
    }

    private static void ListeningOptionsChecks()
    {
        Section("Their settings");

        var fresh = new IslandExtrasOptions();
        False("notifications are off until asked for", fresh.WatchNotifications);
        False("so are meetings", fresh.WatchMeetings);
        Eq("ten minutes ahead", 10, fresh.MeetingLeadMinutes);

        // Written with the module's own Save, into the throwaway folder every checks
        // program is given.
        True("this is not the real settings folder",
            Log.Directory.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase));

        fresh.WatchNotifications = true;
        fresh.NotificationNameOnly = true;
        fresh.NotificationLeaveOut = [new QuietApp("a.id", "A")];
        fresh.CalendarFile = @"C:\cal\work.ics";
        fresh.MeetingLeadMinutes = 15;
        fresh.Save();

        var read = IslandExtrasOptions.Load();
        True("it comes back", read is { WatchNotifications: true, NotificationNameOnly: true, MeetingLeadMinutes: 15 });
        Eq("with the app that was left out", new QuietApp("a.id", "A"), read.NotificationLeaveOut.FirstOrDefault());
        Eq("and the calendar", @"C:\cal\work.ics", read.CalendarFile);

        System.IO.File.WriteAllText(IslandExtrasOptions.FilePath,
            """{ "MeetingLeadMinutes": 0, "NotificationLeaveOut": [null, { "Id": "", "Name": "x" }], "CalendarFile": null }""");
        read = IslandExtrasOptions.Load();
        Eq("an edited file cannot ask for no warning at all", 1, read.MeetingLeadMinutes);
        Eq("or leave out an app with no id", 0, read.NotificationLeaveOut.Count);
        Eq("or lose the calendar setting", "", read.CalendarFile);

        System.IO.File.WriteAllText(IslandExtrasOptions.FilePath, """{ "WatchDownloads": true }""");
        read = IslandExtrasOptions.Load();
        True("a file from before these existed still loads", read.WatchDownloads);
        False("with both of them off", read.WatchNotifications || read.WatchMeetings);

        System.IO.File.Delete(IslandExtrasOptions.FilePath);
    }
}
