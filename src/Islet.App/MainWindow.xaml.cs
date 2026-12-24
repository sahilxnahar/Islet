// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;

namespace Islet.App;

/// <summary>The pages that belong to no module. A module's page has the module's own id.</summary>
internal static class PageIds
{
    internal const string Home = "home";
    internal const string Features = "features";
    internal const string Shortcuts = "shortcuts";
    internal const string Settings = "settings";
}

/// <summary>
/// The app window: a sidebar of pages and one content area, the thing you open and
/// leave open while you work.
///
/// Islet began as a tray icon with a scatter of dialogs — a mixer here, a ports list
/// there, settings somewhere else — which is fine for a utility you poke once a week
/// and hopeless for one you actually live in. This window is the front door. It does
/// not replace the tray: the quick things stay one click away, and closing this
/// window hides it rather than quitting, because the modules are still running.
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>A sidebar entry and the view it shows, built only when first opened.</summary>
    private sealed class Page
    {
        /// <summary>What it is found and remembered by. The title is what it is called, in whatever language Islet speaks.</summary>
        public required string Id { get; init; }

        public required string Title { get; init; }
        public required string Subtitle { get; init; }
        public required string Glyph { get; init; }
        public required Func<object> Build { get; init; }
        public object? View { get; set; }
        public RadioButton? Button { get; set; }

        /// <summary>The module it belongs to. Only these can be pinned.</summary>
        public string? ModuleId { get; init; }

        /// <summary>The heading this page belongs under, whether or not it is pinned above it.</summary>
        public Section? Home { get; init; }

        /// <summary>Words people look for that the title and subtitle do not contain.</summary>
        public string Keywords { get; init; } = string.Empty;
    }

    /// <summary>A heading and the rows under it.</summary>
    private sealed class Section
    {
        public required string Id { get; init; }
        public required GroupHeading Heading { get; init; }
        public StackPanel Rows { get; } = new();

        /// <summary>
        /// Open on screen. Not the same as what is remembered: going to a page opens the
        /// heading it is under, and that is not a decision anybody made about the sidebar.
        /// </summary>
        public bool IsOpen { get; set; }
    }

    private const double WideSidebar = 232;
    private const double NarrowSidebar = 60;

    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly List<Page> _pages = [];
    private readonly List<Section> _sections = [];
    private Section _favourites = null!;
    private Page? _current;

    /// <summary>Wide for the moment, because somebody pressed Ctrl+F in a sidebar with no room to type in.</summary>
    private bool _widened;

    /// <summary>Set while the window itself is moving its own switches.</summary>
    private bool _arranging;

    public MainWindow(Settings settings, ModuleHost host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        _settings = settings;
        _host = host;

        Motion.SlideSwitches();
        InitializeComponent();
        PageText.Translate(this);

        MinButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaxButton.Click += (_, _) => WindowState =
            WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => Close();
        StateChanged += (_, _) =>
            MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";

        VersionLabel.Text = $"Islet {Updater.Current.ToString(3)}";

        BuildNavigation();

        SearchBox.TextChanged += (_, _) => Filter();
        SearchBox.PreviewKeyDown += OnSearchKey;
        SearchBox.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(NarrowAgain);
        SearchButton.Click += (_, _) => GoToSearch();
        NarrowSwitch.Checked += (_, _) => SetNarrow(true);
        NarrowSwitch.Unchecked += (_, _) => SetNarrow(false);
        PinSwitch.Checked += (_, _) => Pin(true);
        PinSwitch.Unchecked += (_, _) => Pin(false);
        Sidebar.PreviewKeyDown += OnSidebarKey;
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.F) GoToSearch();
            else if (e.Key == Key.B) NarrowSwitch.IsChecked = NarrowSwitch.IsChecked != true;
            else return;
            e.Handled = true;
        };
    }

    // ------------------------------------------------------------------ search

    private bool IsSearching => SearchBox.Text.Trim().Length > 0;

    private void GoToSearch()
    {
        if (Theme.Options.NarrowSidebar)
        {
            _widened = true;
            ShowWidth();
            UpdateLayout();
        }

        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Back to icons, once nobody is typing and nothing is typed.</summary>
    private void NarrowAgain()
    {
        if (!_widened || SearchBox.IsKeyboardFocusWithin || IsSearching) return;
        _widened = false;
        ShowWidth();
    }

    /// <summary>
    /// Leaves only the pages that match what is typed, under every heading, open or closed.
    /// Which headings are open is not touched, so clearing the box puts the sidebar back.
    /// </summary>
    private void Filter()
    {
        var query = SearchBox.Text;
        SearchPlaceholder.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var any = false;
        foreach (var page in _pages)
        {
            var keep = PageSearch.Matches(query, page.Title, page.Subtitle, page.Keywords);
            page.Button!.Visibility = keep ? Visibility.Visible : Visibility.Collapsed;
            any |= keep;
        }

        ShowSections();
        NothingFound.Visibility = any ? Visibility.Collapsed : Visibility.Visible;

        foreach (var page in _pages) (page.View as FeaturesPage)?.Search(query);
    }

    private void OnSearchKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when SearchBox.Text.Length > 0:
                SearchBox.Clear();
                break;

            // A second Escape gives the narrow sidebar back.
            case Key.Escape when _widened:
                SearchButton.Focus();
                _widened = false;
                ShowWidth();
                break;

            case Key.Enter when IsSearching && FirstMatch() is { } match:
                match.IsChecked = true;
                break;

            case Key.Down when FirstMatch() is { } next:
                next.Focus();
                break;

            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>
    /// The first page on the list, preferring one whose name matches. "Sound" is in
    /// several descriptions and in one title, and the title is what was meant.
    /// </summary>
    private RadioButton? FirstMatch()
    {
        var shown = Stops().OfType<RadioButton>().ToList();
        return shown.FirstOrDefault(b => PageSearch.Matches(SearchBox.Text, b.Content as string)) ?? shown.FirstOrDefault();
    }

    // ------------------------------------------------------- moving with the keys

    /// <summary>
    /// Every heading and row that can be seen, from top to bottom.
    ///
    /// The sidebar is one stop for Tab, and the arrow keys move in it, as in a menu or a
    /// tree: at one stop a row it was thirty-eight presses of Tab from the search box to the
    /// page. WPF's own arrow keys go by where things are drawn, and stop at the edge of
    /// each scrolling part, so the order is worked out here.
    /// </summary>
    private List<ToggleButton> Stops()
    {
        var stops = new List<ToggleButton>();
        Collect(TopRows);
        foreach (var section in _sections)
        {
            if (section.Heading.Visibility != Visibility.Visible) continue;
            stops.Add(section.Heading);
            if (section.Rows.Visibility == Visibility.Visible) Collect(section.Rows);
        }

        Collect(BottomRows);
        return stops;

        void Collect(StackPanel panel) =>
            stops.AddRange(panel.Children.OfType<RadioButton>().Where(b => b.Visibility == Visibility.Visible));
    }

    private void OnSidebarKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is not ToggleButton at || Keyboard.Modifiers != ModifierKeys.None) return;

        var stops = Stops();
        var index = stops.IndexOf(at);
        if (index < 0) return;

        var section = _sections.Find(s => ReferenceEquals(s.Heading, at));
        ToggleButton? to = null;
        switch (e.Key)
        {
            case Key.Down: to = stops[Math.Min(index + 1, stops.Count - 1)]; break;
            case Key.Up: to = stops[Math.Max(index - 1, 0)]; break;
            case Key.Home: to = stops[0]; break;
            case Key.End: to = stops[^1]; break;

            case Key.Right when section is { IsOpen: false }: at.IsChecked = true; break;
            case Key.Right when section is not null: to = stops[Math.Min(index + 1, stops.Count - 1)]; break;
            case Key.Left when section is { IsOpen: true }: at.IsChecked = false; break;
            case Key.Left when section is null && at.Parent is StackPanel rows:
                to = _sections.Find(s => ReferenceEquals(s.Rows, rows))?.Heading;
                break;

            case Key.Enter: at.IsChecked = section is null || at.IsChecked != true; break;

            // The first row that starts with what was pressed, going round from here.
            case >= Key.A and <= Key.Z:
                var letter = e.Key.ToString();
                to = stops.Skip(index + 1).Concat(stops.Take(index)).FirstOrDefault(s =>
                    (s.Content as string)?.StartsWith(letter, StringComparison.CurrentCultureIgnoreCase) == true);
                break;

            default:
                return;
        }

        e.Handled = true;
        if (to is null) return;
        to.Focus();
        to.BringIntoView();
    }

    /// <summary>
    /// 1080×720 is a comfortable window on the one screen this was written on. On a
    /// 1920×1080 panel at 150% the work area is 1280×680 and that window is taller
    /// than the whole of it; on a 1366×768 laptop it clears the taskbar by eight
    /// pixels. Both open with the resize grip underneath the taskbar.
    ///
    /// Here rather than in the constructor because the window has no handle and no
    /// monitor until the source exists, and WindowStartupLocation has not run yet
    /// either — this is the first moment at which "which screen, and how big is it"
    /// has an answer. On a screen with room it changes nothing.
    /// </summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Screens.FitToWorkArea(new WindowInteropHelper(this).Handle, MinWidth, MinHeight);
    }

    /// <summary>
    /// Closing hides. Every module is still running in this process, and a tray app
    /// whose tray icon keeps working after its window "quits" is the expected shape
    /// on Windows. Quit lives in the tray menu, where it says Quit.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        e.Cancel = true;
        Hide();
        SearchBox.Clear();
        ReleaseHiddenPages();
        base.OnClosing(e);
    }

    /// <summary>
    /// Throws away the views of pages that are not on screen.
    ///
    /// Pages are built once and kept, so returning to one finds it where you left it.
    /// That is right while the window is open and wrong once it is closed: the window
    /// spends most of its life hidden, and a visited-every-page session was holding
    /// about 45 MB of visual trees nobody could see. Rebuilding a page costs
    /// milliseconds. The page you were last on is kept, so reopening is instant, and
    /// a view holding unfinished work keeps itself.
    /// </summary>
    private void ReleaseHiddenPages()
    {
        var released = 0;

        foreach (var page in _pages)
        {
            if (page.View is null) continue;
            if (ReferenceEquals(page.View, PageHost.Content)) continue;
            if (page.View is IRetainsWork { IsHoldingWork: true }) continue;

            (page.View as IDisposable)?.Dispose();
            page.View = null;
            released++;
        }

        // An explicit GC.Collect here was tried and removed: it bought a dip of about
        // a megabyte that the next minute of menu-bar allocation undid. The ordinary
        // gen2 collection reclaims these trees within half a minute on its own.
        if (released > 0) Log.Write($"app window: released {released} hidden page(s)");
    }

    /// <summary>Bring the window up, or back up if it is hidden or minimised.</summary>
    /// <param name="page">
    /// The id of a page: a module's own, or one in <see cref="PageIds"/>. Its title is
    /// understood as well, because that is what the modules and the palette ask with.
    /// </param>
    public void Reveal(string? page = null)
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();

        if (page is null || Find(page)?.Button is not { } row) return;

        // The page asked for may be one the search box is hiding, or one under a heading
        // that is closed. Opening the page opens the heading.
        SearchBox.Clear();
        row.IsChecked = true;
        row.BringIntoView();
    }

    /// <summary>
    /// The id first, exactly as it is written. One page's title may one day be another's id,
    /// in some language, and then the id is what was meant.
    /// </summary>
    private Page? Find(string idOrTitle) =>
        _pages.Find(p => p.Id == idOrTitle)
        ?? _pages.Find(p => string.Equals(p.Title, idOrTitle, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------- the sidebar

    private void BuildNavigation()
    {
        _arranging = true;

        Add(TopRows, new Page
        {
            Id = PageIds.Home,
            Title = Tr("Home"),
            Subtitle = Tr("What this machine is doing, and what Islet is running."),
            Glyph = "\uE80F",
            Build = () => new HomePage(_settings, _host),
        });

        Add(TopRows, new Page
        {
            Id = PageIds.Features,
            Title = Tr("Features"),
            Subtitle = Tr("Everything Islet can do, and a switch for each of them."),
            Glyph = "\uE71D",
            Keywords = TrKeywords("modules tools all list setup setups one click start enable switch on off everything"),
            Build = () =>
            {
                var features = new FeaturesPage(_settings, _host, page => Reveal(page));
                features.Search(SearchBox.Text);
                return features;
            },
        });

        _favourites = AddSection(ModuleCatalogue.Favourites);

        // Every module gets a page, including the ones with nothing to configure:
        // a feature that is missing from this list looks like a feature that is
        // missing from the app. One row each, whether or not it has a tool as well as
        // settings: ToolPage puts the two behind a segment.
        foreach (var group in ModuleCatalogue.Groups)
        {
            var modules = _host.Modules.Where(m => ModuleCatalogue.GroupOf(m.Id) == group).ToList();
            if (modules.Count == 0) continue;

            var section = AddSection(group);
            foreach (var m in modules)
            {
                Add(section.Rows, new Page
                {
                    Id = m.Id,
                    Title = m.Name,
                    Subtitle = m.Description,
                    Glyph = ModuleCatalogue.GlyphOf(m),
                    Keywords = ModuleCatalogue.KeywordsFor(m.Id),
                    ModuleId = m.Id,
                    Home = section,
                    Build = m is IWorkspaceModule tool
                        ? () => new ToolPage(m.Name, tool.CreateWorkspaceView, () => new ModulePage(_settings, _host, m))
                        : () => new ModulePage(_settings, _host, m),
                });
            }
        }

        // Always in sight, below the part that scrolls.
        Add(BottomRows, new Page
        {
            Id = PageIds.Shortcuts,
            Title = Tr("Shortcuts"),
            Subtitle = Tr("Every key Islet holds, and what it does."),
            Glyph = "\uE765",
            Keywords = TrKeywords("keyboard hotkeys keys"),
            Build = () => new ShortcutsView(ShortcutRegistry.Shared),
        });

        Add(BottomRows, new Page
        {
            Id = PageIds.Settings,
            Title = Tr("Settings"),
            Subtitle = Tr("How Islet itself behaves."),
            Glyph = "\uE713",
            Keywords = TrKeywords("options preferences theme dark light update updates version startup sign login backup restore export import move diagnostics report bug issue"),
            Build = () => new GeneralSettingsView(_settings, _host),
        });

        NarrowSwitch.IsChecked = Theme.Options.NarrowSidebar;
        _arranging = false;

        ShowFavourites();
        ShowSections();
        ShowWidth();
        _pages[0].Button!.IsChecked = true;
    }

    private Section AddSection(ModuleGroup group)
    {
        // What somebody pinned is there to be seen, so the first heading starts open.
        var open = _sections.Count == 0
            ? !Theme.Options.OpenGroups.Contains(FavouritesClosed)
            : Theme.Options.OpenGroups.Contains(group.Id);
        var heading = new GroupHeading
        {
            Content = group.Name,
            Tag = group.Glyph,
            Style = (Style)FindResource("NavGroup"),
        };
        var section = new Section { Id = group.Id, Heading = heading, IsOpen = open };
        heading.IsChecked = open;
        heading.Checked += (_, _) => OnHeading(section, open: true);
        heading.Unchecked += (_, _) => OnHeading(section, open: false);

        _sections.Add(section);
        NavList.Children.Add(heading);
        NavList.Children.Add(section.Rows);
        return section;
    }

    /// <summary>Kept in the list of open headings, with an id no heading has.</summary>
    private const string FavouritesClosed = "-favourites";

    private void Add(StackPanel to, Page page)
    {
        var button = new RadioButton
        {
            Content = page.Title,
            Tag = page.Glyph,
            Style = (Style)FindResource("NavItem"),
            GroupName = "nav",
        };
        AutomationProperties.SetAutomationId(button, "page." + page.Id);
        button.Checked += (_, _) => Open(page);
        if (page.ModuleId is not null) button.ContextMenu = RowMenu;

        page.Button = button;
        to.Children.Add(button);
        _pages.Add(page);
    }

    private void OnHeading(Section section, bool open)
    {
        section.IsOpen = open;
        ShowSections();
        if (_arranging) return;
        if (open) Motion.Arrive(section.Rows);

        // Favourites is the one that starts open, so it is remembered when it is closed.
        var startsOpen = ReferenceEquals(section, _favourites);
        var id = startsOpen ? FavouritesClosed : section.Id;
        Theme.Options.OpenGroups.Remove(id);
        if (open != startsOpen) Theme.Options.OpenGroups.Add(id);
        Theme.Options.Save();
    }

    private void ShowSections()
    {
        foreach (var section in _sections)
        {
            var any = section.Rows.Children.OfType<RadioButton>().Any(b => b.Visibility == Visibility.Visible);
            section.Heading.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            section.Rows.Visibility = any && (section.IsOpen || IsSearching) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // ----------------------------------------------------------------- width

    private void SetNarrow(bool narrow)
    {
        if (_arranging) return;
        Theme.Options.NarrowSidebar = narrow;
        Theme.Options.Save();
        _widened = false;
        ShowWidth();
    }

    private void ShowWidth()
    {
        var narrow = Theme.Options.NarrowSidebar && !_widened;
        SidebarColumn.Width = new GridLength(narrow ? NarrowSidebar : WideSidebar);
        Nav.SetNarrow(Sidebar, narrow);

        // The name says what pressing it does; whether it is pressed says how things are.
        var words = Theme.Options.NarrowSidebar ? Tr("Show names in the sidebar") : Tr("Show only icons in the sidebar");
        AutomationProperties.SetName(NarrowSwitch, words);
        NarrowSwitch.ToolTip = $"{words} (Ctrl+B)";    // Not translated: what is on the keys
    }

    // ------------------------------------------------------------- favourites

    private static List<string> Pinned => Theme.Options.Favourites;

    /// <summary>
    /// Puts every row where it belongs: under Favourites, in the order they were pinned, or
    /// under its own heading. A pinned page has one row and not two, because the same name
    /// twice in one list reads as a mistake.
    /// </summary>
    private void ShowFavourites()
    {
        var had = Keyboard.FocusedElement;

        _favourites.Rows.Children.Clear();
        foreach (var section in _sections.Skip(1)) section.Rows.Children.Clear();

        foreach (var page in _pages.Where(p => p.Home is not null && !Pinned.Contains(p.ModuleId!)))
            page.Home!.Rows.Children.Add(page.Button!);

        // By id, so one belonging to a module this version does not have is left alone and
        // not forgotten.
        foreach (var id in Pinned)
        {
            if (_pages.Find(p => p.ModuleId == id) is { } page) _favourites.Rows.Children.Add(page.Button!);
        }

        // Moving a row takes the focus off it.
        if (had is RadioButton { IsVisible: true } row) row.Focus();
    }

    private void Pin(bool on)
    {
        if (!_arranging && _current?.ModuleId is { } id) Pin(id, on);
    }

    private void Pin(string id, bool on)
    {
        Pinned.Remove(id);
        if (on) Pinned.Add(id);
        SavePins();
    }

    private void SavePins()
    {
        Theme.Options.Save();
        ShowFavourites();
        ShowSections();
        ShowHeading();
        (_pages[0].View as HomePage)?.ShowPinned();
    }

    /// <summary>One menu for every row. It is filled in when it opens, for the row it opened on.</summary>
    private ContextMenu RowMenu => _rowMenu ??= BuildRowMenu();

    private ContextMenu? _rowMenu;

    private ContextMenu BuildRowMenu()
    {
        var menu = new ContextMenu { Style = (Style)FindResource("MenuPanel") };
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            if (_pages.Find(p => ReferenceEquals(p.Button, menu.PlacementTarget)) is not { ModuleId: { } id }) return;

            var at = Pinned.IndexOf(id);
            Item(at < 0 ? Tr("Pin to favourites") : Tr("Unpin from favourites"), () => Pin(id, at < 0));
            if (at > 0) Item(Tr("Move up"), () => Move(at, -1));
            if (at >= 0 && at < Pinned.Count - 1) Item(Tr("Move down"), () => Move(at, 1));
        };

        // Something has to be in it, or Windows does not open it.
        Item(Tr("Pin to favourites"), () => { });
        return menu;

        void Item(string words, Action chosen)
        {
            var item = new MenuItem { Header = words, Style = (Style)FindResource("MenuRow") };
            item.Click += (_, _) => chosen();
            menu.Items.Add(item);
        }

        void Move(int from, int by)
        {
            (Pinned[from], Pinned[from + by]) = (Pinned[from + by], Pinned[from]);
            SavePins();
        }
    }

    // ------------------------------------------------------------------ pages

    private void Open(Page page)
    {
        // Views are kept once built. A page that polls — Home, the mixer — would
        // otherwise restart its timers on every visit, and a list you had scrolled
        // would jump back to the top each time you came back to it.
        page.View ??= page.Build();

        _current = page;
        PageTitle.Text = page.Title;
        PageSubtitle.Text = page.Subtitle;
        PageHost.Content = page.View;
        ShowHeading();
    }

    /// <summary>The pin beside the title, and the heading the page is under.</summary>
    private void ShowHeading()
    {
        if (_current is not { } page) return;

        _arranging = true;
        var pinned = page.ModuleId is { } id && Pinned.Contains(id);
        PinSwitch.Visibility = page.ModuleId is null ? Visibility.Collapsed : Visibility.Visible;
        PinSwitch.IsChecked = pinned;
        PinSwitch.ToolTip = pinned ? Tr("Unpin from favourites") : Tr("Pin to favourites");
        AutomationProperties.SetName(PinSwitch, Tr($"Pin {page.Title} to favourites"));

        var under = pinned ? _favourites : page.Home;
        foreach (var section in _sections) Nav.SetHoldsPage(section.Heading, ReferenceEquals(section, under));
        if (under is { IsOpen: false }) under.Heading.IsChecked = true;
        _arranging = false;
    }
}
