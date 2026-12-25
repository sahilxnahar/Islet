// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Audio;
using Islet.Modules.Bluetooth;
using Islet.Modules.Camera;
using Islet.Modules.Clipboard;
using Islet.Modules.Convert;
using Islet.Modules.Display;
using Islet.Modules.Input;
using Islet.Modules.Mixer;
using Islet.Modules.Palette.Search;
using Islet.Modules.Pomodoro;
using Islet.Modules.Quick;
using Islet.Modules.Radial;
using Islet.Modules.Shelf;
using Islet.Modules.Snap;
using Islet.Modules.TextReplace;
using Islet.Modules.TrayTidy;
using Islet.Modules.Upkeep;
using Islet.Modules.Wallpaper;
using Islet.Modules.Watch;

namespace Islet.Modules.Palette.Tests;

/// <summary>
/// Headless checks for the palette and for what the modules offer it.
///
/// No window is shown and no module is started. The real modules are asked for their
/// commands, which reads fields; none of those commands is run.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        if (!Log.Directory.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("ABORT: the data folder is not a throwaway one: " + Log.Directory);
            return 2;
        }

        RankingChecks();
        PortChecks();
        ThrowingChecks();
        OffChecks();
        SwitchChecks();
        ConfirmationChecks();
        WindowCommandChecks();
        TypedChecks();
        RealModuleChecks();
        AnswerChecks.Run(Everything());
        SearchChecks.Run(Everything());
        ClipChecks.Run(Everything());
        PluginChecks.Run(Everything());

        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"All {_passed} checks passed."
            : $"{_passed} passed, {_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    // ---- ranking ----

    /// <summary>Each is something a person would type and the one thing they would mean.</summary>
    internal static readonly (string Typed, string Id)[] Wanted =
    [
        ("focus", "pomodoro.toggle"),
        ("pomodoro", "pomodoro.toggle"),
        ("mixer", "mixer.toggle"),
        ("volume", "mixer.toggle"),
        ("mute", "audio.mute-microphones"),
        ("mic", "audio.mute-microphones"),
        ("convert", "convert.show"),
        ("heic", "convert.show"),
        ("clipboard", "clipboard.history"),
        ("shelf", "shelf.show"),
        ("note", "shelf.scratchpad"),
        ("quick", "quick-panel.toggle"),
        ("left half", "snap.LeftHalf"),
        ("maximise", "snap.Maximise"),
        ("bottom right", "snap.BottomRightQuarter"),
        ("webcam", "camera.toggle"),
        ("brightness 50", "display.brightness.50"),
        ("snippet", "text-replace.list"),
        ("tray", "tray-tidy.show"),
        ("clean screen", "input.cleaning"),
        ("disk", "upkeep.space"),
        ("open convert", "page.Convert"),
        ("open upkeep", "page.Upkeep"),
        ("turn shelf", "module.shelf"),

        // And what it could already do is still where it was.
        ("hidden files", "hidden-files"),
        ("dark", "theme"),
        ("light", "theme"),
        ("keep awake", "keep-awake"),
        ("recycle", "recycle-bin"),
        ("lock the screen", "lock"),
        ("sleep", "sleep"),
        ("bluetooth", "settings-bluetooth"),
        ("windows update", "settings-update"),
        ("settings", "page.Settings"),
        ("port", "ports"),
    ];

    private static void RankingChecks()
    {
        Section("What is typed finds what is meant");

        var everything = Everything();
        Console.WriteLine($"    {everything.Count} commands in the list");

        // Against fixed names, because the command is called "Hide hidden files" on a
        // computer that is already showing them, and "shf" is not short for that.
        Matcher.TryScore("Show hidden files", "shf", out var meant);
        Matcher.TryScore("Switch to the dark theme", "shf", out var other);
        Check("\"shf\" is short for Show hidden files", meant > other && meant > 0);
        Check("and not for Hide hidden files", !Matcher.TryScore("Hide hidden files", "shf", out _));

        foreach (var (typed, id) in Wanted)
        {
            var got = Rank(everything, typed);
            Check($"\"{typed}\" finds {id}", got.Count > 0 && got[0].Id == id,
                string.Join(", ", got.Take(4).Select(c => c.Id)));
        }

        // Whichever of the two this computer has on now.
        foreach (var dark in new[] { true, false })
        {
            var then = everything.ConvertAll(c => c.Id == "theme" ? c with { Title = Commands.ThemeTitle(dark) } : c);
            foreach (var typed in new[] { "dark", "light", "theme" })
                Check($"\"{typed}\" finds it with the {(dark ? "dark" : "light")} theme on", Rank(then, typed)[0].Id == "theme", Rank(then, typed)[0].Id);
        }

        Check("letters in nothing find nothing", Rank(everything, "zzzq").Count == 0);
        Check("the list stops at the length asked for", Rank(everything, "e", limit: 5).Count == 5);

        var clipboard = Rank(everything, "clipboard").Select(c => c.Id).ToList();
        Check("the action, then the page, then the switch",
            clipboard.IndexOf("clipboard.history") < clipboard.IndexOf("page.Clipboard history") &&
            clipboard.IndexOf("page.Clipboard history") < clipboard.IndexOf("module.clipboard"),
            string.Join(", ", clipboard));

        Section("With nothing typed");

        string[] recent = ["module.shelf", "page.Convert", "lock"];
        var empty = Rank(everything, "", recent: recent);
        Check("what was used last comes first, in that order, whatever kind it is",
            empty.Take(3).Select(c => c.Id).SequenceEqual(recent),
            string.Join(", ", empty.Take(4).Select(c => c.Id)));

        var all = Rank(everything, "", limit: 500);
        Check("then everything that does something, before any page or switch",
            all.FindLastIndex(c => c.Weight == 0) < all.FindIndex(c => c.Weight < 0));

        Section("Having been used before");

        var fresh = Command("a", "Alpha thing");
        var used = Command("b", "Alpha thinx");
        Check("breaks a tie", Rank([fresh, used], "alpha", recent: ["b"])[0].Id == "b");
        Check("does not beat a much better match",
            Rank(everything, "mixer", recent: ["module.mixer"])[0].Id == "mixer.toggle");

        Section("Speed of the ranking itself");

        var began = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var i = 0; i < 200; i++) Rank(everything, "brightness");
        var each = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds / 200;
        Console.WriteLine($"    {each:n3} ms a keystroke over {everything.Count} commands");
        Check("under 5 ms a keystroke", each < 5);
    }

    private static void PortChecks()
    {
        Section("Ports");

        var reads = 0;
        var readings = new PortReadings(() =>
        {
            reads++;
            return [new ListeningPort(3000, "127.0.0.1", 42, "node", false)];
        });

        foreach (var typed in (string[])["p", "po", "por", "port", "port 3", "port 30", "port 3000"])
            Commands.ForQuery(typed, confirmRisky: true, readings.Read);

        Check("a burst of typing reads the table once", reads == 1, $"{reads} times");

        readings.Forget();
        var found = Commands.ForQuery("port 3000", confirmRisky: true, readings.Read);
        Check("and it is read again after being forgotten", reads == 2, $"{reads} times");
        Check("stopping what has a port asks first", found is [{ Confirm: not null }]);

        var mixed = Ranking.Rank(found, Everything(), "port 3000", _ => -1, 9);
        Check("the live answer goes above the fixed list", mixed[0].Id == "port-3000");

        Check("a table that cannot be read is an empty answer, not a crash",
            Commands.ForQuery("port 1", true, () => throw new InvalidOperationException("no")).Count == 0);
    }

    // ---- modules behaving badly, and modules not there ----

    private static void ThrowingChecks()
    {
        Section("A module that throws");

        var before = new Fake("before", () => [Offer("before.go", "Go before")]);
        var atOnce = new Fake("at-once", () => throw new InvalidOperationException("broken on purpose"));
        var partWay = new Fake("part-way", PartWay);
        var after = new Fake("after", () => [Offer("after.go", "Go after")]);

        var host = Host(before, atOnce, partWay, after);
        var ids = host.Commands(IntPtr.Zero).Select(c => c.Id).ToList();

        Check("the ones around it are still there", ids.Contains("before.go") && ids.Contains("after.go"));
        Check("what it had already offered is kept", ids.Contains("part-way.first"));
        Check("it can still be switched off", ids.Contains("module.at-once"));

        var log = File.ReadAllText(Log.FilePath);
        Check("the log names it", log.Contains("at-once could not list its commands", StringComparison.Ordinal)
                                  && log.Contains("part-way could not list its commands", StringComparison.Ordinal));

        var twice = Host(
            new Fake("one", () => [Offer("same.id", "First")]),
            new Fake("two", () => [Offer("same.id", "Second")]));
        Check("two modules with one id: the first keeps it",
            twice.Commands(IntPtr.Zero).Where(c => c.Id == "same.id").Select(c => c.Title).SequenceEqual(["First"]));

        var window = Open(Host(new Fake("bad", () =>
        [
            Offer("bad.run", "Blow up now", run: _ => throw new InvalidOperationException("as planned")),
        ])));
        window.Query.Text = "blow up";
        window.Accept();
        Check("a command that throws says so in the palette",
            window.Footer.Text.Contains("as planned", StringComparison.Ordinal), window.Footer.Text);
        window.Close();

        static IEnumerable<ModuleCommand> PartWay()
        {
            yield return Offer("part-way.first", "First of two");
            throw new InvalidOperationException("broken half way");
        }
    }

    private static void OffChecks()
    {
        Section("A module that is off");

        var asked = 0;
        var module = new Fake("timer", () =>
        {
            asked++;
            return [Offer("timer.start", "Start the timer")];
        });

        var modules = new ModuleHost();
        modules.Register(module);
        var host = new PaletteHost(modules, _ => { }, (_, _) => { });

        var off = host.Commands(IntPtr.Zero);
        Check("offers nothing", off.All(c => c.Id != "timer.start"));
        Check("and is not even asked", asked == 0);
        Check("but can be turned on", off.Any(c => c is { Id: "module.timer", Title: "Turn Fake timer on" }));
        Check("and its page can be opened", off.Any(c => c.Title == "Open Fake timer"));

        modules.Start(module);
        var on = host.Commands(IntPtr.Zero);
        Check("once it is on, it offers", on.Any(c => c.Id == "timer.start"));
        Check("and can be turned off", on.Any(c => c is { Id: "module.timer", Title: "Turn Fake timer off" }));

        modules.Stop(module);
        Check("and off again, it does not", host.Commands(IntPtr.Zero).All(c => c.Id != "timer.start"));

        var missing = new ModuleHost();
        missing.Register(new Fake("absent", () => [Offer("absent.go", "Go")]) { Available = false });
        var unavailable = new PaletteHost(missing, _ => { }, (_, _) => { }).Commands(IntPtr.Zero);
        Check("one this machine cannot run has a page saying why and no switch",
            unavailable is [{ Title: "Open Fake absent" }], string.Join(", ", unavailable.Select(c => c.Id)));

        var state = false;
        var changing = Host(new Fake("words", () =>
            [Offer("words.toggle", state ? "Pause the block" : "Start a block")]));
        string Title() => changing.Commands(IntPtr.Zero).First(c => c.Id == "words.toggle").Title;
        var first = Title();
        state = true;
        Check("the title is asked for each time", first == "Start a block" && Title() == "Pause the block");

        Check("with no host the palette has its own commands and does not mind",
            Open(null) is { } alone && Shown(alone).Count > 0);
    }

    private static void SwitchChecks()
    {
        Section("Pages and switches");

        var opened = new List<string>();
        var remembered = new List<(string Id, bool On)>();
        var module = new Fake("thing", () => []);
        var stubborn = new Fake("stubborn", () => []) { FailsToStart = true };
        var palette = new PaletteModule();

        var modules = new ModuleHost();
        modules.Register(module);
        modules.Register(stubborn);
        modules.Register(palette);
        var host = new PaletteHost(modules, opened.Add, (m, on) => remembered.Add((m.Id, on)))
        {
            Pages = ["Home", "Settings"],
        };

        PaletteCommand Find(string id) => host.Commands(IntPtr.Zero).First(c => c.Id == id);

        Find("page.Settings").Run();
        Find("page.Fake thing").Run();
        Check("a page opens by its title", opened.SequenceEqual(["Settings", "Fake thing"]));

        var said = Find("module.thing").Run();
        Check("turning one on starts it, saves it and says so",
            modules.IsRunning("thing") && remembered[^1] == ("thing", true) && said.Message == "Fake thing is on.");

        said = Find("module.thing").Run();
        Check("and off again",
            !modules.IsRunning("thing") && remembered[^1] == ("thing", false) && said.Message == "Fake thing is off.");

        said = Find("module.stubborn").Run();
        Check("one that will not start is not saved as on",
            remembered[^1] == ("stubborn", false) &&
            said.Message!.Contains("would not start", StringComparison.Ordinal), said.Message);

        Check("turning the palette on does not ask", Find("module.palette").Confirm is null);
        Check("nor does turning off anything else", Find("module.thing").Confirm is null);
    }

    // ---- asking first ----

    private static void ConfirmationChecks()
    {
        Section("Asking first");

        var ran = 0;
        var settings = new PaletteSettings();
        var host = Host(new Fake("risky", () =>
        [
            Offer("risky.wipe", "Wipe the lot", confirm: "Wipe everything?", run: _ =>
            {
                ran++;
                return "Wiped.";
            }),
        ]));

        var window = Open(host, settings);
        window.Query.Text = "wipe";
        window.Accept();
        Check("the first Enter asks and does nothing",
            ran == 0 && window.Footer.Text.StartsWith("Wipe everything?", StringComparison.Ordinal), window.Footer.Text);

        window.Query.Text = "wipe the";
        Check("typing takes the question away",
            !window.Footer.Text.StartsWith("Wipe everything?", StringComparison.Ordinal));
        window.Accept();
        Check("and the next Enter asks again", ran == 0);

        window.Accept();
        Check("a second Enter does it, once", ran == 1 && window.Footer.Text == "Wiped.");

        window.Accept();
        Check("and Enter while it says so does not do it twice", ran == 1);
        Check("it is remembered by its id", settings.RecencyOf("risky.wipe") == 0);
        window.Close();

        settings.ConfirmRiskyCommands = false;
        window = Open(host, settings);
        window.Query.Text = "wipe";
        window.Accept();
        Check("with asking switched off, one Enter is enough", ran == 2);
        window.Close();
    }

    private static void WindowCommandChecks()
    {
        Section("A command that opens a window, and what it is told");

        var given = new List<ModuleCommandContext>();
        var host = Host(new Fake("opener", () =>
        [
            Offer("opener.show", "Show another window", opensWindow: true, run: context =>
            {
                given.Add(context);
                return null;
            }),
        ]));

        var window = Open(host, inFront: 1234);
        window.Query.Text = "show another";
        window.Accept();
        window.Accept();
        Check("it waits for the key press to be over", given.Count == 0);

        Pump();
        Check("then runs, once however many times Enter was pressed", given.Count == 1, $"{given.Count} times");
        Check("it is told which window was in front", given is [{ WindowInFront: 1234 }]);
        Check("and how to open a page", given is [{ OpenPage: not null }]);
        window.Close();
    }

    private static void TypedChecks()
    {
        Section("What a module makes of what is typed");

        var typed = new List<string>();
        var ran = new List<string>();
        var answering = new Fake("clock", () => [Offer("clock.10", "Start a 10-minute timer", run: _ => { ran.Add("10"); return null; }), Offer("clock.5", "Start a 5-minute timer")])
        {
            Answers = text =>
            {
                typed.Add(text);
                return text switch
                {
                    "timer 1 min" => Offer("clock.typed", "Start a timer for 1 minute", run: _ => { ran.Add("1"); return null; }),
                    "timer 5 min" => Offer("clock.5", "Start a 5-minute timer"),
                    "timer oops" => throw new InvalidOperationException("on purpose"),
                    _ => null,
                };
            },
        };

        var settings = new PaletteSettings();
        var window = Open(Host(answering), settings);
        window.Query.Text = "timer 1 min";
        Check("the answer is first", Shown(window) is [{ Id: "clock.typed" }, ..], string.Join(", ", Shown(window).Select(c => c.Id)));
        window.Accept();
        Check("and Enter does that one", ran is ["1"], string.Join(", ", ran));
        Check("which is not remembered", settings.RecencyOf("clock.typed") < 0);
        window.Close();

        window = Open(Host(answering), settings);
        window.Query.Text = "timer 5 min";
        Check("an answer that is in the list as well is there once", Shown(window).Count(c => c.Id == "clock.5") == 1 && Shown(window)[0].Id == "clock.5");
        window.Query.Text = "timer oops";
        Check("one that fails does not take the palette with it", window.Query.Text == "timer oops");
        typed.Clear();
        window.Query.Text = "12*3";
        Check("a sum is a sum, and no module is asked", Shown(window) is [{ Id: "answer" }, ..] && typed.Count == 0);
        window.Close();

        var off = new ModuleHost();
        off.Register(answering);
        Check("and none that is off", new PaletteHost(off, _ => { }, (_, _) => { }).Answers("timer 1 min", IntPtr.Zero).Count == 0);
    }

    // ---- the modules themselves ----

    private static void RealModuleChecks()
    {
        Section("What the real modules offer");

        var modules = RealModules();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            var commands = ((IOffersCommands)module).Commands().ToList();

            Check($"{module.Id}: ids are its own and nobody else's",
                commands.All(c => c.Id.StartsWith(module.Id + ".", StringComparison.Ordinal) && seen.Add(c.Id)),
                string.Join(", ", commands.Select(c => c.Id)));

            Check($"{module.Id}: every one has a title, a glyph and other words to find it by",
                commands.All(c => c.Title.Length is > 0 and < 60 && c.Glyph.Length == 1 && c.Keywords.Length > 0));

            foreach (var command in commands)
                Console.WriteLine($"      {command.Id,-28} {command.Title}{(command.Confirm is null ? "" : "   [asks]")}");
        }

        foreach (var command in Commands.Build())
            Check($"the palette's own '{command.Id}' clashes with none of them", seen.Add(command.Id));

        Section("Nothing private in a title");

        const string Secret = "hunter2-private";

        var clipboard = new ClipboardModule();
        Invoke(clipboard, "EnsureLoaded");
        AddTo(Field(clipboard, "_store"), "Entries", new ClipboardEntry { Text = Secret, OriginalText = Secret });
        var kept = clipboard.Commands().ToList();
        Check("the clipboard offers its history and counts it",
            kept.Count == 2 && kept[0].Subtitle == "One thing copied", kept[0].Subtitle);
        Check("without a word of what was copied", kept.All(c => !Says(c, Secret)));
        Check("and forgetting it asks", kept[1].Confirm is not null);

        var replace = new TextReplaceModule();
        var store = new ReplacementStore();
        store.Add(new Replacement(Secret, Secret));
        SetField(replace, "_store", store);
        Check("text replacement has something to give away", store.Count == 1);
        Check("and does not", replace.Commands().All(c => !Says(c, Secret)));

        static void AddTo(object owner, string list, object item) =>
            ((System.Collections.IList)owner.GetType().GetProperty(list)!.GetValue(owner)!).Add(item);

        static bool Says(ModuleCommand command, string text) =>
            (command.Title + command.Subtitle + command.Keywords + command.Confirm)
            .Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private static List<IModule> RealModules() =>
    [
        new PomodoroModule(), new MixerModule(), new AudioModule(), new ConvertModule(), new ClipboardModule(),
        new ShelfModule(), new QuickModule(), new RadialModule(), new WatchModule(), new SnapModule(),
        new DisplayModule(), new CameraModule(), new BluetoothModule(), new UpkeepModule(), new TextReplaceModule(),
        new InputModule(), new TrayTidyModule(), new WallpaperModule(),
    ];

    /// <summary>
    /// The list somebody with everything switched on would have. The modules are not
    /// started: a stand-in with the same name reports itself as running and passes the
    /// question on.
    /// </summary>
    private static List<PaletteCommand> Everything()
    {
        var modules = new ModuleHost();
        foreach (var module in RealModules())
        {
            var standIn = new Fake(module.Id, ((IOffersCommands)module).Commands)
            {
                Name = module.Name,
                Description = module.Description,
            };
            modules.Register(standIn);
            modules.Start(standIn);
        }

        var host = new PaletteHost(modules, _ => { }, (_, _) => { }) { Pages = ["Home", "Shortcuts", "Settings"] };

        // The stand-ins are not histories, so the way in to one is added by hand.
        return [.. Commands.Build(), .. host.Commands(IntPtr.Zero), Clips.WayIn];
    }

    // ---- helpers ----

    private sealed class Fake(string id, Func<IEnumerable<ModuleCommand>> commands) : IOffersCommands, IAnswersTyping
    {
        public Func<string, ModuleCommand?> Answers { get; init; } = _ => null;
        public ModuleCommand? Answer(string typed) => Answers(typed);
        public string Id => id;
        public string Name { get; init; } = "Fake " + id;
        public string Description { get; init; } = "A stand-in.";
        public bool Available { get; init; } = true;
        public bool IsAvailable => Available;
        public bool FailsToStart { get; init; }
        public bool EnabledByDefault => false;

        public void Start()
        {
            if (FailsToStart) throw new InvalidOperationException("on purpose");
        }

        public void Stop()
        {
        }

        public IEnumerable<ModuleCommand> Commands() => commands();
    }

    private static ModuleCommand Offer(string id, string title, string? confirm = null,
        bool opensWindow = false, Func<ModuleCommandContext, string?>? run = null) => new()
    {
        Id = id,
        Title = title,
        Confirm = confirm,
        OpensWindow = opensWindow,
        Run = run ?? (_ => null),
    };

    private static PaletteCommand Command(string id, string title) =>
        new() { Id = id, Title = title, Run = () => CommandOutcome.Done };

    private static PaletteHost Host(params IModule[] modules)
    {
        var host = new ModuleHost();
        foreach (var module in modules)
        {
            host.Register(module);
            host.Start(module);
        }

        return new PaletteHost(host, _ => { }, (_, _) => { });
    }

    /// <summary>A real palette window with everything but the showing of it.</summary>
    internal static PaletteWindow Open(PaletteHost? host, PaletteSettings? settings = null, nint inFront = 0)
    {
        var window = new PaletteWindow(settings ?? new PaletteSettings(), () => host);
        window.Load(inFront);
        return window;
    }

    internal static List<PaletteCommand> Shown(PaletteWindow window) =>
        window.Results.Items.Cast<PaletteCommand>().ToList();

    private static List<PaletteCommand> Rank(
        IReadOnlyList<PaletteCommand> all, string typed, int limit = 9, string[]? recent = null) =>
        Ranking.Rank([], all, typed, id => Array.IndexOf(recent ?? [], id), limit);

    private static void Pump() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static object Field(object owner, string name) =>
        owner.GetType().GetField(name, Hidden)!.GetValue(owner)!;

    private static void SetField(object owner, string name, object value) =>
        owner.GetType().GetField(name, Hidden)!.SetValue(owner, value);

    private static void Invoke(object owner, string name) =>
        owner.GetType().GetMethod(name, Hidden)!.Invoke(owner, null);

    internal static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
    }

    internal static void Check(string what, bool ok, string? got = null)
    {
        if (ok) _passed++;
        else _failed++;

        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok || got is null ? "" : "   got: " + got)}");
    }
}
