// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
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
        if (page?.Button is not null) page.Button.IsChecked = true;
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
        first = true;
        foreach (var module in _host.Modules)
        {
            // The five tools above already have a row. Listing them again here is
            // what put the same name twice in one sidebar.
            if (module is IWorkspaceModule) continue;

            var m = module;
            Add(first ? "MODULES" : null, new Page
            {
                Title = m.Name,
                Subtitle = m.Description,
                Glyph = GlyphFor(m.Id),
                Build = () => new ModulePage(_settings, _host, m),
            });
            first = false;
        }

        Add("ISLET", new Page
        {
            Title = "Shortcuts",
            Subtitle = "Every key Islet holds, and what it does.",
            Glyph = "\uE765",
            Build = () => new ShortcutsView(ShortcutRegistry.Shared),
        });

        Add(null, new Page
        {
            Title = "Settings",
            Subtitle = "How Islet itself behaves.",
            Glyph = "\uE713",
            Build = () => new GeneralSettingsView(_settings),
        });

        if (_pages.Count > 0 && _pages[0].Button is not null)
            _pages[0].Button!.IsChecked = true;
    }

    private void Add(string? group, Page page)
    {
        if (group is not null)
        {
            NavList.Children.Add(new TextBlock
            {
                Text = group,
                Style = (Style)FindResource("NavGroup"),
            });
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
        "game-mode" => "\uE7FC",
        "alerts" => "\uE7BA",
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
