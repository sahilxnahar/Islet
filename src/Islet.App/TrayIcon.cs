// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Islet.Core;
using Islet.Modules.Alerts;
using Islet.Modules.Convert;
using Islet.Modules.Layouts;
using Islet.Modules.Mixer;
using Islet.Modules.Palette;
using Islet.Modules.Quick;
using Islet.Modules.Radial;
using Islet.Modules.Shelf;
using Microsoft.Win32;

namespace Islet.App;

/// <summary>
/// The notification-area icon and its menu.
///
/// The icon is drawn in code rather than shipped as a .ico, so that it is always the
/// right size for the user's DPI and the repository holds no binary blob nobody can
/// diff. It is redrawn when Windows switches between a light and a dark taskbar and
/// when the small-icon metric changes, because a 16-pixel mark that assumes one
/// background is invisible on the other.
///
/// The menu is the fastest route to everything Islet does, so it is ordered by what
/// people reach for rather than by what the host happens to hold: the window first,
/// then the panels you open, then the states you flip, then — one level down — the
/// on/off list for all twenty-odd modules, which is configuration and not a daily
/// act. Quitting and anything that restarts the app sit alone at the bottom.
/// </summary>
public sealed partial class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ModuleHost _host;
    private readonly Settings _settings;
    private readonly Action _showSettings;
    private readonly Action _quit;

    private Icon? _drawn;
    private IntPtr _drawnHandle;
    private int _drawnSize;
    private bool _drawnForLightTaskbar;
    private bool _drawnForHighContrast;

    private Action? _onBalloonClick;
    private PortsWindow? _ports;
    private bool _disposed;

    public TrayIcon(ModuleHost host, Settings settings, Action showSettings, Action quit)
    {
        _host = host;
        _settings = settings;
        _showSettings = showSettings;
        _quit = quit;

        _icon = new NotifyIcon
        {
            Text = "Islet",
            ContextMenuStrip = BuildMenu(),
        };

        RefreshIcon();
        _icon.Visible = true;

        // The menu opens on left click as well. Hunting for the right mouse button on
        // a 16-pixel target is a small daily annoyance in a lot of tray apps.
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _icon.ContextMenuStrip?.Show(Cursor.Position);
        };

        _icon.DoubleClick += (_, _) => _showSettings();

        // The alerts module has no tray icon of its own — Islet is a one-icon suite
        // — so it raises alerts and this shows them. A balloon through an existing
        // NotifyIcon is routed by the Windows 10 and 11 shells into the modern
        // notification system: it arrives as a real toast and lands in the Action
        // Centre, with no package and no AppUserModelID registration to do it.
        AlertNotifier.Attach(ShowAlert);

        // A layout restored by its shortcut has no page open to say that a window
        // would not move.
        LayoutNotifier.Attach((title, message) =>
        {
            _onBalloonClick = null;
            _icon.ShowBalloonTip(10_000, title, message, ToolTipIcon.Info);
        });

        // Clicking a notification opens Islet, unless the balloon that raised it
        // asked for something else — the taskbar hint below does.
        _icon.BalloonTipClicked += (_, _) =>
        {
            var action = _onBalloonClick;
            _onBalloonClick = null;
            (action ?? _showSettings)();
        };
        _icon.BalloonTipClosed += (_, _) => _onBalloonClick = null;

        // Windows broadcasts a preference change when the user switches the taskbar
        // between light and dark, and a display change when the DPI moves. Both
        // change what this icon should look like.
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

        OfferTaskbarHintOnce();
    }

    /// <summary>
    /// Says an update exists, without taking focus.
    ///
    /// A balloon rather than a message box, deliberately. Islet's one structural
    /// promise is that it never takes focus from what you are typing into, and a modal
    /// dialog appearing because a timer fired would break that harder than anything
    /// else in the app does. Nothing is downloaded until somebody acts on this.
    /// </summary>
    public void ShowUpdateFound(UpdateInfo update)
    {
        ArgumentNullException.ThrowIfNull(update);

        _onBalloonClick = null;
        _icon.ShowBalloonTip(10_000,
            $"Islet {update.Version.ToString(3)} is available",
            "Open Islet to install it, or to skip this version.",
            ToolTipIcon.Info);

        Log.Write($"Offered update {update.Version.ToString(3)}");
    }

    private void ShowAlert(AlertEvent alert)
    {
        // The timeout is ignored on Windows 10 and later — the shell decides how
        // long a toast stays — but the overload needs one.
        _onBalloonClick = null;
        _icon.ShowBalloonTip(10_000, alert.Title, alert.Message, ToolTipIcon.Warning);
    }

    // ------------------------------------------------------------------
    // Being findable in the notification area
    // ------------------------------------------------------------------

    /// <summary>
    /// Where Windows keeps the taskbar settings, including which tray icons are
    /// shown rather than folded into the chevron.
    /// </summary>
    private const string TaskbarSettingsUri = "ms-settings:taskbar";

    private const string NotifyIconSettingsKey = @"Control Panel\NotifyIconSettings";

    /// <summary>
    /// Can Islet put its own icon on the taskbar instead of in the hidden-icons
    /// flyout? No — and this is what was tried, on Windows 11 Home 26300, 22 Dec 2026.
    ///
    /// <para><b>There is no API.</b> <c>Shell_NotifyIcon</c> has no flag for it:
    /// NOTIFYICONDATA carries the icon, the tooltip, the balloon and the callback
    /// message, and nothing about placement. NIM_SETVERSION chooses the callback
    /// protocol, not visibility. Nor is there a shell interface for it — the old
    /// <c>ITrayNotify</c> was never public, and the Windows 11 tray is a XAML island
    /// with no <c>ToolbarWindow32</c> to talk to at all. Placement is deliberately
    /// the user's, and has been since Windows XP put the chevron there.</para>
    ///
    /// <para><b>The registry flag does work, and we still will not write it.</b>
    /// <c>HKCU\Control Panel\NotifyIconSettings\&lt;hash&gt;\IsPromoted = 1</c> is what
    /// the Settings page writes. Setting it by hand on Islet's own entry and waiting
    /// five seconds put the icon on the taskbar, beside the chevron, with no Explorer
    /// restart and no notification broadcast; removing the value put it back. So it is
    /// not that it fails — it is that it is Explorer's own state. The subkey name is a
    /// hash of the executable's full path, so the value is lost whenever the binary
    /// moves (this machine had accumulated eighteen Islet entries from eighteen build
    /// paths), the format is undocumented and unversioned, and an app that silently
    /// overrules a placement the user chose in Settings has earned the distrust that
    /// follows. An earlier note in this project recorded that the flag did not render
    /// on this build; it does. Corrected here so the next person measures rather than
    /// inherits.</para>
    ///
    /// <para><b>So Islet asks instead.</b> The menu carries a line that opens the
    /// Settings page, and the first run that finds the icon hidden says so once in a
    /// balloon. Both go away once the icon is out, and neither is shown again.</para>
    /// </summary>
    private static bool IconIsOnTaskbar()
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(NotifyIconSettingsKey);
            if (root is null) return false;

            var mine = Tail(Environment.ProcessPath);
            if (mine is null) return false;

            foreach (var name in root.GetSubKeyNames())
            {
                using var entry = root.OpenSubKey(name);
                if (entry?.GetValue("ExecutablePath") is not string path) continue;
                if (!string.Equals(Tail(path), mine, StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.GetValue("IsPromoted") is int promoted && promoted != 0) return true;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                      or UnauthorizedAccessException
                                      or IOException
                                      or ObjectDisposedException)
        {
            // Cannot tell. Say nothing rather than claim the icon is buried.
            Log.Write($"tray: could not read the icon's visibility ({ex.GetType().Name})");
            return true;
        }

        return false;

        // Explorer sometimes stores a path rooted at a known-folder GUID rather than
        // a drive letter, so compare the last three segments instead of the whole
        // string: "Programs\Islet\Islet.exe" is specific enough and survives both forms.
        static string? Tail(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            return string.Join('\\', parts[Math.Max(0, parts.Length - 3)..]);
        }
    }

    /// <summary>
    /// The first run that finds Islet folded into the hidden-icons flyout says so,
    /// once, and never again — the marker is written whether or not anybody acts on
    /// it, because a hint repeated every launch is a nag.
    /// </summary>
    private void OfferTaskbarHintOnce()
    {
        var marker = Path.Combine(Log.Directory, "taskbar-hint-shown");

        try
        {
            if (File.Exists(marker) || IconIsOnTaskbar()) return;
            Directory.CreateDirectory(Log.Directory);
            File.WriteAllText(marker, "The 'where is my icon' balloon has been shown once.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // If the marker cannot be written the hint would repeat, so skip it.
            Log.Write($"tray: taskbar hint skipped ({ex.GetType().Name})");
            return;
        }

        // The shell has only just been handed the icon. A balloon sent in the same
        // breath is routinely dropped, so wait until the taskbar has settled.
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(12),
        };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_disposed) return;

            _onBalloonClick = OpenTaskbarSettings;
            _icon.ShowBalloonTip(15_000,
                "Islet is in the hidden icons",
                "Windows hides new tray icons behind the chevron. Click here to open " +
                "Taskbar settings, then switch Islet on under 'Other system tray icons'.",
                ToolTipIcon.Info);
        };

        timer.Start();
    }

    private static void OpenTaskbarSettings()
    {
        Log.Write("tray: opened Taskbar settings so the icon can be unhidden");
        Shell.Open(TaskbarSettingsUri);
    }

    // ------------------------------------------------------------------
    // The icon
    // ------------------------------------------------------------------

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshIcon);

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshIcon);

    /// <summary>
    /// Draws the icon again if anything it depends on has moved. Called on every
    /// preference change, most of which are nothing to do with us, so it compares
    /// first and does nothing far more often than it draws.
    /// </summary>
    private void RefreshIcon()
    {
        if (_disposed) return;

        var size = SystemInformation.SmallIconSize.Width;
        var light = TaskbarIsLight();
        var highContrast = SystemInformation.HighContrast;

        if (_drawn is not null &&
            size == _drawnSize &&
            light == _drawnForLightTaskbar &&
            highContrast == _drawnForHighContrast)
        {
            return;
        }

        var previous = _drawnHandle;
        var replaced = _drawn;

        _drawn = CreateIcon(size, light, highContrast, out var handle);
        _drawnHandle = handle;
        _drawnSize = size;
        _drawnForLightTaskbar = light;
        _drawnForHighContrast = highContrast;
        _icon.Icon = _drawn;

        // Icon.FromHandle does not own what it wraps, so disposing the Icon leaks the
        // HICON. Harmless when it happened once at startup; not harmless now that the
        // icon is redrawn every time the user flips the taskbar's colour.
        replaced?.Dispose();
        if (previous != IntPtr.Zero) DestroyIcon(previous);
    }

    /// <summary>
    /// Whether the taskbar is light. This is the *system* theme, not the one Islet's
    /// own windows are painted with — somebody can run a light taskbar and a dark
    /// Islet, and the tray icon has to answer to the taskbar.
    /// </summary>
    private static bool TaskbarIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            // Absent means dark, which is both the documented default and the safer
            // guess: the light mark drawn for a dark taskbar is still legible on a
            // light one, whereas a dark mark on a dark taskbar disappears.
            return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                      or UnauthorizedAccessException
                                      or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// The island, in miniature: a filled pill with the camera dot at its right end.
    ///
    /// It was a pale blue-to-violet gradient until this was written, and at sixteen
    /// pixels on a light taskbar that is a washed-out lozenge sitting among a dozen
    /// icons that all have a real silhouette — the one in the flyout you cannot find.
    /// A solid body in the taskbar's opposite colour gives it weight, and the one
    /// coloured dot gives it something to recognise, which a plain blob has not got.
    /// In a high contrast theme both colours come from the theme instead, because
    /// nothing else is guaranteed to be visible there.
    /// </summary>
    private static Icon CreateIcon(int size, bool lightTaskbar, bool highContrast, out IntPtr handle)
    {
        if (size < 16) size = 16;

        var body = highContrast
            ? SystemColors.WindowText
            : lightTaskbar
                ? Color.FromArgb(255, 26, 26, 30)
                : Color.FromArgb(255, 244, 244, 247);

        var accent = highContrast
            ? SystemColors.Highlight
            : Color.FromArgb(255, 139, 92, 246);

        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var height = Math.Max(5, (int)Math.Round(size * 0.54));
            var width = Math.Max(10, (int)Math.Round(size * 0.92));
            var x = (size - width) / 2f;
            var y = (size - height) / 2f;
            var radius = height / 2f;

            using var path = new GraphicsPath();
            path.AddArc(x, y, radius * 2, height, 90, 180);
            path.AddArc(x + width - (radius * 2), y, radius * 2, height, 270, 180);
            path.CloseFigure();

            using var fill = new SolidBrush(body);
            g.FillPath(fill, path);

            var dot = Math.Max(2f, height * 0.50f);
            using var ink = new SolidBrush(accent);
            g.FillEllipse(ink,
                x + width - radius - (dot / 2f),
                y + (height / 2f) - (dot / 2f),
                dot, dot);
        }

        handle = bitmap.GetHicon();
        return Icon.FromHandle(handle);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr icon);

    // ------------------------------------------------------------------
    // The menu
    // ------------------------------------------------------------------

    private ContextMenuStrip BuildMenu()
    {
        // A check margin and no image margin: the ticks need a column of their own,
        // and there are no icons to put beside the text. The menu previously asked
        // for neither, which is why every Checked item in it drew without a tick —
        // the state was being set and had nowhere to appear.
        var menu = new ContextMenuStrip
        {
            ShowCheckMargin = true,
            ShowImageMargin = false,
        };

        menu.Opening += (_, _) => Rebuild(menu);
        Rebuild(menu);
        return menu;
    }

    private void Rebuild(ContextMenuStrip menu)
    {
        menu.Items.Clear();

        // 1. The window. The most-used item in the menu, so it is first and bold,
        //    and named for the app rather than for "settings" — it is the whole of
        //    Islet, not a preferences sheet.
        var open = new ToolStripMenuItem("Open Islet")
        {
            Font = new Font(menu.Font, FontStyle.Bold),
            ShortcutKeyDisplayString = KeyText("app.window"),
            ToolTipText = "Every module, every setting, and everything Islet is holding.",
        };
        open.Click += (_, _) => _showSettings();
        menu.Items.Add(open);

        // 2. The things you open. Only the ones whose module is actually running:
        //    an action that cannot work is worse than an absent one, and the list
        //    below says what is switched off.
        AddSeparator(menu);
        AddTools(menu);

        // 3. The states you flip, with the state on the row rather than a submenu away.
        AddSeparator(menu);
        AddStates(menu);

        // 4. Every module's on/off switch, one level down. Twenty-two tick boxes are
        //    configuration, not a daily act, and at the top of a tray menu they pushed
        //    "Open Islet" to the twenty-ninth row of a menu 828 pixels tall.
        AddSeparator(menu);
        AddModules(menu);

        // 5. Housekeeping: the update, and the line about being findable at all.
        AddSeparator(menu);
        AddUpdate(menu);
        AddTaskbarHint(menu);

        // 6. On its own, because it ends the app and because a mis-click here costs
        //    everything the suite is holding.
        AddSeparator(menu);
        var quit = new ToolStripMenuItem("Quit Islet")
        {
            ToolTipText = "Closes Islet and everything it is running. Shortcuts stop working.",
        };
        quit.Click += (_, _) => _quit();
        menu.Items.Add(quit);
    }

    /// <summary>Adds a separator unless the last thing added was one, or nothing was.</summary>
    private static void AddSeparator(ContextMenuStrip menu)
    {
        if (menu.Items.Count == 0) return;
        if (menu.Items[^1] is ToolStripSeparator) return;
        menu.Items.Add(new ToolStripSeparator());
    }

    /// <summary>
    /// What Windows is listening for on behalf of an action right now, formatted for
    /// the shortcut column. <see cref="HotKeys"/> is asked rather than the catalogue
    /// because it is the only one that knows whether the key was actually granted:
    /// a combination another program already holds would be a lie on a menu row.
    /// </summary>
    private static string KeyText(string shortcutId)
    {
        var key = HotKeys.Shared.KeyFor(shortcutId);
        return key is null || key.Value.IsEmpty ? string.Empty : key.Value.ToString();
    }

    private void AddTools(ContextMenuStrip menu)
    {
        // The command palette is the fastest way into the other fifty features, so
        // it leads.
        if (Running<PaletteModule>() is { } palette)
            Add("Command palette…", "palette.open",
                "Type a few letters and run anything Islet has.", palette.Toggle);

        if (Running<QuickModule>() is { } quick)
            Add("Quick panel…", null,
                "Dark mode, desktop icons, hidden files, keep awake, Recycle Bin.", quick.Toggle);

        if (Running<RadialModule>() is { } radial)
            Add("Radial menu…", "radial.open",
                "A ring of your own actions, under the pointer.", radial.Open);

        if (Running<MixerModule>() is { } mixer)
            Add("Volume mixer…", null,
                "Per-application volume, and which device each one plays to.", mixer.Toggle);

        // The shelf and the scratchpad are things you open rather than merely switch
        // on, so each wants an action here as well as its tick in the list below.
        if (Running<ShelfModule>() is { } shelf)
        {
            Add("Shelf…", "shelf.show",
                "Somewhere to drop files on their way somewhere else.", shelf.ShowShelf);
            Add("Scratchpad…", "scratchpad.show",
                "A plain note that saves itself.", shelf.ShowScratchpad);
        }

        if (Running<ConvertModule>() is { } convert)
            Add("Convert files…", null,
                "Images through Windows own codecs; audio and video if ffmpeg is installed.",
                convert.Show);

        // Ports needs no module: it is a window over what the machine is already
        // doing, and it sat unused in Islet.Core until the menu called it.
        Add("Ports…", null, "What is listening on which port, and whose it is.", ShowPorts);

        void Add(string text, string? shortcutId, string tip, Action run)
        {
            var item = new ToolStripMenuItem(text)
            {
                ToolTipText = tip,
                ShortcutKeyDisplayString = shortcutId is null ? string.Empty : KeyText(shortcutId),
            };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
    }

    private static void AddStates(ContextMenuStrip menu)
    {
        KeepAwake.ExpireIfDue();

        var awake = new ToolStripMenuItem("Keep awake")
        {
            Checked = KeepAwake.IsOn,
            CheckOnClick = false,
            ToolTipText = KeepAwake.IsOn
                ? "Islet is holding this machine awake. Click to stop."
                : "Stops the machine sleeping and the screen dimming, until switched off.",
        };

        awake.Click += (_, _) =>
        {
            if (KeepAwake.IsOn) KeepAwake.Off();
            else KeepAwake.On(keepScreenOn: true, duration: null);
        };

        menu.Items.Add(awake);
    }

    private void AddModules(ContextMenuStrip menu)
    {
        var modules = _host.Modules
            .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var on = modules.Count(m => _host.StateOf(m.Id) == ModuleState.Running);

        // The count goes on the parent row, so the state of the group is readable
        // without opening it.
        var group = new ToolStripMenuItem(string.Format(
            CultureInfo.CurrentCulture, "Modules — {0} of {1} on", on, modules.Count))
        {
            ToolTipText = "Switch a whole feature on or off. The same list is on Islet's own page.",
        };

        foreach (var module in modules)
        {
            var state = _host.StateOf(module.Id);

            var item = new ToolStripMenuItem(module.Name)
            {
                Checked = state == ModuleState.Running,
                CheckOnClick = false,
                Enabled = state != ModuleState.Unavailable,
                ShortcutKeyDisplayString = ModuleKeyText(module),
                ToolTipText = state == ModuleState.Unavailable
                    ? module.UnavailableReason
                    : module.Description,
            };

            if (state == ModuleState.Failed)
                item.Text = $"{module.Name}  (failed — see the log)";

            var captured = module;
            item.Click += (_, _) =>
            {
                _host.Toggle(captured);

                // Record what actually happened: a module that threw on Start is off,
                // whatever the click asked for.
                _settings.SetModuleEnabled(captured.Id, _host.IsRunning(captured.Id));
                _settings.Save();
            };

            group.DropDownItems.Add(item);
        }

        menu.Items.Add(group);
    }

    /// <summary>
    /// A module's own shortcut, where it has exactly one. The catalogue files a
    /// shortcut under a heading, and for the modules that own a single action that
    /// heading is the module's name; anything ambiguous is left blank rather than
    /// guessed at.
    /// </summary>
    private static string ModuleKeyText(IModule module)
    {
        var mine = ShortcutRegistry.Shared.Bindings
            .Where(b => string.Equals(b.Action.Group, module.Name, StringComparison.Ordinal))
            .ToList();

        return mine.Count == 1 && mine[0].IsLive ? mine[0].Current.ToString() : string.Empty;
    }

    private static void AddUpdate(ContextMenuStrip menu)
    {
        // Once there is something to install, the item stops being a question and
        // becomes the action, with the version in it so nobody has to open a dialog to
        // find out what they are being offered. The menu is rebuilt every time it
        // opens, so there is nothing to keep in sync.
        var updates = UpdateCheck.Controller;
        var update = updates switch
        {
            { State: UpdateState.Ready, Staged: { } ready } => new ToolStripMenuItem(
                $"Restart to finish updating to {ready.Version.ToString(3)}")
            {
                ToolTipText = "The update has been downloaded and checked. Islet will restart.",
            },
            { State: UpdateState.Downloading } => new ToolStripMenuItem("Downloading an update…")
            {
                ToolTipText = "Open Islet to watch it, or to stop it.",
            },
            { HasOffer: true, Found: { } found } => new ToolStripMenuItem(
                $"Update to {found.Version.ToString(3)}…")
            {
                ToolTipText = "Download it, check it against its published checksum, and install it.",
            },
            _ => new ToolStripMenuItem("Check for updates…")
            {
                ToolTipText = "Asks GitHub whether a newer version exists. Sends nothing about you.",
            },
        };

        update.Click += async (_, _) => await UpdateCheck.RunAsync(null).ConfigureAwait(true);
        menu.Items.Add(update);
    }

    /// <summary>
    /// The line that exists because Windows will not let an app promote its own tray
    /// icon — see <see cref="IconIsOnTaskbar"/> for what was tried. It is only here
    /// while the icon is still folded away, so acting on it is what makes it go.
    /// </summary>
    private static void AddTaskbarHint(ContextMenuStrip menu)
    {
        if (IconIsOnTaskbar()) return;

        var hint = new ToolStripMenuItem("Show Islet's icon on the taskbar…")
        {
            ToolTipText = "Windows decides this, not Islet. Opens Settings at " +
                          "Personalisation › Taskbar; switch Islet on under " +
                          "'Other system tray icons'.",
        };

        hint.Click += (_, _) => OpenTaskbarSettings();
        menu.Items.Add(hint);
    }

    /// <summary>The running instance of a module, or null if it is off or absent.</summary>
    private T? Running<T>() where T : class, IModule
    {
        var module = _host.Modules.OfType<T>().FirstOrDefault();
        return module is not null && _host.IsRunning(module.Id) ? module : null;
    }

    /// <summary>One ports window, raised again rather than opened twice.</summary>
    private void ShowPorts()
    {
        if (_ports is { IsLoaded: true })
        {
            _ports.Activate();
            return;
        }

        _ports = new PortsWindow();
        _ports.Closed += (_, _) => _ports = null;
        _ports.Show();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;

        AlertNotifier.Attach(null);
        LayoutNotifier.Attach(null);
        _icon.Visible = false;
        _icon.Dispose();

        _drawn?.Dispose();
        _drawn = null;

        if (_drawnHandle != IntPtr.Zero)
        {
            DestroyIcon(_drawnHandle);
            _drawnHandle = IntPtr.Zero;
        }
    }
}
