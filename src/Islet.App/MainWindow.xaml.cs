// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.App;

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
        public required string Title { get; init; }
        public required string Subtitle { get; init; }
        public required string Glyph { get; init; }
        public required Func<object> Build { get; init; }
        public object? View { get; set; }
        public RadioButton? Button { get; set; }

        /// <summary>The heading this page sits under, so an empty one can be hidden.</summary>
        public TextBlock? Heading { get; set; }

        /// <summary>Words people look for that the title and subtitle do not contain.</summary>
        public string Keywords { get; init; } = string.Empty;
    }

    private readonly Settings _settings;
    private readonly ModuleHost _host;
    private readonly List<Page> _pages = [];

    public MainWindow(Settings settings, ModuleHost host)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        _settings = settings;
        _host = host;

        InitializeComponent();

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
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control) return;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        };
    }

    /// <summary>Leaves only the pages that match what is typed, and the headings that still have one.</summary>
    private void Filter()
    {
        var query = SearchBox.Text;
        SearchPlaceholder.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var headings = new HashSet<TextBlock>();
        var any = false;
        foreach (var page in _pages)
        {
            var keep = PageSearch.Matches(query, page.Title, page.Subtitle, page.Keywords);
            page.Button!.Visibility = keep ? Visibility.Visible : Visibility.Collapsed;
            if (!keep) continue;

            any = true;
            if (page.Heading is not null) headings.Add(page.Heading);
        }

        foreach (var heading in _pages.Select(p => p.Heading).OfType<TextBlock>())
            heading.Visibility = headings.Contains(heading) ? Visibility.Visible : Visibility.Collapsed;

        NothingFound.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSearchKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when SearchBox.Text.Length > 0:
                SearchBox.Clear();
                break;

            case Key.Enter when SearchBox.Text.Trim().Length > 0 && FirstMatch() is { } match:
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
        var shown = _pages.Where(p => p.Button!.Visibility == Visibility.Visible).ToList();
        return (shown.FirstOrDefault(p => PageSearch.Matches(SearchBox.Text, p.Title)) ?? shown.FirstOrDefault())?.Button;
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
    public void Reveal(string? pageTitle = null)
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();

        if (pageTitle is null) return;

        var page = _pages.FirstOrDefault(p =>
            string.Equals(p.Title, pageTitle, StringComparison.OrdinalIgnoreCase));
        if (page?.Button is null) return;

        // The page asked for may be one the search box is hiding.
        SearchBox.Clear();
        page.Button.IsChecked = true;
        page.Button.BringIntoView();
    }

    private void BuildNavigation()
    {
        Add(null, new Page
        {
            Title = "Home",
            Subtitle = "What this machine is doing, and what Islet is running.",
            Glyph = "\uE80F",
            Build = () => new HomePage(_settings, _host),
        });

        // Tools: the modules you open and use, as opposed to configure. Each gets
        // ONE row here, not two. All five also appeared under MODULES below, so
        // the sidebar listed "Text replacements" and "Convert" verbatim twice in
        // the same list. The switch and the settings now sit behind a segment on
        // the tool's own page, which is where someone looks for them anyway.
        var tools = _host.Modules.OfType<IWorkspaceModule>().ToList();
        var first = true;
        foreach (var tool in tools)
        {
            var t = tool;
            Add(first ? "TOOLS" : null, new Page
            {
                Title = t.Name,
                Subtitle = t.Description,
                Glyph = t.Glyph,
                Keywords = KeywordsFor(t.Id),
                Build = () => new ToolPage(
                    t.Name,
                    t.CreateWorkspaceView,
                    () => new ModulePage(_settings, _host, (IModule)t)),
            });
            first = false;
        }

        // Every module gets a page, including the ones with nothing to configure:
        // a feature that is missing from this list looks like a feature that is
        // missing from the app.
        //
        // Under headings by what they are for. They were one list called MODULES in
        // the order they happen to be registered, which was fine at eight of them and
        // was twenty by the time anybody had to scroll to find the volume.
        //
        // The tools above already have a row; listing them again here is what once
        // put the same name twice in one sidebar.
        var modules = _host.Modules.Where(m => m is not IWorkspaceModule).ToList();
        foreach (var group in Groups)
        {
            first = true;
            foreach (var m in modules.Where(m => GroupOf(m.Id) == group))
            {
                Add(first ? group : null, new Page
                {
                    Title = m.Name,
                    Subtitle = m.Description,
                    Glyph = GlyphFor(m.Id),
                    Keywords = KeywordsFor(m.Id),
                    Build = () => new ModulePage(_settings, _host, m),
                });
                first = false;
            }
        }

        Add("ISLET", new Page
        {
            Title = "Shortcuts",
            Subtitle = "Every key Islet holds, and what it does.",
            Glyph = "\uE765",
            Keywords = "keyboard hotkeys keys",
            Build = () => new ShortcutsView(ShortcutRegistry.Shared),
        });

        Add(null, new Page
        {
            Title = "Settings",
            Subtitle = "How Islet itself behaves.",
            Glyph = "\uE713",
            Keywords = "options preferences theme dark light update updates version startup sign login backup restore export import move diagnostics report bug issue",
            Build = () => new GeneralSettingsView(_settings, _host),
        });

        if (_pages.Count > 0 && _pages[0].Button is not null)
            _pages[0].Button!.IsChecked = true;
    }

    private void Add(string? group, Page page)
    {
        if (group is not null)
        {
            page.Heading = new TextBlock
            {
                Text = group,
                Style = (Style)FindResource("NavGroup"),
            };
            NavList.Children.Add(page.Heading);
        }
        else if (_pages.Count > 1)
        {
            // Home has no heading, so the page after it must not borrow one.
            page.Heading = _pages[^1].Heading;
        }

        var button = new RadioButton
        {
            Content = page.Title,
            Tag = page.Glyph,
            Style = (Style)FindResource("NavItem"),
            GroupName = "nav",
        };
        button.Checked += (_, _) => Open(page);

        page.Button = button;
        NavList.Children.Add(button);
        _pages.Add(page);
    }

    private void Open(Page page)
    {
        // Views are kept once built. A page that polls — Home, the mixer — would
        // otherwise restart its timers on every visit, and a list you had scrolled
        // would jump back to the top each time you came back to it.
        page.View ??= page.Build();

        PageTitle.Text = page.Title;
        PageSubtitle.Text = page.Subtitle;
        PageHost.Content = page.View;
    }

    private const string OnScreen = "ON SCREEN";
    private const string WindowsAndInput = "WINDOWS AND INPUT";
    private const string SoundAndPicture = "SOUND AND PICTURE";
    private const string FocusAndAlerts = "FOCUS AND ALERTS";
    private const string FilesAndClipboard = "FILES AND CLIPBOARD";
    private const string ThisPc = "THIS PC";
    private const string More = "MORE";

    private static readonly string[] Groups =
        [OnScreen, WindowsAndInput, SoundAndPicture, FocusAndAlerts, FilesAndClipboard, ThisPc, More];

    /// <summary>A module nobody has placed lands under MORE rather than nowhere.</summary>
    private static string GroupOf(string moduleId) => moduleId switch
    {
        "dynamic-island" or "menu-bar" or "quick-panel" or "palette" or "radial" or "tray-tidy" => OnScreen,
        "snap" or "layouts" or "desk" or "input" or "dictation" or "wallpaper" => WindowsAndInput,
        "mixer" or "audio" or "display" or "camera" or "capture" => SoundAndPicture,
        "game-mode" or "pomodoro" or "alerts" or "watch" or "agents" or "automations" => FocusAndAlerts,
        "clipboard" or "shelf" => FilesAndClipboard,
        "bluetooth" or "startup" or "machine" or "power" or "network" => ThisPc,
        _ => More,
    };

    /// <summary>What somebody types when they do not know what Islet calls it.</summary>
    private static string KeywordsFor(string moduleId) => moduleId switch
    {
        "dynamic-island" => "music media now playing clock notch pill",
        "menu-bar" => "top bar cpu gpu memory ram network battery readouts mac",
        "mixer" => "sound audio speaker loud app volume",
        "audio" => "microphone mic mute speaker headphones output input",
        "display" => "screen monitor dim brighter backlight",
        "text-replace" => "snippets expander autocorrect abbreviations typing",
        "clipboard" => "copy paste history",
        "convert" => "heic jpg png pdf image video format files",
        "quick-panel" => "toggles wifi settings",
        "palette" => "launcher search commands run spotlight",
        "radial" => "pie wheel ring",
        "layouts" => "windows arrange arrangement position restore save workspace monitor dock open start launch apps together set",
        "network" => "wifi wi-fi internet connection speed test ip address dns router signal band channel ssid",
        "capture" => "screenshot snip snipping print screen ocr text qr color colour picker eyedropper hex rgb record recording video film gif",
        "files" => "rename batch bulk duplicates copies same space locked in use open photos date number",
        "dictation" => "speech to text voice typing speak talk microphone transcribe whisper wispr hindi",
        "automations" => "rules when if then trigger schedule automatic macro routine shortcut plugged battery idle wifi",
        "timers" => "countdown stopwatch lap alarm clock reminder remind snooze",
        "usage" => "screen time usage how long spent apps programs hours limit week",
        "power" => "battery saver unplugged laptop brightness plan light dark night schedule",
        "desk" => "corner minimise minimize hide windows tray show desktop mac always on top pin topmost front",
        "startup" => "boot slow login autostart start programs launch speed",
        "snap" => "windows layout tile tabs switcher alt resize maximise",
        "tray-tidy" => "icons notification area hide",
        "game-mode" => "gaming performance fps power",
        "pomodoro" => "timer focus break concentrate",
        "alerts" => "notifications warnings battery low hot",
        "camera" => "webcam video mirror",
        "wallpaper" => "background desktop picture",
        "input" => "mouse keyboard scroll scrolling acceleration trackpad debounce super key",
        "upkeep" => "clean cleaner cache junk storage space disk uninstall apps",
        "shelf" => "drop files notes scratchpad",
        "watch" => "follow window changes region",
        "bluetooth" => "headphones sleep wireless",
        "machine" => "fan fans hardware specs laptop pc temperature heat",
        "agents" => "claude ai code",
        _ => string.Empty,
    };

    private static string GlyphFor(string moduleId) => moduleId switch
    {
        "dynamic-island" => "\uE7C4",
        "menu-bar" => "\uE7F4",
        "mixer" => "\uE767",
        "text-replace" => "\uE8D2",
        "clipboard" => "\uE8C8",
        "convert" => "\uE8B5",
        "quick-panel" => "\uE945",
        "palette" => "\uE773",
        "snap" => "\uE744",
        "tray-tidy" => "\uE712",
        "layouts" => "\uE737",
        "network" => "\uE701",
        "desk" => "\uE75B",
        "dictation" => "\uEC71",      // a microphone that is on; sound devices has the plain one
        "capture" => "\uE7A8",        // a crop frame
        "power" => "\uEBC0",
        "game-mode" => "\uE7FC",
        "alerts" => "\uE7BA",
        "automations" => "\uE895",    // two arrows going round
        "audio" => "\uE720",          // microphone
        "camera" => "\uE714",         // a camera, not a film reel
        "wallpaper" => "\uE91B",      // a picture frame

        "display" => "\uE706",
        "input" => "\uE962",
        "upkeep" => "\uE74D",
        "shelf" => "\uE74C",
        "watch" => "\uE890",
        "radial" => "\uE91B",
        "agents" => "\uE756",
        _ => "\uE700",
    };
}
