// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Islet.Core;
using static Islet.App.Tests.Program;

namespace Islet.App.Tests;

/// <summary>The sidebar of the real window, as the checks and the pictures use it.</summary>
internal static class Sidebar
{
    internal static List<RadioButton> Rows(MainWindow window) =>
    [
        .. Under((StackPanel)window.FindName("TopRows")),
        .. Under((StackPanel)window.FindName("NavList")),
        .. Under((StackPanel)window.FindName("BottomRows")),
    ];

    /// <summary>By what holds what and not by what is drawn: rows under a closed heading are not drawn.</summary>
    private static IEnumerable<RadioButton> Under(StackPanel panel) => panel.Children.Cast<UIElement>()
        .SelectMany(c => c is StackPanel inner ? Under(inner) : c is RadioButton row ? [row] : []);

    internal static List<GroupHeading> Headings(MainWindow window) => [.. ((StackPanel)window.FindName("NavList")).Children.OfType<GroupHeading>()];

    internal static RadioButton Row(MainWindow window, string title) => Rows(window).First(r => (string)r.Content == title);

    internal static void Go(MainWindow window, string title)
    {
        Row(window, title).IsChecked = true;
        Stage.Settle();
    }
}

internal static class SidebarChecks
{
    internal static void Run()
    {
        Theme.Options.Favourites = [];
        Theme.Options.OpenGroups = [];
        Theme.Options.NarrowSidebar = false;

        var window = Make(out var modules);
        var search = (TextBox)window.FindName("SearchBox");
        var pin = (ToggleButton)window.FindName("PinSwitch");
        var narrow = (ToggleButton)window.FindName("NarrowSwitch");

        // ---- headings
        Check(Sidebar.Rows(window).Count == modules.Count + 4, "every module has a row, with Home, Features, Shortcuts and Settings");
        Check(Seen(window).Count == 4 && Visible(window).Count == ModuleCatalogue.Groups.Count(g => modules.Any(m => ModuleCatalogue.GroupOf(m.Id) == g)), $"to begin with the headings are closed: {Seen(window).Count + Visible(window).Count} things to look at");
        Heading("Focus and time").IsChecked = true;
        Stage.Settle();
        Check(Shown("Pomodoro"), "a heading opens");
        Check(ThemeOptions.Load().OpenGroups.SequenceEqual(["focus"]), "and is remembered, by an id and not by what it is called");

        var peer = UIElementAutomationPeer.CreatePeerForElement(Heading("This PC"));
        var fold = (IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse)!;
        Check(peer.GetName() == "This PC" && fold.ExpandCollapseState == ExpandCollapseState.Collapsed, "a screen reader is told a heading's name, and that it is closed");
        fold.Expand();
        Stage.Settle();
        Check(Shown("This machine") && fold.ExpandCollapseState == ExpandCollapseState.Expanded, "and can open it");
        fold.Collapse();

        // ---- opening pages
        window.Reveal("Battery mode and dark theme");
        Stage.Settle();
        Check(Title() == "Battery mode and dark theme" && Shown("Battery mode and dark theme"), "Reveal opens a page and the heading it is under");
        Check(!ThemeOptions.Load().OpenGroups.Contains("pc"), "without remembering that as something the person did");
        window.Reveal("timers");
        Stage.Settle();
        Check(Title() == "Timers and reminders", "it takes the id of a module");
        window.Reveal("settings");
        Check(Title() == "Settings", "and the id of a page that belongs to none");
        window.Reveal("battery MODE and dark theme");
        Check(Title() == "Battery mode and dark theme", "and still a title, which is what the modules and the palette send");
        var titles = Sidebar.Rows(window).Select(r => (string)r.Content).ToList();
        var ids = Sidebar.Rows(window).Select(r => AutomationProperties.GetAutomationId(r)["page.".Length..]).ToList();
        Check(ids.Distinct().Count() == ids.Count && titles.Distinct(StringComparer.OrdinalIgnoreCase).Count() == titles.Count, "no two pages share an id, or a title");
        Check(ids.Select((id, i) => (id, i)).All(p => titles.FindIndex(t => t == p.id) is var at && (at < 0 || at == p.i)), "and no id is the title of another page");
        window.Reveal("nothing by this name");
        Check(Title() == "Battery mode and dark theme", "a name that is not there changes nothing");

        // ---- pins
        Check(pin.IsVisible && pin.IsChecked == false && AutomationProperties.GetName(pin) == "Pin Battery mode and dark theme to favourites", "the pin beside the title says what it pins");
        pin.IsChecked = true;
        Stage.Settle();
        Check(ThemeOptions.Load().Favourites.SequenceEqual(["power"]) && Under("Favourites").SequenceEqual(["Battery mode and dark theme"]), "a pinned page goes under Favourites, and is remembered");
        Check(Sidebar.Rows(window).Count == modules.Count + 4, "and is not in the list twice");
        window.Reveal("Home");
        Check(!pin.IsVisible, "Home cannot be pinned");
        window.Reveal("Pomodoro");
        pin.IsChecked = true;
        Check(Under("Favourites").SequenceEqual(["Battery mode and dark theme", "Pomodoro"]), "they stay in the order they were pinned");
        pin.IsChecked = false;
        Check(Under("Favourites").SequenceEqual(["Battery mode and dark theme"]) && Under("Focus and time").Contains("Pomodoro"), "unpinned, it goes back where it was");

        // ---- search
        Heading("Focus and time").IsChecked = false;
        search.Text = "screenshot";
        Stage.Settle();
        Check(Shown("Screenshots and screen recording") || Seen(window).Count > 0, "search looks under closed headings too: " + string.Join(", ", Seen(window)));
        foreach (var (word, page) in ((string, string)[])[("volume", "Volume mixer"), ("notch", "Dynamic Island"), ("wifi", "Connection"), ("snippets", "Text replacements"), ("webcam", "Camera preview"), ("countdown", "Timers and reminders")])
        {
            search.Text = word;
            Stage.Settle();
            Check(Shown(page), $"'{word}' finds {page}");
        }

        search.Text = "zzzz";
        Stage.Settle();
        Check(Seen(window).Count == 0 && ((TextBlock)window.FindName("NothingFound")).IsVisible, "a word for nothing says so");
        search.Clear();
        Stage.Settle();
        Check(!Shown("Pomodoro") && Heading("Focus and time").IsChecked == false, "clearing it puts the sidebar back as it was");

        // ---- keys. The window is never brought to the front, so the keyboard is given to
        // it only as far as WPF is concerned.
        Heading("Focus and time").IsChecked = false;
        Heading("This PC").IsChecked = false;
        Heading("On screen").IsChecked = false;
        Stage.Settle();
        if (Sidebar.Row(window, "Home").Focus() && Keyboard.FocusedElement == Sidebar.Row(window, "Home"))
        {
            Press(Key.Down);
            Check(At() == "Features", "Down goes to the next row");
            Press(Key.Down);
            Check(At() == "Favourites", "and from the rows at the top into the list");
            Press(Key.Down);
            Press(Key.Down);
            Check(At() == "On screen", "through what is pinned to the first heading");
            Press(Key.Right);
            Stage.Settle();
            Check(Heading("On screen").IsChecked == true, "Right opens a heading");
            Press(Key.Right);
            Check(At() == Under("On screen")[0], "and then goes into it");
            Press(Key.Enter);
            Check(Title() == Under("On screen")[0], "Enter opens the page");
            Press(Key.Left);
            Check(At() == "On screen", "Left goes to the heading");
            Press(Key.Left);
            Check(Heading("On screen").IsChecked == false, "and then closes it");
            Press(Key.End);
            Check(At() == "Settings", "End goes to the last");
            Press(Key.Home);
            Check(At() == "Home", "and Home to the first");
            Press(Key.W);
            Check(At() == "Windows and input", "a letter goes to what starts with it");
        }
        else
        {
            Note("Windows would not let the hidden window have the keyboard, so the arrow keys were not checked.");
        }

        // ---- icons only
        narrow.IsChecked = true;
        Stage.Settle();
        var column = (ColumnDefinition)window.FindName("SidebarColumn");
        Check(column.ActualWidth == 60 && ThemeOptions.Load().NarrowSidebar, "icons only, and remembered");
        Check(!search.IsVisible && ((Button)window.FindName("SearchButton")).IsVisible, "there is a button in place of the search box");
        Check(Sidebar.Row(window, "Home").ToolTip as string == "Home" && Heading("This PC").ToolTip as string == "This PC", "resting on an icon says what it is");
        Check(UIElementAutomationPeer.CreatePeerForElement(Sidebar.Row(window, "Home")).GetName() == "Home", "and so does a screen reader");
        ((Button)window.FindName("SearchButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Stage.Settle();
        Check(search.IsVisible && column.ActualWidth == 232, "searching makes room for the names");
        narrow.IsChecked = false;
        Stage.Settle();
        Check(column.ActualWidth == 232 && !ThemeOptions.Load().NarrowSidebar, "and wide again");

        // ---- names
        var unnamed = Unnamed(window);
        Check(unnamed.Count == 0, "everything that can be pressed has a name" + (unnamed.Count == 0 ? "" : ": " + string.Join(", ", unnamed)));

        // ---- the next time
        window.Hide();
        Theme.Options.Favourites = ["power", "gone-module"];
        Theme.Options.OpenGroups = ["sound"];
        var again = Make(out _);
        window = again;
        Check(Heading("Sound and picture").IsChecked == true && Heading("On screen").IsChecked == false && Under("Favourites").SequenceEqual(["Battery mode and dark theme"]), "a new window is arranged the same way, and a pin for a module that has gone does no harm");
        Check(Theme.Options.Favourites.Contains("gone-module"), "and is kept, in case it comes back");

        // ---- small, and enlarged. 200% on a 1920 screen is a window of at most 960 by 540.
        foreach (var (w, h) in ((double, double)[])[(window.MinWidth, window.MinHeight), (960, 540)])
        {
            window.Width = w;
            window.Height = h;
            Stage.Settle();
            var host = (FrameworkElement)window.FindName("PageHost");
            Check(Sidebar.Row(window, "Settings").IsVisible && host.ActualWidth > 400 && host.ActualHeight > 200 && Fits(window, Sidebar.Row(window, "Settings")), $"at {w} by {h} the last row is on screen and the page has {host.ActualWidth:0} by {host.ActualHeight:0}");
        }

        window.Hide();

        GroupHeading Heading(string name) => Sidebar.Headings(window).First(x => (string)x.Content == name);
        bool Shown(string title) => Sidebar.Row(window, title).IsVisible;
        string Title() => ((TextBlock)window.FindName("PageTitle")).Text;
        string At() => (Keyboard.FocusedElement as ToggleButton)?.Content as string ?? "nowhere";
        List<string> Under(string name)
        {
            var list = (StackPanel)window.FindName("NavList");
            return [.. ((StackPanel)list.Children[list.Children.IndexOf(Heading(name)) + 1]).Children.OfType<RadioButton>().Select(r => (string)r.Content)];
        }

        void Press(Key key)
        {
            var on = (UIElement)Keyboard.FocusedElement;
            on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Stage.Settle();
        }
    }

    /// <summary>
    /// Opens the page of everything in the sidebar and asks what run-accessibility-checks.ps1
    /// asks of a running Islet: does each thing that can be pressed have words? Watch and
    /// Connection are left to that script, because opening them looks at the screen and at
    /// the network of whoever runs this.
    /// </summary>
    internal static void EveryPage()
    {
        var window = Make(out _);
        var mute = new List<string>();
        var opened = 0;
        foreach (var title in Sidebar.Rows(window).Select(r => (string)r.Content).Except(["Watch", "Connection"]).ToList())
        {
            Sidebar.Go(window, title);
            Stage.Wait(60);
            if (((TextBlock)window.FindName("PageTitle")).Text == title) opened++;
            mute.AddRange(Unnamed(window).Select(what => $"{title}: {what}"));
        }

        Check(opened == Sidebar.Rows(window).Count - 2, $"{opened} pages open from the sidebar");
        Check(mute.Count == 0, "everything on them that can be pressed has a name" + (mute.Count == 0 ? "" : ": " + string.Join("; ", mute)));
        window.Close();
    }

    private static MainWindow Make(out IReadOnlyList<IModule> modules)
    {
        var settings = new Settings();
        var host = ModuleList.Create(settings);
        modules = host.Modules;
        return Stage.Show(new MainWindow(settings, host));
    }

    private static List<string> Seen(MainWindow window) => [.. Sidebar.Rows(window).Where(r => r.IsVisible).Select(r => (string)r.Content)];

    private static List<GroupHeading> Visible(MainWindow window) => [.. Sidebar.Headings(window).Where(h => h.IsVisible)];

    private static bool Fits(Window window, FrameworkElement what) =>
        what.TranslatePoint(new Point(0, what.ActualHeight), (UIElement)window.Content).Y <= ((FrameworkElement)window.Content).ActualHeight;

    internal static List<string> Unnamed(DependencyObject root) =>
    [
        .. Stage.Under<Control>(root)
            .Where(c => c is ButtonBase or TextBox or ComboBox or Slider && c.TemplatedParent is null && c.IsVisible)
            .Where(c => AutomationProperties.GetLabeledBy(c) is null)
            .Where(c => UIElementAutomationPeer.CreatePeerForElement(c)?.GetName() is null or "" or { Length: 1 })
            .Select(c => c.GetType().Name + " " + c.Name),
    ];
}
