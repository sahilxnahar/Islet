// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Drawing;
using System.Globalization;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Islet.Core;
using Islet.Modules.Alerts;
using Islet.Modules.Convert;
using Islet.Modules.Mixer;
using Islet.Modules.Quick;
using Islet.Modules.Shelf;

namespace Islet.App;

/// <summary>
/// The notification-area icon and its menu.
///
/// The icon is drawn in code rather than shipped as a .ico, so that it is always the
/// right size for the user's DPI and the repository holds no binary blob nobody can
/// diff.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ModuleHost _host;
    private readonly Settings _settings;
    private readonly Action _showSettings;
    private readonly Action _quit;
    private Icon? _drawn;
    private PortsWindow? _ports;

    public TrayIcon(ModuleHost host, Settings settings, Action showSettings, Action quit)
    {
        _host = host;
        _settings = settings;
        _showSettings = showSettings;
        _quit = quit;

        _drawn = CreateIcon(SystemInformation.SmallIconSize.Width);

        _icon = new NotifyIcon
        {
            Icon = _drawn,
            Text = "Islet",
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };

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

        // Clicking the notification opens Islet, which is where the alerts page and
        // its list of what has fired are.
        _icon.BalloonTipClicked += (_, _) => _showSettings();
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
        _icon.ShowBalloonTip(10_000, alert.Title, alert.Message, ToolTipIcon.Warning);
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        menu.Opening += (_, _) => Rebuild(menu);
        Rebuild(menu);
        return menu;
    }

    private void Rebuild(ContextMenuStrip menu)
    {
        menu.Items.Clear();

        foreach (var module in _host.Modules)
        {
            var state = _host.StateOf(module.Id);

            var item = new ToolStripMenuItem(module.Name)
            {
                Checked = state == ModuleState.Running,
                CheckOnClick = false,
                Enabled = state != ModuleState.Unavailable,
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

            menu.Items.Add(item);
        }

        menu.Items.Add(new ToolStripSeparator());

        // The mixer is the one module you open rather than merely switch on, so
        // it gets an action of its own above the tick-list it also appears in.
        if (_host.Modules.OfType<MixerModule>().FirstOrDefault() is { } mixer &&
            _host.IsRunning(mixer.Id))
        {
            var volume = new ToolStripMenuItem("Volume mixer…");
            volume.Click += (_, _) => mixer.Toggle();
            menu.Items.Add(volume);
        }

        // Three finished helpers sat in Islet.Core with nothing calling them:
        // Ports, KeepAwake and QuickActions. The menu is where they belong — each
        // is one click away from here, and only one of them needs a window.
        var ports = new ToolStripMenuItem("Ports…")
        {
            ToolTipText = "What is listening on which port, and whose it is.",
        };
        ports.Click += (_, _) => ShowPorts();
        menu.Items.Add(ports);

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

        if (_host.Modules.OfType<QuickModule>().FirstOrDefault() is { } quick &&
            _host.IsRunning(quick.Id))
        {
            var panel = new ToolStripMenuItem("Quick panel…")
            {
                ToolTipText = "Dark mode, desktop icons, hidden files, keep awake, Recycle Bin.",
            };
            panel.Click += (_, _) => quick.Toggle();
            menu.Items.Add(panel);
        }

        if (_host.Modules.OfType<ConvertModule>().FirstOrDefault() is { } convert &&
            _host.IsRunning(convert.Id))
        {
            var files = new ToolStripMenuItem("Convert files…")
            {
                ToolTipText = "Images through Windows own codecs; audio and video if ffmpeg is installed.",
            };
            files.Click += (_, _) => convert.Show();
            menu.Items.Add(files);
        }


        // The shelf and the scratchpad are things you open rather than merely switch
        // on, so each wants an action here as well as its tick in the list below.
        if (_host.Modules.OfType<ShelfModule>().FirstOrDefault() is { } shelf &&
            _host.IsRunning(shelf.Id))
        {
            var panel = new ToolStripMenuItem("Shelf…")
            {
                ToolTipText = "Somewhere to drop files on their way somewhere else.",
            };
            panel.Click += (_, _) => shelf.ShowShelf();
            menu.Items.Add(panel);

            var note = new ToolStripMenuItem("Scratchpad…")
            {
                ToolTipText = "A plain note that saves itself.",
            };
            note.Click += (_, _) => shelf.ShowScratchpad();
            menu.Items.Add(note);
        }
        menu.Items.Add(new ToolStripSeparator());

        // The app window, which is also what double-clicking the icon does. It is
        // first in this group and named for the app, not for "settings", because it
        // is the whole of Islet rather than a preferences sheet.
        var open = new ToolStripMenuItem("Open Islet") { Font = new Font(menu.Font, FontStyle.Bold) };
        open.Click += (_, _) => _showSettings();
        menu.Items.Add(open);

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

        menu.Items.Add(new ToolStripSeparator());

        var quit = new ToolStripMenuItem("Quit Islet");
        quit.Click += (_, _) => _quit();
        menu.Items.Add(quit);
    }

    /// <summary>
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


    /// <summary>The island, in miniature: a filled pill.</summary>
    private static Icon CreateIcon(int size)
    {
        if (size < 16) size = 16;

        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var height = Math.Max(4, (int)Math.Round(size * 0.42));
            var width = Math.Max(8, (int)Math.Round(size * 0.86));
            var x = (size - width) / 2f;
            var y = (size - height) / 2f;
            var radius = height / 2f;

            using var path = new GraphicsPath();
            path.AddArc(x, y, radius * 2, height, 90, 180);
            path.AddArc(x + width - radius * 2, y, radius * 2, height, 270, 180);
            path.CloseFigure();

            using var fill = new LinearGradientBrush(
                new PointF(x, y), new PointF(x + width, y + height),
                Color.FromArgb(255, 125, 211, 252),
                Color.FromArgb(255, 167, 139, 250));

            g.FillPath(fill, path);
        }

        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        AlertNotifier.Attach(null);
        _icon.Visible = false;
        _icon.Dispose();
        _drawn?.Dispose();
        _drawn = null;
    }
}
