// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.TextTools.Tests;

/// <summary>The module, the page and the two windows, worked the way a screen reader does.</summary>
internal static partial class Checks
{
    private static void ModuleChecks()
    {
        var pc = new PretendPc();
        var window = pc.Add("hello world");
        PretendSpeaker? speaker = null;
        var launched = new List<string>();
        var module = new TextToolsModule { Pc = pc, OpenSpeaker = () => speaker = new PretendSpeaker(), InstalledVoices = static () => [Heera], Launch = launched.Add, ShowsWindows = false };
        Check("off until it is switched on, and offers nothing", !module.EnabledByDefault && !module.Commands().Any() && module.Id == "text-tools");
        module.ReadAloud("nobody hears this");
        Check("off, it reads nothing", speaker is null);

        module.Start();
        module.Start();
        Is("the shortcut", TextToolsModule.Chosen(TextToolsModule.ShowId), new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Alt, 0x4A));
        Check("the others have no key until somebody chooses one", TextToolsModule.Chosen(TextToolsModule.ReadId).IsEmpty && TextToolsModule.Chosen(TextToolsModule.PauseId).IsEmpty);
        var commands = module.Commands().ToList();
        Check("a command for the bar and one for every action", commands.Count == 1 + TextActions.All.Length && commands.TrueForAll(c => c.Id.StartsWith("text-tools.", StringComparison.Ordinal) && c.OpensWindow) && commands.Select(c => c.Id).Distinct().Count() == commands.Count);
        module.Options.Switch("upper", false);
        Check("an action that is not wanted is no command either", module.Commands().All(c => c.Id != "text-tools.do.upper"));
        module.Options.Switch("upper", true);

        pc.Front = pc.Add("the palette");
        _ = module.Commands().Single(c => c.Id == "text-tools.do.upper").Run(new ModuleCommandContext(window.Target.Window));
        Until(() => module.Bar!.Stage != BarStage.Working);
        Is("a command goes back to the window the person was in", window.Text, "HELLO WORLD");
        (window.From, window.Length) = (0, 11);
        _ = module.Commands().Single(c => c.Id == TextToolsModule.ReadId).Run(new ModuleCommandContext(window.Target.Window));
        Until(() => module.Reader!.State == Reading.Reading);
        Check("read aloud", speaker!.Said is [{ Text: "HELLO WORLD" }]);
        Check("while it reads there are commands to pause and to stop", module.Commands().Take(2).Select(c => c.Id).SequenceEqual([TextToolsModule.PauseId, TextToolsModule.StopId]));
        Check("and none of them has any of the text in it", module.Commands().All(c => !(c.Title + c.Subtitle + c.Keywords).Contains("HELLO", StringComparison.OrdinalIgnoreCase)));
        module.SetSpeed(2);
        Check("a new speed is saved, and used at once", TextToolsOptions.Load().Speed == 2 && speaker.Said[^1].Speed == 2);
        module.ReadAloud("Text from another part of Islet.");
        Check("other parts of Islet can have something read", speaker!.Said is [{ Text: "Text from another part of Islet." }]);
        module.OpenSpeechSettings();
        Is("where voices are added", launched[^1], "ms-settings:speech");

