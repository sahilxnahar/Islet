// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Islet.Core;
using static Islet.App.Tests.Program;
using static Islet.Core.Languages.Words;

namespace Islet.App.Tests;

/// <summary>
/// The window in the made-up language, in which everything that can be translated is
/// between brackets. What matters here is that nothing is found or remembered by a name
/// that is then no longer the same.
/// </summary>
internal static class LanguageChecks
{
    internal static void Choose()
    {
        Directory.CreateDirectory(Log.Directory);
        File.WriteAllText(Path.Combine(Log.Directory, "language.json"), """{ "Language": "qps-ploc" }""");
    }

    internal static void Run()
    {
        Theme.Options.Favourites = [];
        Theme.Options.OpenGroups = ["pc"];
        Theme.Options.NarrowSidebar = false;

        var settings = new Settings();
        var host = ModuleList.Create(settings);
        var window = Stage.Show(new MainWindow(settings, host));
        Application.Current.MainWindow = window;
        Stage.Settle();

        // ---- the sidebar
        var own = Sidebar.Rows(window).Select(r => (string)r.Content).Where(t => host.Modules.All(m => m.Name != t)).ToList();
        Check(own.Count == 4 && own.All(Translated), "the window's own pages are translated: " + string.Join(" ", own));
        var headings = Sidebar.Headings(window);
        Check(headings.All(h => Translated((string)h.Content)), "and so are the headings");
        Check(headings.Single(h => h.IsChecked == true && !ReferenceEquals(h, headings[0])).Content is string open && open == ModuleCatalogue.GroupOf("machine").Name, "a heading left open is still open in another language");
        headings.Single(h => (string)h.Content == ModuleCatalogue.GroupOf("pomodoro").Name).IsChecked = true;
        Check(ThemeOptions.Load().OpenGroups.SequenceEqual(["pc", "focus"]), "and one opened now is written down by its id");

        // ---- finding pages
        foreach (var (id, title) in ((string, string)[])[("settings", own[3]), ("features", own[1]), ("home", own[0]), ("shortcuts", own[2])])
        {
            window.Reveal(id);
            Check(Title() == title, $"the id '{id}' opens {title}");
        }

        window.Reveal(own[3]);
        Check(Title() == own[3], "and so does the translated title, which is what the palette sends");
        window.Reveal("Home");
        Check(Title() == own[3], "a title in English is the name of nothing here, and changes nothing");
        var focus = host.Modules.First(m => m.Id == "pomodoro");
        window.Reveal(focus.Name);
        Check(Translated(focus.Name) && Title() == focus.Name, "a module that is translated still finds its page by its name");
        var search = (TextBox)window.FindName("SearchBox");
        search.Text = "webcam";
        Stage.Settle();
        Check(Sidebar.Rows(window).Any(r => r.IsVisible && (string)r.Content == host.Modules.First(m => m.Id == "camera").Name), "and the English search words still work");
        search.Clear();

        // ---- Features
        window.Reveal("features");
        Stage.Wait(600);
        var page = (FeaturesPage)((ContentPresenter)window.FindName("PageHost")).Content;
        Stage.Under<RadioButton>(page).First(b => (string)b.Content == Setups.All[0].Name).IsChecked = true;
        Stage.Settle();
        var modules = host.Modules.SelectMany(m => (string?[])[m.Name, ModuleCatalogue.Sentence(m), m.UnavailableReason]).ToHashSet();
        var left = English(page).Where(t => !modules.Contains(t)).ToList();
        Check(left.Count == 0, "nothing the Features page says itself is left in English" + (left.Count == 0 ? "" : ": " + string.Join("; ", left)));

        var sound = Stage.Under<RadioButton>(page).First(b => (string)b.Content == ModuleCatalogue.GroupOf("mixer").Name);
        sound.IsChecked = true;
        Stage.Settle();
        var cards = Stage.Under<CheckBox>(page).Count(c => c.IsVisible);
        Check(cards == host.Modules.Count(m => ModuleCatalogue.GroupOf(m.Id).Id == "sound"), $"and its filter still filters ({cards})");

        // ---- the other two pages with new text on them
        window.Reveal("home");
        Stage.Wait(1500);
        var home = (HomePage)((ContentPresenter)window.FindName("PageHost")).Content;
        Note("still in English on Home: " + string.Join("; ", English(home)));
        Check(((string[])["NothingRunning", "NothingPinned", "MemNote"]).All(n => Translated(((TextBlock)home.FindName(n)).Text)), "Home says what is running and pinned in the language");
        window.Hide();
        var welcome = Stage.Show(new WelcomeWindow(new Settings(), null));
        Stage.Under<RadioButton>(welcome).First(b => (string)b.Content == Setups.All[0].Name).IsChecked = true;
        Stage.Settle();
        Check(English(welcome).Count == 0, "and nothing in the welcome window is left in English: " + string.Join("; ", English(welcome)));
        welcome.Close();

        // ---- what is running, which is read from what the commands say
        Sentences();
        foreach (var held in (bool[])[false, true])
        {
            var pretend = new ModuleHost();
            pretend.Register(new PretendOffering("pomodoro", "Focus timer", () =>
            [
                HomeChecks.Command("pomodoro.toggle", held ? Tr("Carry on with the focus block") : Tr("Pause the focus block"), "", () => { }),
                HomeChecks.Command("pomodoro.stop", Tr("Stop the focus timer"), "", () => { }),
            ]));
            pretend.Start(pretend.Modules[0]);
            var row = RunningNow.Read(pretend, settings, _ => { }).Single();
            Check(row.Title == (held ? Tr("Focus timer, paused") : Tr("Focus timer")) && row.Actions[0].Label == (held ? Tr("Go on") : Tr("Pause")), $"a translated focus timer that is {(held ? "paused" : "running")} is shown as that");
        }

        string Title() => ((TextBlock)window.FindName("PageTitle")).Text;
    }

    /// <summary>
    /// Home tells some things that are on from things that are off by a sentence of the
    /// module's. Reworded there, it would be silently wrong here.
    /// </summary>
    private static void Sentences()
    {
        var src = Path.GetFullPath(Path.Combine(Here(), "..", ".."));
        foreach (var (module, sentence) in ((string, string)[])
                 [("Capture", "Pause recording"), ("Pomodoro", "Pause the focus block"), ("Timers", "Pause the stopwatch"), ("Power", "Turn battery mode off"), ("Watch", "Stop watching")])
        {
            Check(Directory.EnumerateFiles(Path.Combine(src, "Islet.Modules." + module), "*.cs").Any(f => File.ReadAllText(f).Contains($"\"{sentence}\"", StringComparison.Ordinal))
                && File.ReadAllText(Path.Combine(src, "Islet.App", "RunningNow.cs")).Contains($"\"{sentence}\"", StringComparison.Ordinal), $"{module} still says '{sentence}', which Home goes by");
        }
    }

    private static List<string> English(DependencyObject root) =>
        [.. Stage.Under<TextBlock>(root).Where(t => t.IsVisible && t.Text.Any(char.IsAsciiLetter) && !Translated(t.Text)).Select(t => t.Text).Distinct()];

    private static bool Translated(string text) => text.StartsWith('[') && text.EndsWith(']');

    private static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
}
