// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.Automations.Tests;

/// <summary>The page, the editor and the list of commands, worked the way a screen reader and a keyboard do.</summary>
internal static partial class Checks
{
    /// <summary>In a window that is never shown, because a page only follows along while it is in one.</summary>
    private sealed class Held : IDisposable
    {
        private readonly HwndSource _window;

        internal Held(FrameworkElement page)
        {
            _window = new HwndSource(new HwndSourceParameters("checks", 800, 900) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 })
            {
                RootVisual = new Border { Child = page },
            };
            Pump();
        }

        internal FrameworkElement Root => (FrameworkElement)_window.RootVisual;

        internal UIElement? Focused => FocusManager.GetFocusedElement(FocusManager.GetFocusScope(Root)) as UIElement;

        internal PresentationSource Source => _window;

        public void Dispose() => _window.Dispose();
    }

    private static void PageChecks()
    {
        using var bench = new Bench();
        bench.Host.Stop(bench.Module);
        var page = (AutomationsView)bench.Module.CreateWorkspaceView();
        using var held = new Held(page);
        Check("off, the page says so", Texts(page).Exists(t => t.StartsWith("This is switched off", StringComparison.Ordinal)));
        Check("and that there are no rules yet", Texts(page).Exists(t => t.StartsWith("None yet.", StringComparison.Ordinal)));

        Press(page, "Add Unplugged");
        Check("a ready-made rule is added, switched off", bench.Module.Store.Rules is [{ Name: "Unplugged", On: false }]);
        Check("and the page says that it was", Texts(page).Contains("Unplugged is added to your rules, switched off."));
        Press(page, "Delete: Unplugged");
        Is("Delete asks to be pressed again", bench.Module.Store.Rules.Count, 1);
        Press(page, "Keep: Unplugged");
        Press(page, "Delete: Unplugged");
        Press(page, "Delete for good: Unplugged");
        Is("and then deletes", bench.Module.Store.Rules.Count, 0);

        bench.Host.Start(bench.Module);
        Pump();
        Check("switched on, the page no longer says it is off", !Texts(page).Exists(t => t.StartsWith("This is switched off", StringComparison.Ordinal)));

        var rule = bench.Add(Happening.Unlocked);
        rule = rule with { Name = "Evening" };
        bench.Module.Put(rule);
        bench.Add(Happening.Unplugged, Bench.Dark);
        Pump();
        Check("a rule is on the page as a sentence, and as not run yet", Texts(page).Contains("When this PC is unlocked, light the lamp.") && Texts(page).Contains("Has not run yet."));
        bench.Pc.Say(Source.Unlock);
        Pump();
        Check("it says so when it runs", Texts(page).Contains("Last today at 12:00. Done."), string.Join(" | ", Texts(page)));
        bench.Lit();
        Press(page, "Try it now: Evening");
        Check("Try it now runs it and says what happened", bench.Lit() == 1 && Texts(page).Contains("Evening: Last today at 12:00. Tried by hand. Done."), string.Join(" | ", Texts(page)));

        Toggle(Controls(page).OfType<CheckBox>().Single(c => NameOf(c) == "Evening"));
        Pump();
        Check("the switch, turned by a screen reader, switches it off", !bench.Module.Store.Find(rule.Id)!.On);
        Toggle(Controls(page).OfType<CheckBox>().Single(c => NameOf(c) == "Evening"));
        Pump();
        Check("and on", bench.Module.Store.Find(rule.Id)!.On);

        bench.Host.Stop(bench.Lamp);
        Pump();
        Check("another module switched off is said on the row", Texts(page).Exists(t => t.StartsWith("Does nothing for now. “Light the lamp” needs Lamp", StringComparison.Ordinal)));
        bench.Host.Start(bench.Lamp);

        NamesAreGood("the page", page);

        page.Edit(null);
        Pump();
        Check("New rule opens the editor in the same place", page.Editor is not null && !page.IsHoldingWork);
        page.Editor!.Kind.SelectedIndex = 5;
        Check("and what is half written is not thrown away", page.IsHoldingWork);
        Press(page, "Cancel, and keep the rule as it was");
        Check("Cancel goes back to the list, on New rule", page.Editor is null && bench.Module.Store.Rules.Count == 2 && held.Focused is Button { Tag: "new" }, $"{held.Focused}");

        var elsewhere = System.IO.File.ReadAllText(RuleStore.FilePath);
        bench.Host.Stop(bench.Module);
        bench.Add(Happening.Woke, Bench.Opens(@"C:\Files\a.txt"));
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(RuleStore.FilePath))!.AsObject();
        json.Remove("seen");
        System.IO.File.WriteAllText(RuleStore.FilePath, json.ToJsonString());
        bench.Module.ReadAgain();
        bench.Host.Start(bench.Module);
        var again = (AutomationsView)bench.Module.CreateWorkspaceView();
        using var heldAgain = new Held(again);
        const string From = "When this PC wakes up, open a.txt";
        Check("a rule from elsewhere cannot be tried", !Controls(again).OfType<Button>().Single(b => NameOf(b) == $"Try it now: {From}").IsEnabled);
        Press(again, $"Allow on this PC: {From}");
        Check("until it is allowed on the page", bench.Module.Store.Rules.All(bench.Module.Store.IsAllowed) &&
            Controls(again).OfType<Button>().Single(b => NameOf(b) == $"Try it now: {From}").IsEnabled);
        Check("(the file was there)", elsewhere.Length > 0);

        var settings = (DependencyObject)bench.Module.CreateSettingsView();
        Check("the settings say that a rule never answers a question for you", Texts(settings).Exists(t => t.StartsWith("It never answers a question for you.", StringComparison.Ordinal)));
    }

    private static void PickerChecks()
    {
        var power = new FakeModule("power", "Battery mode").With("power.battery-mode", "Turn battery mode off");
        var clip = new FakeModule("clip", "Clipboard").With("clip.forget", "Forget everything", confirm: "Sure?").With("clip.next", "Paste the next one", keywords: "stack queue");
        var asleep = new FakeModule("asleep", "Asleep").With("asleep.do", "Do nothing");
        using var bench = new Bench(power, clip, asleep);
        bench.Host.Stop(asleep);
        bench.Add(Happening.Unlocked);

        CommandChoice? chosen = null;
        var back = false;
        var picker = new CommandPicker(bench.Module.Others, choice =>
        {
            chosen = choice;
            back = choice is null;
        });
        using var held = new Held(picker);

        Is("both of a pair can be chosen, and not this module's own", string.Join(",", picker.Shown.Select(c => c.Title)),
            "Light the lamp,Put the lamp out,Turn battery mode on,Turn battery mode off,Paste the next one");
        Check("what Islet asks about is left out, and said to be", Texts(picker).Exists(t => t.Contains("asks before", StringComparison.Ordinal) && t.Contains("Forget everything", StringComparison.Ordinal)));
        Check("so are the modules that are off", Texts(picker).Exists(t => t.Contains("switched off now: Asleep", StringComparison.Ordinal)));
        Check("how many there are is said", Texts(picker).Contains("5 commands."));

        picker.Typed.Text = "lamp out";
        Is("typing narrows it, whichever words", string.Join(",", picker.Shown.Select(c => c.Title)), "Put the lamp out");
        picker.Typed.Text = "queue";
        Is("by the other words a command has too", string.Join(",", picker.Shown.Select(c => c.Title)), "Paste the next one");
        picker.Typed.Text = "xyzzy";
        Check("nothing found is said", picker.Shown.Count == 0 && Texts(picker).Contains("Nothing matches that."));
        Key_(picker.Typed, Key.Enter);
        Check("and Enter then chooses nothing", chosen is null && !back);

        picker.Typed.Text = "battery mode on";
        Key_(picker.Typed, Key.Enter);
        Check("Enter takes the first", chosen is { Id: "power.battery-mode", Title: "Turn battery mode on", Module: "power" });

        picker.Typed.Text = "lamp";
        Key_(picker.Typed, Key.Down);
        Check("the down arrow goes to the list", held.Focused is ListBoxItem { Tag: CommandChoice { Title: "Light the lamp" } }, $"{held.Focused}");
        var list = Below(picker).OfType<ListBox>().Single();
        list.SelectedIndex = 1;
        Key_(list, Key.Enter);
        Check("and Enter there takes the chosen one", chosen is { Title: "Put the lamp out" });
        list.SelectedIndex = 0;
        Key_(list, Key.Up);
        Check("up from the first goes back to the words", held.Focused == picker.Typed);
        Key_(picker.Typed, Key.Escape);
        Check("Escape goes back", back);
        NamesAreGood("the list of commands", picker);
        Check("each line has a name with its module in it", picker.Shown.Count > 0 && list.Items.OfType<ListBoxItem>().All(i => System.Windows.Automation.AutomationProperties.GetName(i).Contains("Lamp", StringComparison.Ordinal)));

        void Key_(UIElement on, Key key) => on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, held.Source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static void EditorChecks()
    {
        using var bench = new Bench();
        bench.Pc.StartApp("code.exe");
        bench.Pc.Monitors = [.. bench.Pc.Monitors, new("DELL", "Dell")];
        Rule? saved = null;
        var closed = 0;
        RuleEditor editor = null!;
        Held held = null!;
        Open(null);

        foreach (var on in Enum.GetValues<Happening>())
        {
            editor.Kind.SelectedIndex = (int)on;
            NamesAreGood($"“{Wording.Kind(on)}”", editor);
        }

        editor.Kind.SelectedIndex = (int)Happening.TimeOfDay;
        editor.Save();
        Check("nothing to do yet is said, and not saved", closed == 0 && editor.Wrong == "Add at least one thing for it to do.", editor.Wrong);

        Press(editor, "Add something Islet can do");
        Check("the list of commands opens in place of the rule", editor.Picker is not null && !Visible(editor.Kind));
        editor.Picker!.Typed.Text = "light";
        editor.Picker.Choose();
        Pump();
        Check("and the chosen one is the first step", editor.Picker is null && Visible(editor.Kind) && editor.Sentence == "At 09:00 every day, light the lamp.", editor.Sentence);

        Field("Time of day").Text = "7.15pm";
        Check("the sentence follows the time", editor.Sentence == "At 19:15 every day, light the lamp.", editor.Sentence);
        Field("Time of day").Text = "teatime";
        Check("a time that makes no sense says how to write one", Texts(editor).Contains("Try 9:30, 17:00 or 5pm."));
        editor.Save();
        Check("and is not saved as something else", closed == 0 && editor.Wrong.StartsWith("The time of day cannot be read.", StringComparison.Ordinal));
        Check("with the cursor back in it", held.Focused == Field("Time of day"));
        Field("Time of day").Text = "19:15";
        Toggle(Tick("Set it off on Saturday"));
        Toggle(Tick("Set it off on Sunday"));
        Check("days ticked by a screen reader", editor.Sentence == "At 19:15 at the weekend, light the lamp.", editor.Sentence);

        Field("From this time").Text = "9";
        editor.Save();
        Check("half a pair of times is not saved", closed == 0 && editor.Wrong.Contains("both of the times", StringComparison.Ordinal));
        Field("Until this time").Text = "17:30";
        Pick("Only on battery or plugged in", "Only on battery");
        Pick("Only while this app is running", "Notepad");
        Check("the conditions are in the sentence", editor.Sentence ==
            "At 19:15 at the weekend, if it is on battery, it is between 09:00 and 17:30 and Notepad is running, light the lamp.", editor.Sentence);

        Press(editor, "Show a notice");
        editor.Save();
        Check("an empty notice is not saved", closed == 0 && editor.Wrong.StartsWith("Step 2 is a notice with nothing in it", StringComparison.Ordinal), editor.Wrong);
        Field("What the notice says").Text = "Done";
        Pick("Wait before step 2", "After 10 seconds");
        Check("a wait goes before its step", editor.Sentence.EndsWith("light the lamp and 10 seconds later say “Done”.", StringComparison.Ordinal), editor.Sentence);
        Press(editor, "Move step 2 up");
        Check("a step moves up, with its wait", editor.Sentence.EndsWith(", 10 seconds later say “Done” and light the lamp.", StringComparison.Ordinal), editor.Sentence);
        Check("and the keyboard goes with it", held.Focused is Button { Tag: "down 0" }, $"{(held.Focused as FrameworkElement)?.Tag}");

        bench.Opener.Problems[@"C:\Files\setup.msi"] = Opener.Installs;
        editor.AddPath(@"C:\Files\setup.msi");
        Check("a file a rule would refuse is refused here, with the reason", editor.Wrong.StartsWith("setup.msi cannot be used.", StringComparison.Ordinal), editor.Wrong);
        editor.AddPath(@"C:\Files\a.txt");
        Pump();
        Check("another is added", editor.Sentence.EndsWith("light the lamp and open a.txt.", StringComparison.Ordinal), editor.Sentence);
        Press(editor, "Remove step 1");
        NamesAreGood("the whole editor", editor);

        Field("Name of the rule").Text = "  Weekend \t evening ";
        editor.Save();
        Check("saved, on, with its name tidied", closed == 1 && saved is { On: true, Name: "Weekend   evening" or "Weekend \t evening" } && saved.Do.Count == 2, saved?.Name);

        var before = saved!;
        Open(before);
        Check("opened again, nothing has changed", !editor.HasChanges && editor.Sentence == Wording.Sentence(before), editor.Sentence);
        editor.Save();
        Check("and saving it gives the same rule", saved!.Id == before.Id && Wording.Sentence(saved) == Wording.Sentence(before) && saved.Do.SequenceEqual(before.Do));

        // Values that are in none of the lists, from a file or another PC.
        foreach (var odd in new[]
        {
            new Trigger { On = Happening.BatteryBelow, Number = 37 },
            new Trigger { On = Happening.Idle, Number = 7 },
            new Trigger { On = Happening.AppStarts, Key = "strange.exe", Name = "Strange" },
            new Trigger { On = Happening.MonitorConnected, Key = "GONE", Name = "Old monitor" },
            new Trigger { On = Happening.SoundDeviceGoes, Key = "GONE", Name = "Old headset" },
            new Trigger { On = Happening.WifiJoined, Key = "Café", Name = "Café" },
        })
        {
            var rule = new Rule { When = odd, If = new Conditions { App = "odd.exe", AppName = "Odd" }, Do = [Bench.Light with { Wait = 77 }] }.Tidied();
            Open(rule);
            editor.Save();
            Check($"kept as it was: {Wording.Sentence(rule)}", !editor.HasChanges && saved!.When == rule.When with { Days = saved.When.Days } && saved.If.App == "odd.exe" && saved.Do[0].Wait == 77, Wording.Sentence(saved!));
        }

        Open(null);
        editor.Kind.SelectedIndex = (int)Happening.AppStarts;
        Press(editor, "Show a notice");
        Field("What the notice says").Text = "Hi";
        editor.Save();
        Check("an app has to be chosen", editor.Wrong == "Choose which app sets it off.", editor.Wrong);
        Pick("Which app sets it off", "Notepad");
        editor.Save();
        Check("then it is", saved!.When is { Key: "notepad.exe", Name: "Notepad" });

        Open(null);
        editor.Kind.SelectedIndex = (int)Happening.MonitorConnected;
        Pick("Which monitor", "Dell");
        Check("a monitor by its name", editor.Sentence.StartsWith("When Dell is connected", StringComparison.Ordinal), editor.Sentence);
        for (var i = 0; i < Rule.MostSteps; i++) Press(editor, "Show a notice");
        Check("no more steps than there can be", Controls(editor).OfType<Button>().Where(b => b.Tag is string t && t.StartsWith("add ", StringComparison.Ordinal)).All(b => !b.IsEnabled));
        held.Dispose();

        void Open(Rule? rule)
        {
            held?.Dispose();
            editor = new RuleEditor(bench.Module, rule, result =>
            {
                closed++;
                saved = result;
            });
            held = new Held(editor);
        }

        TextBox Field(string starts) => Controls(editor).OfType<TextBox>().First(b => NameOf(b).StartsWith(starts, StringComparison.Ordinal));

        CheckBox Tick(string name) => Controls(editor).OfType<CheckBox>().Single(b => NameOf(b) == name);

        void Pick(string box, string item)
        {
            var list = Controls(editor).OfType<ComboBox>().Single(b => NameOf(b) == box);
            list.SelectedItem = list.Items.OfType<ComboBoxItem>().Single(i => (string)i.Content == item);
        }
    }

    // ---- the page as a screen reader has it ----

    private static void NamesAreGood(string what, DependencyObject page)
    {
        var shown = Controls(page).Where(Visible).ToList();
        var names = shown.ConvertAll(NameOf);
        var twice = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        Check($"in {what}, every control has a name of its own and can be reached with Tab",
            shown.Count > 0 && names.TrueForAll(n => n.Trim().Length > 0) && twice.Length == 0 &&
            // The stop in a list is the chosen line in it.
            shown.TrueForAll(c => c is ListBox or { Focusable: true, IsTabStop: true }), string.Join(" | ", twice));
    }

    private static void Press(DependencyObject page, string name)
    {
        ((IInvokeProvider)UIElementAutomationPeer
            .CreatePeerForElement(Controls(page).OfType<Button>().Single(b => NameOf(b) == name)).GetPattern(PatternInterface.Invoke)).Invoke();
        Pump();
    }

    private static void Toggle(CheckBox box) =>
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(box).GetPattern(PatternInterface.Toggle)).Toggle();

    private static string NameOf(Control control) => UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() ?? "";

    private static bool Visible(DependencyObject from)
    {
        for (var at = from; at is not null; at = LogicalTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    private static List<string> Texts(DependencyObject from) => [.. Below(from).OfType<TextBlock>().Where(Visible).Select(t => t.Text)];

    private static List<Control> Controls(DependencyObject from) =>
        [.. Below(from).Where(c => c is ComboBox or CheckBox or ButtonBase or TextBox or ListBox).Cast<Control>()];

    private static IEnumerable<DependencyObject> Below(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }
}