        var last = speaker;
        module.Stop();
        Check("off again: quiet, no shortcut, no commands", !last.IsOpen && !module.Commands().Any() && ShortcutRegistry.Shared.Bindings.All(b => !b.Action.Id.StartsWith("text-tools.", StringComparison.Ordinal)));
        module.Dispose();
    }

    /// <summary>In a window that is never shown, because a page only follows along while it is in one.</summary>
    private static HwndSource Hold(FrameworkElement page)
    {
        var held = new HwndSource(new HwndSourceParameters("checks", 800, 900) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = new Border { Child = page } };
        Pump();
        return held;
    }

    private static void PageChecks()
    {
        IReadOnlyList<Voice> installed = [Heera, Zira];
        PretendSpeaker? speaker = null;
        var launched = new List<string>();
        var module = new TextToolsModule { Pc = new PretendPc(), OpenSpeaker = () => speaker = new PretendSpeaker(), InstalledVoices = () => installed, Launch = launched.Add, ShowsWindows = false };
        module.Options.Reset();
        module.Options.Speed = 1;
        var page = (TextToolsSettingsView)module.CreateSettingsView();
        using var held = Hold(page);
        Check("off, the page says so", Texts(page).Exists(t => t.StartsWith("Text Tools is switched off", StringComparison.Ordinal)));
        Check("and nothing can be tried", !Buttons(page).Single(b => Name(b) == "Hear the voice for English").IsEnabled);
        module.Start();
        Pump();
        Check("on, it names the shortcut", Texts(page).Exists(t => t.Contains("Ctrl+Alt+J", StringComparison.Ordinal)), string.Join(" | ", Texts(page).Take(4)));
        Check("a missing Hindi voice is said plainly", Texts(page).Exists(t => t.StartsWith("Hindi: Windows has no voice", StringComparison.Ordinal)));
        Check("it says where it does not work", Texts(page).Exists(t => t.Contains("password boxes", StringComparison.Ordinal) && t.Contains("administrator", StringComparison.Ordinal)));
        Names(page, "the page");

        Push(page, "Move Read aloud up");
        Check("an action moves up, and that is saved", TextToolsOptions.Load().Actions.FindIndex(a => a.Id == "read") == 3 && Ticks(page).FindIndex(c => Name(c) == "Read aloud") == 1 + 3);
        Check("the first cannot go up", !Buttons(page).Single(b => Name(b) == "Move Open the link up").IsEnabled);
        Toggle(Ticks(page).Single(c => Name(c) == "UPPER CASE"));
        Check("a tick made by a screen reader is saved", TextToolsOptions.Load().Chosen.All(a => a.Id != "upper"));
        Push(page, "Bring back all the actions in their first order");
        Check("starting again", TextToolsOptions.Load().Chosen.Select(a => a.Id).SequenceEqual(TextActions.All.Select(a => a.Id)) && Ticks(page).Single(c => Name(c) == "UPPER CASE").IsChecked == true);
        Toggle(Ticks(page).Single(c => Name(c).StartsWith("Show the bar by itself", StringComparison.Ordinal)));
        Check("the bar by itself", TextToolsOptions.Load().ShowByItself);
        Boxes(page).Single(b => Name(b) == "Search the web with").SelectedIndex = 2;
        Boxes(page).Single(b => Name(b) == "Voice for English").SelectedIndex = 1;
        Boxes(page).Single(b => Name(b) == "Speed of reading").SelectedIndex = 4;
        Check("the lists are saved", TextToolsOptions.Load() is { SearchWith: "duckduckgo", Speed: 1.5 } saved && saved.Voices["en"] == "zira");
        Push(page, "Hear the voice for English");
        Check("a voice can be tried", speaker is { Said: [{ Voice.Id: "zira", Speed: 1.5 }] });
        installed = [Heera, Zira, Kalpana];
        using (var again = Hold((FrameworkElement)module.CreateSettingsView()))
            Check("a Hindi voice that was added is there", Boxes(again.RootVisual).Exists(b => Name(b) == "Voice for Hindi"));

        // The two windows, drawn and never shown.
        var notice = new ReadingNotice(module, module.Reader!);
        Check("the control shows the sentence, and who reads it", Texts(notice).Exists(t => t.StartsWith("This is how", StringComparison.Ordinal)) && Texts(notice).Contains("1 of 2") && Texts(notice).Contains("Zira, United States"), string.Join(" | ", Texts(notice)));
        Names(notice, "the control");
        Push(notice, "Pause the reading");
        notice.Refresh();
        Check("it pauses", module.Reader!.State == Reading.Paused && Texts(notice).Contains("Paused"));
        Push(notice, "Speed: 1.5×. Press for the next one.");
        notice.Refresh();
        Check("the speed goes round", module.Options.Speed == 1.75);
        installed = [Heera];
        module.ReadAloud("यह हिन्दी है।");
        notice.Refresh();
        Check("no voice: it says where to add one", Texts(notice).Exists(t => t.Contains("Manage voices", StringComparison.Ordinal)));
        Push(notice, "Open the Speech page of Windows' settings");
        Check("and opens it", launched[^1] == "ms-settings:speech" && module.Reader.State == Reading.Nothing);
        Check("neither window ever takes the keyboard when it opens", !notice.ShowActivated && !notice.ShowInTaskbar && !new BarWindow(module.Bar!).ShowActivated);
        notice.Close();
        module.Stop();

        var rig = new Rig("hello world").Summon();
        var bar = new BarWindow(rig.Bar);
        Names(bar, "the bar");
        Check("each action is a button, and the one the keys are at is named under them", Buttons(bar).Count == rig.Bar.Items.Count && Texts(bar).Contains("Search the web"));
        Check("no button can take the keyboard", Buttons(bar).TrueForAll(b => !b.Focusable));
        rig.Bar.Press(BarKey.Next);
        bar.Mark();
        Check("the name follows the keys", Texts(bar).Contains("Copy as plain text") && !Texts(bar).Contains("Search the web"));
        Push(bar, "Count words and characters");
        rig.Settle();
        bar.Draw();
        Check("the answer", Texts(bar).Contains("2 words"));
        Names(bar, "the answer");
        Push(bar, "Close");
        Is("a click closes it", rig.Bar.Stage, BarStage.Hidden);
        bar.Close();
    }

    private static void Names(DependencyObject from, string where)
    {
        var names = Below(from).Where(static c => c is ComboBox or CheckBox or ButtonBase or TextBox).Cast<Control>().Select(Name).ToList();
        Check($"every control has a name of its own: {where}", names.Count > 0 && names.TrueForAll(static n => n.Trim().Length > 0) && names.Distinct().Count() == names.Count, string.Join(" | ", names));
    }

    private static void Push(DependencyObject from, string name)
    {
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(Buttons(from).Single(b => Name(b) == name)).GetPattern(PatternInterface.Invoke)).Invoke();
        Pump();
    }

    private static void Toggle(CheckBox box) => ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(box).GetPattern(PatternInterface.Toggle)).Toggle();

    private static string Name(Control control) => UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() ?? "";

    private static List<string> Texts(DependencyObject from) => [.. Below(from).OfType<TextBlock>().Select(static t => t.Text)];

    private static List<Button> Buttons(DependencyObject from) => [.. Below(from).OfType<Button>()];

    private static List<CheckBox> Ticks(DependencyObject from) => [.. Below(from).OfType<CheckBox>()];

    private static List<ComboBox> Boxes(DependencyObject from) => [.. Below(from).OfType<ComboBox>()];

    private static IEnumerable<DependencyObject> Below(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Below(child)) yield return deeper;
        }
    }
}
