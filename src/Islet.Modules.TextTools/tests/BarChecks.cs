// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.TextTools.Tests;

/// <summary>The bar: its keys, its place, and what its buttons lead to.</summary>
internal static partial class Checks
{
    private static void KeyChecks()
    {
        var keys = new BarInput.Rules(hasKeys: true, alreadyDown: [0x11, 0x12, 0x4A]);
        Check("the shortcut's own key, still down, does nothing", keys.Key(0x4A, true, false, true) == (false, null) && keys.Key(0x4A, false, false, true) == (false, null));
        Check("pressed again, it is another key", keys.Key(0x4A, true, false, false) == (false, BarKey.Close));
        Check("the arrows are taken on the way down and on the way up", keys.Key(0x27, true, false, false) == (true, BarKey.Next) && keys.OwesKeys && keys.Key(0x27, false, false, false) == (true, null) && !keys.OwesKeys);
        Check("held down, an arrow goes on", keys.Key(0x27, true, false, false).Means == BarKey.Next && keys.Key(0x27, true, false, false).Means == BarKey.Next);
        Check("and Enter does not", keys.Key(0x0D, true, false, false) == (true, BarKey.Do) && keys.Key(0x0D, true, false, false) == (true, null));
        Check("Tab goes on, and back with Shift", keys.Key(0x09, true, false, false).Means == BarKey.Next && keys.Key(0x09, true, true, false).Means == BarKey.Before);
        Check("a letter closes the bar and reaches the program", keys.Key(0x41, true, false, false) == (false, BarKey.Close));
        Check("so does Ctrl with an arrow", keys.Key(0x25, true, false, true) == (false, BarKey.Close));
        Check("Shift alone does nothing", keys.Key(0xA0, true, true, false) == (false, null));
        Check("Escape is taken", keys.Key(0x1B, true, false, false) == (true, BarKey.Close));

        var quiet = new BarInput.Rules(hasKeys: false, alreadyDown: []);
        Check("a bar that came by itself takes no arrow and no Enter", quiet.Key(0x27, true, false, false) == (false, BarKey.Close) && quiet.Key(0x0D, true, false, false) == (false, BarKey.Close));
        Check("but Escape", quiet.Key(0x1B, true, false, false) == (true, BarKey.Close));
        quiet.HasKeys = true;
        Check("until it is given the keys", quiet.Key(0x27, true, false, false) == (true, BarKey.Next));

        var mouse = new MouseSelections.Rules(500);
        mouse.Start(100, 100, 1000, true);
        Check("a click selects nothing", !mouse.End(101, 100));
        mouse.Start(100, 101, 1200, true);
        Check("a double click may", mouse.End(100, 101));
        mouse.Start(100, 100, 5000, true);
        Check("two slow clicks do not", !mouse.End(100, 100));
        mouse.Start(100, 100, 9000, true);
        Check("a drag may", mouse.End(160, 100));
        mouse.Start(100, 100, 20000, false);
        Check("a drag with another button does not", !mouse.End(160, 100));
        Check("nor an end without a start", !mouse.End(500, 100));
    }

    private static void PlaceChecks()
    {
        var area = new ScreenRect(0, 0, 1920, 1040);
        ScreenRect[] line = [new(400, 500, 600, 520)];
        Is("over the text, in its middle", Placement.Spot(line, area, (0, 0), 200, 80, 8), (400, 412));
        Is("under it at the top of the screen", Placement.Spot([new(400, 10, 600, 30)], area, (0, 0), 200, 80, 8), (400, 38));
        Is("over the first line and not the longest", Placement.Spot([new(700, 500, 900, 520), new(0, 520, 900, 540), new(0, 540, 100, 560)], area, (0, 0), 200, 80, 8), (700, 412));
        Is("not over the edge", Placement.Spot([new(0, 500, 10, 520)], area, (0, 0), 200, 80, 8).X, 0);
        Is("nor the other one", Placement.Spot([new(1900, 500, 1920, 520)], area, (0, 0), 200, 80, 8).X, 1720);
        Is("text that fills the screen: by the mouse", Placement.Spot([new(0, 0, 1920, 1040)], area, (900, 600), 200, 80, 8), (800, 512));
        Is("nobody knows where: by the mouse", Placement.Spot([], area, (900, 20), 200, 80, 8), (800, 36));
        Is("text that has been scrolled away: by the mouse", Placement.Spot([new(400, -900, 600, -880)], area, (900, 600), 200, 80, 8), (800, 512));

        // A second screen on the left, which is where places are less than nought.
        ScreenInfo One(int number, ScreenRect all, bool first) => new() { Id = "" + number, DeviceName = "" + number, Number = number, Bounds = all, WorkArea = all, IsPrimary = first, Scale = number };
        ScreenInfo[] screens = [One(1, area, true), One(2, new ScreenRect(-2560, -200, 0, 1240), false)];
        ScreenRect[] left = [new(-900, 100, -700, 130)];
        Is("the screen with the text, and not the one with the mouse", Placement.ScreenFor(left, screens, (900, 600))?.Number, 2);
        Is("and in its own places", Placement.Spot(left, screens[1].WorkArea, (0, 0), 300, 90, 12), (-950, -2));
        Is("the screen with the mouse, when nobody knows", Placement.ScreenFor([], screens, (-5, 5))?.Number, 2);
        Check("a drag by the text is near it, and a scroll bar is not", Placement.IsNear(line, 610, 530) && !Placement.IsNear(line, 1900, 500) && Placement.IsNear([], 1, 1));
    }

