// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Timers.Tests;

namespace Islet.Modules.Planner.Tests;

internal static partial class Checks
{
    private const string Ics = """
        BEGIN:VCALENDAR
        VERSION:2.0
        BEGIN:VEVENT
        UID:1
        DTSTART:20260703T130000Z
        SUMMARY:Dentist
        LOCATION:High Street
        END:VEVENT
        BEGIN:VEVENT
        UID:2
        DTSTART;TZID=India Standard Time:20260106T090000
        RRULE:FREQ=WEEKLY;BYDAY=TU
        SUMMARY:Call with Pune
        END:VEVENT
        BEGIN:VEVENT
        UID:3
        DTSTART;VALUE=DATE:20260710
        SUMMARY:Holiday
        END:VEVENT
        BEGIN:VEVENT
        UID:4
        DTSTART:nonsense
        SUMMARY:Broken
        END:VEVENT
        BEGIN:VEVENT
        UID:5
        DTSTART:20260731T233000Z
        SUMMARY:Late show
        END:VEVENT
        END:VCALENDAR
        """;

    private static string Calendar(string name, string text)
    {
        var path = Path.Combine(Log.Directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Whole(string name, string from, string to, params string[] events)
    {
        var body = string.Join("\n", events.Select((e, n) => $"BEGIN:VEVENT\n{(e.Contains("UID:", StringComparison.Ordinal) ? "" : $"UID:w{n}\n")}{e.Replace(' ', '\n')}\nEND:VEVENT"));
        var path = Calendar(name, $"BEGIN:VCALENDAR\n{body}\nEND:VCALENDAR\n");
        static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture);
        return string.Join(" ", CalendarReader.Read([path], Day(from), Day(to), Kolkata).Events
            .Select(e => e.Day.ToString("MMdd", CultureInfo.InvariantCulture) + (e.Time?.ToString("'@'HHmm", CultureInfo.InvariantCulture) ?? "") + e.Title));
    }

    private static void WholeDayChecks()
    {
        const string Date = "DTSTART;VALUE=DATE:";

        Same("a day off", "0815a", Whole("w1.ics", "20260801", "20260831", Date + "20260815 SUMMARY:a"));
        Same("the end that is written is the day after the last", "0810a 0811a 0812a", Whole("w2.ics", "20260801", "20260831", Date + "20260810 DTEND;VALUE=DATE:20260813 SUMMARY:a"));
        Same("one that began in the month before, and goes on after", "0801a 0802a", Whole("w3.ics", "20260801", "20260802", Date + "20260620 DTEND;VALUE=DATE:20260910 SUMMARY:a"));
        Same("one that was over in the month before", "", Whole("w4.ics", "20260801", "20260831", Date + "20260720 DTEND;VALUE=DATE:20260801 SUMMARY:a"));
        Same("a length instead of an end", "0810a 0811a", Whole("w5.ics", "20260801", "20260831", Date + "20260810 DURATION:P2D SUMMARY:a"));
        Same("a length in weeks", "7", Whole("w6.ics", "20260801", "20260831", Date + "20260810 DURATION:P1W SUMMARY:a").Split(' ').Length.ToString(CultureInfo.InvariantCulture));
        Same("an end before the start is one day", "0810a", Whole("w7.ics", "20260801", "20260831", Date + "20260810 DTEND;VALUE=DATE:20260801 SUMMARY:a"));
        Same("a length nobody could mean is not a list without an end", "31", Whole("w8.ics", "20260801", "20260831", Date + "20260701 DURATION:P2147483647W SUMMARY:a").Split(' ').Length.ToString(CultureInfo.InvariantCulture));
        Same("a birthday, long after", "0815a", Whole("w9.ics", "20260801", "20260831", Date + "19900815 RRULE:FREQ=YEARLY SUMMARY:a"));
        Same("one that repeats, with a day taken out", "0803a 0817a", Whole("w10.ics", "20260801", "20260820", Date + "20260803 RRULE:FREQ=WEEKLY EXDATE;VALUE=DATE:20260810 SUMMARY:a"));
        Same("and until a day, which is included", "0803a 0810a", Whole("w11.ics", "20260801", "20260831", Date + "20260803 RRULE:FREQ=WEEKLY;UNTIL=20260810 SUMMARY:a"));
        Same("a day added to it", "0803a 0806a", Whole("w12.ics", "20260801", "20260831", Date + "20260803 RDATE;VALUE=DATE:20260806 SUMMARY:a"));
        Same("one of a series moved to another day", "0803a 0811b", Whole("w13.ics", "20260801", "20260812",
            "UID:s " + Date + "20260803 RRULE:FREQ=WEEKLY SUMMARY:a", "UID:s RECURRENCE-ID;VALUE=DATE:20260810 " + Date + "20260811 SUMMARY:b"));
        Same("one of a series called off", "0803a", Whole("w14.ics", "20260801", "20260812",
            "UID:s " + Date + "20260803 RRULE:FREQ=WEEKLY SUMMARY:a", "UID:s RECURRENCE-ID;VALUE=DATE:20260810 " + Date + "20260810 STATUS:CANCELLED SUMMARY:a"));
        Same("one of a series given a time", "0803a 0810@1530b", Whole("w15.ics", "20260801", "20260812",
            "UID:s " + Date + "20260803 RRULE:FREQ=WEEKLY SUMMARY:a", "UID:s RECURRENCE-ID;VALUE=DATE:20260810 DTSTART:20260810T100000Z SUMMARY:b"));
        Same("a meeting that became a whole day", "0803@1530a 0810b", Whole("w16.ics", "20260801", "20260812",
            "UID:s DTSTART:20260803T100000Z RRULE:FREQ=WEEKLY SUMMARY:a", "UID:s RECURRENCE-ID:20260810T100000Z " + Date + "20260810 SUMMARY:b"));
        Same("cancelled altogether", "", Whole("w17.ics", "20260801", "20260831", Date + "20260815 STATUS:CANCELLED SUMMARY:a"));
        Same("the whole day comes before what has a time", "0815z 0815@1530a", Whole("w18.ics", "20260801", "20260831", "DTSTART:20260815T100000Z SUMMARY:a", Date + "20260815 SUMMARY:z"));
        Same("across the clocks changing it stays one day", "0329a", Whole("w19.ics", "20260301", "20260331", Date + "20260329 SUMMARY:a"));
    }

    private static void CalendarChecks()
    {
        var path = Calendar("own.ics", Ics);
        static string Say(CalendarDays days) => string.Join("; ", days.Events.Select(e => $"{e.Day.Day}/{e.Day.Month} {(e.Time is { } time ? $"{time:HH:mm} " : "")}{e.Title}"));
        var (first, last) = (new DateOnly(2026, 6, 29), new DateOnly(2026, 8, 9));
        var july = CalendarReader.Read([path], first, last, London);
        Same("a month from a file, on this computer's clock",
            "30/6 04:30 Call with Pune; 3/7 14:00 Dentist; 7/7 04:30 Call with Pune; 10/7 Holiday; 14/7 04:30 Call with Pune; 21/7 04:30 Call with Pune; 28/7 04:30 Call with Pune; 1/8 00:30 Late show; 4/8 04:30 Call with Pune", Say(july));
        Check("what could not be read is counted", july.Problems is [(_, var problem)] && problem.StartsWith("1 event", StringComparison.Ordinal), string.Join("; ", july.Problems));
        Check("one in the past is there in its own month, long after", CalendarReader.Read([path], first, last, London).Events.Count == july.Events.Count);
        Same("the same file on a computer in Kolkata", "3/7 18:30 Dentist", Say(CalendarReader.Read([path], new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 6), Kolkata)));
        Same("across the clocks going back the call moves with Pune, and not with London", "20/10 04:30 Call with Pune; 27/10 03:30 Call with Pune",
            Say(CalendarReader.Read([path], new DateOnly(2026, 10, 19), new DateOnly(2026, 10, 30), London)));
        Check("the same file twice is not twice the events", CalendarReader.Read([path, path], first, last, London).Events.Count == july.Events.Count);

        WholeDayChecks();

        var before = File.ReadAllBytes(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Check("one a calendar program has open can be read", CalendarReader.Read([path], first, last, London).Events.Count == july.Events.Count);
        Check("and the file is as it was", File.ReadAllBytes(path).SequenceEqual(before));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Check("one that cannot be opened is said to be", CalendarReader.Read([path], first, last, London).Problems is [(_, "It could not be opened.")]);

        var photo = Calendar("photo.ics", "\u0089PNG\0\0\0");
        var gone = Path.Combine(Log.Directory, "gone.ics");
        var mixed = CalendarReader.Read([photo, gone, "Z:\\no\\where.ics", "", path], first, last, London);
        Check("one bad file does not lose the others", mixed.Events.Count == july.Events.Count && mixed.Problems.Count == 5, string.Join("; ", mixed.Problems));
        File.Delete(photo);
        File.Delete(path);
    }

    private static (PlannerModule Module, FakeClock Clock, FakeBell Bell, List<PretendNote> Notes) Module(FakeClock? clock = null)
    {
        clock ??= new FakeClock(Ten, London);
        var bell = new FakeBell();
        var notes = new List<PretendNote>();
        ScreenInfo[] screens = [Screen("laptop", 0, 0, 1920, 1080, 1.25, primary: true)];
        return (new PlannerModule
        {
            OpenClock = () => clock, OpenAlarm = () => clock, Bell = bell, Soon = static action => action(), ShowsNotice = false,
            AllScreens = () => screens,
            OpenNote = (_, _) =>
            {
                notes.Add(new PretendNote());
                return notes[^1];
            },
        }, clock, bell, notes);
    }

    private static void CleanUp()
    {
        foreach (var file in Directory.GetFiles(Log.Directory, "*.json*")) File.Delete(file);
    }

    private static void ModuleChecks()
    {
        CleanUp();
        var (module, clock, bell, windows) = Module();
        Check("off for a new install, and off it offers and answers nothing", !module.EnabledByDefault && !module.Commands().Any() && module.Answer("todo buy milk") is null);
        module.Start();
        Check("with nothing in it, it waits for nothing and writes nothing", clock.Due is null && !clock.Listening && windows.Count == 0 && Directory.GetFiles(Log.Directory, "*.json").Length == 0);
        Same("the palette offers", "planner.show planner.add planner.calendar planner.note planner.notes-page", string.Join(' ', module.Commands().Select(c => c.Id)));

        // Typing in the palette.
        var milk = module.Answer("todo buy milk");
        Check("“todo buy milk” says what it will do", milk is { Title: "Add to-do: buy milk", Subtitle: "No day, just on the list", OpensWindow: false }, $"{milk?.Title} / {milk?.Subtitle}");
        Check("and does it", milk!.Run(default) is null && module.Todos!.ForToday() is [{ Text: "buy milk" }]);
        var bank = module.Answer("To-do: call the bank tomorrow 4pm");
        Check("with a day and time it says those first", bank is { Subtitle: "Tomorrow at 16:00" }, bank?.Subtitle);
        string? opened = null;
        var context = new ModuleCommandContext(IntPtr.Zero, page => opened = page);
        var unsure = module.Answer("todo call the bank tomorrow at 4");
        Check("when it is not certain it says why, and adds nothing", unsure is { OpensWindow: true, Subtitle: "Which do you mean? Press Enter to choose." }, unsure?.Subtitle);
        unsure!.Run(context);
        Check("but opens the page with the sentence in it", opened == module.Name && module.Todos!.Book.Items.Count == 1);
        var page = (PlannerView)module.CreateWorkspaceView();
        Check("  to be chosen from", Controls(page).OfType<TextBox>().Single().Text == "call the bank tomorrow at 4" && page.IsHoldingWork);
        foreach (var other in new[] { "todo", "to do", "todo ", "todos", "today", "tomorrow", "add milk", "total", "", "to doodle" })
            Check($"“{other}” is not for it", module.Answer(other) is null);

        // Due.
        module.Todos!.Add(Read("SECRET at 11:00")!);
        clock.PassUntil(11);
        Check("due without a sound, unless one was asked for", module.Todos.Due.Count == 1 && bell.Rung == 0);
        Check("the palette can answer, in words that give nothing away", module.Commands().Take(2).Select(c => c.Id).SequenceEqual(["planner.done-due", "planner.snooze-due"])
            && module.Commands().All(c => !(c.Title + c.Subtitle + c.Keywords).Contains("SECRET", StringComparison.Ordinal)));
        module.Commands().Single(c => c.Id == "planner.snooze-due").Run(default);
        module.Change(o => o.Sound = true);
        clock.PassUntil(11, 10);
        Check("said again in ten minutes, with the sound", module.Todos.Due.Count == 1 && bell.Rung == 1);
        module.Commands().Single(c => c.Id == "planner.done-due").Run(default);
        Check("ticked off from the palette", module.Todos.Due.Count == 0 && module.Todos.Done().Count == 1);
        module.Commands().Single(c => c.Id == "planner.undo").Run(default);
        Check("and undone from it", module.Todos.Done().Count == 0);
        bell.IsQuiet = true;
        module.Todos.Add(Read("quiet at 11:30")!);
        clock.PassUntil(11, 30);
        Check("no sound during Do Not Disturb, but due", bell.Rung == 1 && module.Todos.Due.Count == 1);

        // Notes.
        module.Commands().Single(c => c.Id == "planner.note").Run(default);
        module.Notes!.Write(module.Notes.Book.Notes[0].Id, "SECRET note");
        module.Commands().Single(c => c.Id == "planner.notes").Run(default);
        Check("the notes can be hidden from the palette", module.Notes.OnDesktop == 0 && !PlannerOptions.Load().NotesShown);

        var shortcuts = ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("planner.", StringComparison.Ordinal)).ToList();
        Check("there are shortcuts, and none has a key", shortcuts.Count == 4 && shortcuts.TrueForAll(s => s.Current.IsEmpty));

        module.Stop();
        Check("stopped, it holds nothing", clock.Due is null && !clock.Listening && windows.TrueForAll(w => w.Closed) && !ShortcutRegistry.Shared.Bindings.Any(b => b.Action.Id.StartsWith("planner.", StringComparison.Ordinal)));
        Check("and what was typed a moment before is on the disk", File.ReadAllText(NotesFile.FilePath).Contains("SECRET note", StringComparison.Ordinal));
        module.Start();
        Check("started again, the notes stay hidden and the list is there", module.Notes!.OnDesktop == 0 && module.Todos!.Book.Items.Count == 3 && !module.Commands().Any(c => c.Id == "planner.undo"));
        module.Commands().Single(c => c.Id == "planner.notes").Run(default);
        Check("until they are asked for", module.Notes.OnDesktop == 1);
        module.Stop();
        Check("nothing anybody wrote is in the log", !File.ReadAllText(Log.FilePath).Contains("SECRET", StringComparison.Ordinal));

        // A file that is in use when Islet starts.
        using (new FileStream(TodoFile.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            module.Start();
            Check("with the file in use there is no list, and nothing can be added to an empty one", module.Todos is null && module.Answer("todo x") is null && module.TodoTrouble is not null && module.Notes is not null);
        }

        Pump(2.4);
        Check("two seconds later it is read by itself", module.Todos?.Book.Items.Count == 3 && module.TodoTrouble is null);
        module.Stop();
        CleanUp();
    }

    // ---- the pages ----

    private static void PageChecks()
    {
        CleanUp();
        var (module, clock, _, _) = Module();
        var page = (PlannerView)module.CreateWorkspaceView();

        // In a window that is never shown: a page listens only while it is in one.
        using var source = new HwndSource(new HwndSourceParameters("checks", 900, 1400) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = page };
        page.Measure(new Size(900, 1400));
        page.Arrange(new Rect(0, 0, 900, 1400));
        Settle();
        Check("off, the page says so and offers only its three parts", Texts(page).Any(t => t.StartsWith("This is switched off", StringComparison.Ordinal)) && Controls(page).Where(Visible).All(c => c is RadioButton));

        module.Start();
        Settle();
        TextBox Field() => Controls(page).OfType<TextBox>().Single();
        Field().Text = "call the bank tomorrow 4pm";
        Check("before it is added it says what it understood", Texts(page).Contains("Adds “call the bank”. Tomorrow at 16:00."), string.Join(" | ", Texts(page)));
        Check("and half a sentence is not thrown away with the page", page.IsHoldingWork);
        Press("Add this to-do");
        Check("added, the field is empty and the list shows where it went", Field().Text.Length == 0 && !page.IsHoldingWork && Names(Controls(page)).Contains("call the bank. Tomorrow at 16:00"), string.Join(" | ", Names(Controls(page))));

        Field().Text = "call the bank tomorrow at 4";
        Press("Add this to-do");
        Check("not certain, nothing is added", module.Todos!.Book.Items.Count == 1);
        var choices = Names(Controls(page)).Where(n => n.EndsWith(": call the bank", StringComparison.Ordinal) && !n.StartsWith("Change", StringComparison.Ordinal) && !n.StartsWith("Delete", StringComparison.Ordinal)).ToList();
        Check("there is a button for each thing it could be", choices.SequenceEqual(["Tomorrow at 16:00: call the bank", "Tomorrow at 04:00: call the bank"]) && Texts(page).Contains("Which do you mean?"), string.Join(" | ", choices));
        Press("As written, with no day: call the bank tomorrow at 4");
        Check("and one for the words as they are", module.Todos.ForToday() is [{ Text: "call the bank tomorrow at 4", Day: null }]);

        foreach (var typed in new[] { "buy milk", "post office", "bins every monday" })
        {
            Field().Text = typed;
            Press("Add this to-do");
        }

        Choose("Today");
        Check("three for today, each with a handle, a tick, and two buttons", Names(Controls(page)).Count(n => n.StartsWith("Move ", StringComparison.Ordinal)) == 3);
        Toggle("buy milk");
        Check("ticked by a screen reader it is done", module.Todos.Done() is [{ Text: "buy milk" }]);
        Press("Undo the tick");
        Check("and undone by the button beside the list", module.Todos.ForToday().Count == 3);
        Press("Delete: buy milk");
        Press("Undo the delete");
        Check("a delete as well", module.Todos.ForToday()[1].Text == "buy milk", string.Join(", ", module.Todos.ForToday().Select(t => t.Text)));

        Choose("Later");
        Press("Change: call the bank");
        Check("changing one puts it back in the field as a sentence", Field().Text == "\"call the bank\" 2 july 2026 at 16:00", Field().Text);
        Field().Text = "\"ring the bank\" 3 july 2026 at 16:00";
        Press("Save the change to this to-do");
        Check("and saves the same one", module.Todos.Book.Items[0] is { Text: "ring the bank", Day.Day: 3 } && module.Todos.Book.Items.Count == 5, $"{module.Todos.Book.Items.Count}");

        NamesChecks("to-do");

        // The calendar.
        var ics = Calendar("own.ics", Ics);
        Choose("Calendar");
        var calendar = Below(page).OfType<CalendarView>().Single();
        Dispatcher.CurrentDispatcher.Invoke(() => calendar.Take([ics]));
        for (var n = 0; n < 50 && !Texts(page).Any(t => t.Contains("Dentist", StringComparison.Ordinal)); n++) Pump(0.1);
        var third = Controls(page).OfType<Button>().Single(b => Name(b).StartsWith("Friday 3 July", StringComparison.Ordinal));
        Check("a day says what is on it", Name(third) == "Friday 3 July, 1 to-do, 1 event", Name(third));
        Press("Friday 3 July, 1 to-do, 1 event");
        Check("and lists it when it is chosen", Texts(page).Contains("14:00  Dentist") && Texts(page).Contains("16:00  ring the bank") && Texts(page).Contains("From a calendar file. High Street"));
        Check("only the chosen day is a stop for Tab, and the arrows do the rest", Controls(page).OfType<Button>().Count(b => b.IsTabStop && Name(b).Contains(" July", StringComparison.Ordinal)) == 1);
        Check("what could not be read is said beside the file", Texts(page).Any(t => t.StartsWith("1 event in it could not be read", StringComparison.Ordinal)));
        NamesChecks("calendar");
        Press("The month after");
        for (var n = 0; n < 50 && !Texts(page).Any(t => t.Contains("Late show", StringComparison.Ordinal)); n++) Pump(0.1);
        Check("the next month is read as well", Texts(page).Contains("August 2026") && Texts(page).Any(t => t.Contains("Late show", StringComparison.Ordinal)), string.Join(" | ", Texts(page)));
        Dispatcher.CurrentDispatcher.Invoke(() =>
        {
            for (var n = 0; n < 30; n++) calendar.Go(new DateOnly(2026, 1, 1).AddMonths(n));
            calendar.Go(new DateOnly(1900, 1, 1));
            calendar.Go(new DateOnly(1899, 12, 31));
            calendar.Go(new DateOnly(2199, 12, 31));
        });
        Pump(0.5);
        Check("turned quickly from end to end it stays in one piece", Texts(page).Contains("December 2199"), string.Join(" | ", Texts(page).Take(12)));
        Press("Go to today");
        Press("Add a to-do on this day");
        Check("a day can be taken to the field", Field().Text == " 1 July 2026");
        Press("Add this to-do");
        Check("where a day alone is not a to-do yet", module.Todos.Book.Items.Count == 5);
        Choose("Calendar");
        Press("Remove own.ics from the calendar. The file stays where it is");
        Check("removing a file from the calendar leaves the file", File.Exists(ics) && module.Options.Calendars.Count == 0);
        File.Delete(ics);

        // The notes.
        Choose("Sticky notes");
        Check("the page says when to use the scratchpad instead", Texts(page).Any(t => t.Contains("scratchpad", StringComparison.Ordinal)));
        Press("New sticky note");
        module.Notes!.Write(module.Notes.Book.Notes[0].Id, "Shopping");
        module.Notes.Flush();
        Press("Put away: Shopping");
        Press("Put it back on the desktop: Shopping");
        Press("Delete: Shopping");
        Press("Bring back the deleted note");
        Check("a note can be put away, put back, deleted and brought back", module.Notes.Book.Notes is [{ Text: "Shopping", Away: false }]);
        NamesChecks("notes");

        // Overnight.
        Choose("To-do");
        Choose("Today");
        clock.PassUntil(9, 0);
        module.Todos.Look();
        clock.Pass(TimeSpan.FromDays(3));
        module.Todos.Look();
        Check("days later what is late says so", Texts(page).Any(t => t.StartsWith("Late: ", StringComparison.Ordinal)), string.Join(" | ", Texts(page)));

        var settings = (DependencyObject)module.CreateSettingsView();
        Check("the settings' controls have names", Names(Controls(settings)).TrueForAll(n => n.Length > 0));
        Controls(settings).OfType<ComboBox>().Single().SelectedIndex = 0;
        Check("a choice is saved", PlannerOptions.Load().MorningMinutes is null);
        module.Stop();
        Settle();
        Check("switched off with the page open, it says so", Texts(page).Any(t => t.StartsWith("This is switched off", StringComparison.Ordinal)));
        CleanUp();

        void NamesChecks(string what)
        {
            var shown = Controls(page).Where(Visible).ToList();
            var names = Names(shown);
            Check($"{what}: every control has a name a screen reader can say", names.TrueForAll(n => n.Trim().Length > 0 && !n.Any(c => c is >= '\uE000' and <= '\uF8FF')), string.Join(" | ", names));
            Check($"{what}: and no two have the same one", names.Distinct(StringComparer.Ordinal).Count() == names.Count, string.Join(" | ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
        }

        void Press(string name)
        {
            var button = Controls(page).OfType<Button>().Where(Visible).SingleOrDefault(b => Name(b) == name)
                ?? throw new InvalidOperationException($"no button “{name}” in {string.Join(" | ", Names(Controls(page).Where(Visible)))}");
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(button).GetPattern(PatternInterface.Invoke)).Invoke();
            Settle();
        }

        void Toggle(string name)
        {
            ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(Controls(page).OfType<CheckBox>().Single(b => Name(b) == name)).GetPattern(PatternInterface.Toggle)).Toggle();
            Settle();
        }

        void Choose(string starts)
        {
            ((ISelectionItemProvider)UIElementAutomationPeer.CreatePeerForElement(Controls(page).OfType<RadioButton>().Single(b => Name(b).StartsWith(starts, StringComparison.Ordinal))).GetPattern(PatternInterface.SelectionItem)).Select();
            Settle();
        }
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);

    private static string Name(Control control) => UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() ?? "";

    private static List<string> Names(IEnumerable<Control> controls) => [.. controls.Select(Name)];

    private static bool Visible(DependencyObject from)
    {
        for (var at = from; at is not null; at = LogicalTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    private static List<string> Texts(DependencyObject from) => [.. Below(from).OfType<TextBlock>().Where(Visible).Select(t => t.Text)];

    private static List<Control> Controls(DependencyObject from) => [.. Below(from).Where(c => c is ComboBox or ButtonBase or TextBox).Cast<Control>()];

    private static IEnumerable<DependencyObject> Below(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }
}
