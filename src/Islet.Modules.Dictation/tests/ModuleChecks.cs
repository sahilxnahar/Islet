// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Islet.Core;
using Islet.Dictation.Worker;

namespace Islet.Modules.Dictation.Tests;

internal static partial class Checks
{
    private sealed class Whole
    {
        internal PretendSpeaker Speech { get; } = new();

        internal PretendMicrophone Microphone { get; } = new();

        internal PretendDesk Desk { get; } = new();

        internal DictationModule Module { get; }

        internal Whole(EngineStore store) => Module = new DictationModule
        {
            Microphone = Microphone, Desk = Desk, OpenSpeech = _ => Speech, OpenStore = () => store, ShowsNotice = false,
        };

        internal List<string> Offered => [.. Module.Commands().Select(c => c.Id)];
    }

    private static void Turn(int milliseconds = 0)
    {
        // Text comes back from another thread, and then waits for its turn here.
        if (milliseconds > 0) Thread.Sleep(milliseconds);
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ContextIdle);
    }

    private static void ModuleChecks()
    {
        Console.WriteLine("The module");

        var asked = PretendServer.Asked.Count;
        var store = Store("module");
        var whole = new Whole(store);
        var module = whole.Module;
        Check("off for a new install, and off it offers nothing", !module.EnabledByDefault && whole.Offered.Count == 0);
        module.Press();
        Check("off, the shortcut opens nothing", whole.Microphone.Opened == 0);

        module.Start();
        Check("without an engine it offers to set itself up, and nothing else", whole.Offered.SequenceEqual(["dictation.set-up"]));
        string? page = null;
        module.Commands().Single().Run(new ModuleCommandContext(IntPtr.Zero, name => page = name));
        Check("which opens its page by name", page == module.Name);
        module.Press();
        Check("without an engine the microphone stays closed, and it says why",
            whole.Microphone.Opened == 0 && module.Dictation is { Stage: Stage.Trouble } && module.Dictation.Message.Contains("Dictation page", StringComparison.Ordinal));
        Check("and it does not download one by itself", PretendServer.Asked.Count == asked && !store.HasAnything);

        store.DownloadAsync().GetAwaiter().GetResult();
        module.Dictation!.Dismiss();
        Check("with one, it offers to start", whole.Offered.SequenceEqual(["dictation.press"]));
        module.Commands().First().Run(new ModuleCommandContext(new IntPtr(4242)));
        Check("while it listens, it offers to finish or cancel", whole.Offered.SequenceEqual(["dictation.press", "dictation.cancel"]) && whole.Microphone.IsOpen);
        whole.Speech.Text = "SECRET WORDS";
        whole.Microphone.Say(2);
        module.Commands().First().Run(default);
        Turn(50);
        Check("finishing types it into the window from before the palette", whole.Desk.Typed.Single() is { Target.Window: 4242, Text: "SECRET WORDS " } && !whole.Microphone.IsOpen);
        Check("and then the last one can be copied, without the list showing what it says",
            whole.Offered.SequenceEqual(["dictation.press", "dictation.copy"]) &&
            module.Commands().All(c => !(c.Title + c.Subtitle + c.Keywords).Contains("SECRET", StringComparison.Ordinal)));
        module.Commands().Last().Run(default);
        Check("copying copies it", whole.Desk.Copied.SequenceEqual(["SECRET WORDS"]));

        module.Options.Save();
        var written = Directory.GetFiles(Log.Directory, "*", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f) is var text && (text.Contains("SECRET", StringComparison.Ordinal) || text.Contains("quick brown", StringComparison.Ordinal)))
            .ToList();
        Check("nothing that was said is in the log or in any other file", written.Count == 0, string.Join(' ', written));
        Check("the log does say that something happened", File.ReadAllText(Log.FilePath).Contains("dictation: 2 s of speech, 12 characters, Typed", StringComparison.Ordinal));

        var shortcuts = ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("dictation.", StringComparison.Ordinal)).ToList();
        Check("there are two shortcuts, and neither has a key", shortcuts.Count == 2 && shortcuts.TrueForAll(s => s.Current.IsEmpty && s.Action.Default.IsEmpty));

        module.Press();
        module.Stop();
        Check("switched off in the middle, the microphone closes and the shortcuts go",
            !whole.Microphone.IsOpen && !ShortcutRegistry.Shared.Bindings.Any(b => b.Action.Id.StartsWith("dictation.", StringComparison.Ordinal)));
        module.Start();
        Check("and it can be switched on again", whole.Offered.SequenceEqual(["dictation.press"]));
        module.RemoveEngine();
        Check("removing the engine ends the speech process first", whole.Speech.Cancelled > 0 && !store.HasAnything);
        module.Dispose();
    }

    private static void PageChecks()
    {
        Console.WriteLine("The page and the notice");
        DictationSettingsView.HasRuntime = static () => true;
        DictationSettingsView.IsMetered = static () => false;

        var store = Store("page");
        var whole = new Whole(store);
        var page = (DictationSettingsView)whole.Module.CreateSettingsView();
        Check("before the download it names both hosts, both sizes and both licences",
            Texts(page).Any(t => t.Contains("example.test", StringComparison.Ordinal) && t.Contains("MIT licence", StringComparison.Ordinal) && t.Contains("OpenMDW 1.1", StringComparison.Ordinal)) &&
            Texts(new DictationSettingsView(new DictationModule())) is var real && real.Any(t => t.Contains("18 MB from github.com", StringComparison.Ordinal) && t.Contains("496 MB from huggingface.co", StringComparison.Ordinal)));
        Check("and says that it is switched off", Texts(page).Any(t => t.StartsWith("Dictation is switched off", StringComparison.Ordinal)));
        Check("opening the page downloads nothing", !store.HasAnything);

        whole.Module.Start();
        page.Refresh();
        Check("switched on, it says that there is no shortcut yet", Texts(page).Any(t => t.StartsWith("There is no shortcut yet", StringComparison.Ordinal)));
        DictationSettingsView.IsMetered = static () => true;
        page.Refresh();
        Check("a connection that is paid for by the megabyte is mentioned", Texts(page).Any(t => t.Contains("by the megabyte", StringComparison.Ordinal)));
        DictationSettingsView.HasRuntime = static () => false;
        page.Refresh();
        Check("so is a missing Visual C++ runtime", Texts(page).Any(t => t.Contains("Visual C++", StringComparison.Ordinal)));
        (DictationSettingsView.HasRuntime, DictationSettingsView.IsMetered) = (static () => true, static () => false);

        Names("before the download");
        Press("Download the speech engine and the model");
        Wait(() => store is { IsReady: true, IsDownloading: false }, 5000);
        page.Refresh();
        Check("the button downloads", store.IsReady && Texts(page).Any(t => t.StartsWith("The speech engine is on this computer", StringComparison.Ordinal)));
        Press("Remove the speech engine and the model");
        Check("removing asks first", store.IsReady && Shown().Any(b => Name(b) == "Keep the speech engine and the model"));
        Names("while it asks");
        Press("Keep the speech engine and the model");
        Check("and can be thought better of", store.IsReady && Shown().All(b => Name(b) != "Yes, remove the speech engine and the model"));
        Press("Remove the speech engine and the model");
        Press("Yes, remove the speech engine and the model");
        Check("or done", !store.HasAnything);

        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(Controls(page).OfType<CheckBox>().Single()).GetPattern(PatternInterface.Toggle)).Toggle();
        Check("a tick made by a screen reader is saved", !DictationOptions.Load().SpaceAfter);
        Controls(page).OfType<ComboBox>().Single().SelectedIndex = Array.IndexOf(DictationOptions.Languages, "hi-IN");
        Check("so is a language", DictationOptions.Load().Language == "hi-IN");
        whole.Module.Stop();

        var rig = new Rig { Desk = { Answer = Delivery.Gone } };
        rig.Dictation.Press();
        var notice = new DictationNotice(rig.Dictation);
        notice.Tick();
        Check("the notice does not say that it is listening before it is", !Texts(notice).Contains("Listening"));
        rig.Microphone.Say(1);
        notice.Tick();
        Check("and then it does, and says how to finish", Texts(notice).Contains("Listening") && Texts(notice).Any(t => t.Contains("Escape cancels", StringComparison.Ordinal)));
        rig.Microphone.Say(2);
        rig.Pass(67);
        notice.Tick();
        Check("and for how long", Texts(notice).Contains("1:07"), string.Join(" | ", Texts(notice)));
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(Controls(notice).OfType<Button>().First()).GetPattern(PatternInterface.Invoke)).Invoke();
        Turn();
        for (var i = 0; i < 1000 && !Controls(notice).OfType<TextBox>().Any(); i++)
        {
            Thread.Sleep(5);
            rig.Settle();
            notice.Refresh();
        }

        Check("text that could not be typed is in it, to copy", Controls(notice).OfType<TextBox>().Single() is { Text: "The quick brown fox", IsReadOnly: true } && Texts(notice).Any(t => t.Contains("has closed", StringComparison.Ordinal)));
        Check("its controls have names", Controls(notice).TrueForAll(c => Name(c).Length > 0));
        Check("it never takes the keyboard when it opens", !notice.ShowActivated && !notice.ShowInTaskbar);
        notice.Close();

        void Names(string when)
        {
            var names = Shown().Select(Name).ToList();
            Check($"every control has a name of its own, {when}", names.TrueForAll(n => n.Trim().Length > 0) && names.Distinct().Count() == names.Count, string.Join(" | ", names));
        }

        List<Control> Shown() => [.. Controls(page).Where(Visible)];

        void Press(string name)
        {
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(Shown().OfType<Button>().Single(b => Name(b) == name)).GetPattern(PatternInterface.Invoke)).Invoke();
            Turn();
        }

        static string Name(Control control) => UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() ?? "";

        static bool Visible(DependencyObject from)
        {
            for (var at = from; at is not null; at = LogicalTreeHelper.GetParent(at))
                if (at is UIElement { Visibility: not Visibility.Visible } and not Window) return false;
            return true;
        }

        static List<string> Texts(DependencyObject from) => [.. Below(from).OfType<TextBlock>().Where(Visible).Select(t => t.Text)];

        static List<Control> Controls(DependencyObject from) => [.. Below(from).Where(c => c is ComboBox or CheckBox or ButtonBase or TextBox).Cast<Control>()];

        static IEnumerable<DependencyObject> Below(DependencyObject from)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
            {
                yield return child;
                foreach (var deeper in Below(child)) yield return deeper;
            }
        }
    }

    /// <summary>What the page promises, held against the programs themselves.</summary>
    private static void PromiseChecks()
    {
        Console.WriteLine("The promises");

        var speech = typeof(Frames).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Check("the speech process has no code that could use the network",
            !speech.Exists(n => n.StartsWith("System.Net", StringComparison.Ordinal) || n.StartsWith("Microsoft.Windows", StringComparison.Ordinal) || n.StartsWith("Islet", StringComparison.Ordinal)), string.Join(' ', speech));

        if (Sources() is not { } folder)
        {
            Check("the source is there to be looked at", false);
            return;
        }

        var files = Directory.GetFiles(folder, "*.cs").Concat(Directory.GetFiles(Path.Combine(folder, "worker"), "*.cs")).ToDictionary(f => Path.GetFileName(f), File.ReadAllText);
        Only("one file opens a connection", "HttpClient(", "Fetch.cs");
        Only("one file opens the microphone", "1CB9AD4C-DBFA-4c32-B178-C2F568A703B2", "Microphone.cs");
        Only("one file types", "SendInput(", "Desk.cs");
        Only("one file uses the clipboard, and marks what it puts there", "Clipboard.", "Desk.cs");
        Check("nothing that was said is ever handed to the log",
            files.Values.SelectMany(t => t.Split('\n')).Where(l => l.Contains("Log.Write(", StringComparison.Ordinal)).All(l =>
                !l.Contains("{text}", StringComparison.Ordinal) && !l.Contains("{Text}", StringComparison.Ordinal) && !l.Contains("ex.Message}", StringComparison.Ordinal) || l.Contains("no text, {ex.Message}", StringComparison.Ordinal)));
        Check("no control listens for Click where a screen reader needs Checked", files.Values.All(t => !t.Contains("CheckBox", StringComparison.Ordinal) || !t.Contains(".Click +=", StringComparison.Ordinal)));

        void Only(string what, string word, string where)
        {
            var found = files.Where(f => f.Value.Contains(word, StringComparison.Ordinal)).Select(f => f.Key).ToList();
            Check(what, found.SequenceEqual([where]), string.Join(' ', found));
        }

        static string? Sources()
        {
            for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
                if (File.Exists(Path.Combine(at.FullName, "DictationModule.cs"))) return at.FullName;
            return null;
        }
    }
}