    private sealed class Rig
    {
        internal PretendPc Pc { get; } = new();
        internal PretendWindow Window { get; }
        internal TextToolsOptions Options { get; } = new();
        internal List<string> Opened { get; } = [];
        internal List<string> ReadOut { get; } = [];
        internal BarControl Bar { get; }

        internal Rig(string text)
        {
            Window = Pc.Add(text);
            Bar = new BarControl(Pc, new Grabber(Pc), Options, Opened.Add, ReadOut.Add);
        }

        internal Rig Summon()
        {
            _ = Bar.SummonAsync();
            Settle();
            return this;
        }

        internal void Settle() => Until(() => Bar.Stage != BarStage.Working);

        internal void Do(string name)
        {
            Bar.Do(Bar.Items.ToList().FindIndex(i => i.Name == name));
            Settle();
        }
    }

    private static void BarChecks()
    {
        var rig = new Rig("hello big world").Summon();
        Check("the shortcut shows the actions that fit, in order", rig.Bar is { Stage: BarStage.Choosing, HasKeys: true, At: 0, GoesAfter: null } && rig.Bar.Items.Select(i => i.Name).SequenceEqual(["Search the web", "Copy as plain text", "Read aloud", "UPPER CASE", "Title Case", "Sentence case", "Count words and characters", "Put in quotes", "Put in brackets"]), string.Join(" | ", rig.Bar.Items.Select(i => i.Name)));
        rig.Bar.Press(BarKey.Before);
        Is("the arrows go round", rig.Bar.At, 8);
        rig.Bar.Press(BarKey.Next);
        rig.Bar.Press(BarKey.Down);
        Is("down goes to the next row", rig.Bar.At, 8);
        rig.Bar.Press(BarKey.Up);
        rig.Bar.Press(BarKey.Next);
        rig.Bar.Press(BarKey.Next);
        rig.Bar.Press(BarKey.Next);
        rig.Bar.Press(BarKey.Do);
        rig.Settle();
        Check("Enter does it, and the bar has gone", rig.Window.Text == "HELLO BIG WORLD" && rig.Bar is { Stage: BarStage.Hidden, Picked: null, Items.Count: 0 }, rig.Window.Text);

        rig = new Rig("hello world").Summon();
        _ = rig.Bar.SummonAsync();
        Is("the shortcut again closes it", rig.Bar.Stage, BarStage.Hidden);
        rig.Summon().Bar.Press(BarKey.Close);
        Check("Escape closes it and nothing is changed", rig.Bar.Stage == BarStage.Hidden && rig.Window.Text == "hello world" && rig.Bar.Picked is null);

        rig.Summon().Do("Search the web");
        Check("a search opens in the browser", rig.Opened is ["https://www.google.com/search?q=hello%20world"] && rig.Bar.Stage == BarStage.Hidden);
        rig.Summon().Do("Read aloud");
        Check("reading gets the text", rig.ReadOut is ["hello world"] && rig.Bar.Stage == BarStage.Hidden);
        rig.Summon().Do("Copy as plain text");
        Check("a copy is an ordinary one, and says so for a moment", rig.Pc.ClipText == "hello world" && rig.Pc.InHistory.Contains("hello world") && rig.Bar is { Stage: BarStage.Telling, Title: "Copied", GoesAfter.TotalSeconds: < 3, HasKeys: false });
        rig.Bar.Close();
        rig.Pc.CopyFails = true;
        rig.Summon().Do("Copy as plain text");
        Check("one that did not work says so", rig.Bar is { Stage: BarStage.Telling, IsTrouble: true });
        rig.Bar.Close();
        rig.Summon().Do("Count words and characters");
        Check("the numbers", rig.Bar is { Title: "2 words", HasKeys: true, GoesAfter: null } && rig.Bar.Detail.Contains("11 characters", StringComparison.Ordinal) && rig.Bar.Detail.Contains("10 without spaces", StringComparison.Ordinal) && rig.Bar.Detail.Contains("1 line", StringComparison.Ordinal), rig.Bar.Title + rig.Bar.Detail);
        rig.Bar.Press(BarKey.Do);
        Is("and Enter closes them", rig.Bar.Stage, BarStage.Hidden);

        var mail = new Rig("a@example.com").Summon();
        mail.Do("Write an email");
        Check("an address opens the mail program", mail.Opened is ["mailto:a@example.com"]);

        rig = new Rig("a page") { Window = { Editable = false } }.Summon();
        rig.Do("UPPER CASE");
        Check("text that cannot be changed: the new one is shown, to copy", rig.Bar is { Stage: BarStage.Telling, Detail: "A PAGE", IsTrouble: false, Items.Count: 2 } && rig.Pc.Pastes == 0);
        rig.Do("Copy");
        Is("and copied", rig.Pc.ClipText, "A PAGE");

        rig = new Rig("hello").Summon();
        rig.Pc.Front = rig.Pc.Add("another window");
        rig.Do("UPPER CASE");
        Check("the window changed while the bar was there: nothing is replaced, and the new text is not lost", rig.Bar is { Stage: BarStage.Telling, IsTrouble: true, Detail: "HELLO" } && rig.Window.Text == "hello" && rig.Pc.Front.Text == "another window");

        rig = new Rig("") { Window = { IsPassword = true } }.Summon();
        Check("a password box: it says why, and takes no keys", rig.Bar is { Stage: BarStage.Telling, IsTrouble: true, HasKeys: false } && rig.Bar.Title.Contains("password", StringComparison.Ordinal));

        rig = new Rig("hello world");
        _ = rig.Bar.OfferAsync(150, 510);
        rig.Settle();
        Check("by itself, it has no keys and goes again", rig.Bar is { Stage: BarStage.Choosing, HasKeys: false, GoesAfter.TotalSeconds: > 1 });
        _ = rig.Bar.SummonAsync();
        Check("and the shortcut gives it the keys", rig.Bar is { Stage: BarStage.Choosing, HasKeys: true, GoesAfter: null });
        rig.Bar.Close();
        _ = rig.Bar.OfferAsync(1500, 510);
        rig.Settle();
        Is("the mouse was dragged somewhere else: nothing comes", rig.Bar.Stage, BarStage.Hidden);
        rig.Window.Length = 0;
        rig.Window.Tells = rig.Window.Knows = false;
        _ = rig.Bar.OfferAsync(150, 510);
        rig.Settle();
        Check("nothing selected: it says nothing, and copies nothing", rig.Bar.Stage == BarStage.Hidden && rig.Pc.Copies == 0);

        rig = new Rig("hello world");
        _ = rig.Bar.SummonAsync();
        rig.Bar.Close();
        for (var i = 0; i < 50; i++) Pump();
        Thread.Sleep(50);
        Pump();
        Is("closed before the program has answered: it does not come after all", rig.Bar.Stage, BarStage.Hidden);

        foreach (var action in TextActions.All) rig.Options.Switch(action.Id, action.Id == "link");
        rig.Summon();
        Check("no action fits: it says so", rig.Bar is { Stage: BarStage.Telling, IsTrouble: true });
        rig.Bar.Close();
        _ = rig.Bar.RunAsync(TextActions.Find("upper")!, rig.Window.Target.Window);
        rig.Settle();
        Is("an action from the palette, without the bar", rig.Window.Text, "HELLO WORLD");
        (rig.Window.From, rig.Window.Length) = (0, 5);
        _ = rig.Bar.RunAsync(TextActions.Find("upper")!, rig.Window.Target.Window);
        rig.Settle();
        Is("and again: it is like that already", rig.Bar.Title, "It is like that already.");

        var many = new Rig(string.Concat(Enumerable.Repeat("word ", 5000))) { Window = { Editable = false } }.Summon();
        many.Do("UPPER CASE");
        Check("a long text is shown in part, and copied whole", many.Bar.Detail.Length == BarControl.LongestShown + 1);
        many.Do("Copy");
        Is("all of it", many.Pc.ClipText?.Length, 25000);
    }
}
