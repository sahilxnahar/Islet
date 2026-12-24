// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Windows;
using Islet.Core;
using Islet.Modules.Alerts;
using Islet.Modules.Bluetooth;
using Islet.Modules.Audio;
using Islet.Modules.Automations;
using Islet.Modules.Agents;
using Islet.Modules.Camera;
using Islet.Modules.Clipboard;
using Islet.Modules.Convert;
using Islet.Modules.Capture;
using Islet.Modules.Desk;
using Islet.Modules.Dictation;
using Islet.Modules.Display;
using Islet.Modules.DynamicIsland;
using Islet.Modules.Files;
using Islet.Modules.Power;
using Islet.Modules.Network;
using Islet.Modules.Timers;
using Islet.Modules.Usage;
using Islet.Modules.Input;
using Islet.Modules.Layouts;
using Islet.Modules.Machine;
using Islet.Modules.MenuBar;
using Islet.Modules.Mixer;
using Islet.Modules.Palette;
using Islet.Modules.Pomodoro;
using Islet.Modules.Shelf;
using Islet.Modules.Radial;
using Islet.Modules.Quick;
using Islet.Modules.Snap;
using Islet.Modules.Startup;
using Islet.Modules.TextReplace;
using Islet.Modules.TrayTidy;
using Islet.Modules.Upkeep;
using Islet.Modules.Watch;
using Islet.Modules.Wallpaper;

namespace Islet.App;

/// <summary>
/// The host. One process, one tray icon, modules switched on inside it.
///
/// There is no main window: the suite lives in the notification area, and the
/// settings window is created on demand. ShutdownMode is OnExplicitShutdown so that
/// closing a module's window does not take the whole app down with it.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Nothing ever disposes a WPF Application object. OnExit is the real teardown " +
                    "hook and it disposes the tray icon; making App IDisposable would add a method " +
                    "no caller exists to call.")]
public partial class App : System.Windows.Application
{
    /// <summary>
    /// One Islet at a time. Two copies would mean two islands stacked on top of each
    /// other and two tray icons, which looks like a bug and is one.
    /// </summary>
    private static Mutex? _singleInstance;

    /// <summary>Set once this copy got past the single-instance check and really started.</summary>
    private bool _startedUp;

    /// <summary>Named so a second copy of Islet can ask this one to show itself.</summary>

    private ModuleHost? _host;
    private TrayIcon? _tray;
    private MainWindow? _main;
    private Settings? _settings;
    private UpdateController? _updates;
    private UpdateScheduler? _updateSchedule;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Without this, a crash on a background path — a bad XAML resource, a module
        // throwing on a timer — closes the app with nothing written anywhere, and the
        // user has a tray icon that silently vanished.
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write($"Unhandled: {args.Exception}");
            System.Windows.MessageBox.Show(
                $"Islet hit an error and has to close.\n\n{args.Exception.Message}\n\nThe log has the details:\n{Log.FilePath}",
                "Islet", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
            Shutdown(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Write($"Fatal: {args.ExceptionObject}");

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\Islet.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            // Double-clicking the exe, or the Start-menu entry, while Islet is already
            // in the tray means "show me Islet" — so ask the running copy to come to
            // the front and leave quietly. It used to answer with a box telling the
            // user to go and find it themselves, which is work the app can do.
            // Relay what this copy was actually asked for. Sending "show the window"
            // regardless is what made --mixer and --quick open the wrong thing.
            if (!SecondInstance.TrySend(SecondInstance.Read(e.Args)))
            {
                // A copy from before this existed, or one on its way out.
                System.Windows.MessageBox.Show("Islet is already running. Look for it in the notification area.",
                    "Islet", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            Shutdown();
            return;
        }

        if (!WindowsVersion.IsSupported)
        {
            System.Windows.MessageBox.Show(
                $"Islet needs Windows 10 version 1809 or newer.\n\nThis is {WindowsVersion.Describe()}.",
                "Islet", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }

        // A restore the user asked for is finished here, before anything has read a
        // setting. Any later and the running copy would write its own back over it.
        SettingsBackup.ApplyPending();

        _settings = Settings.Load();

        // Where the update check looks. Empty until now, which is what kept Updater
        // inert: it refuses to do anything without a repository.
        //
        // The owner is "sahilxnahar", not "SahilNahar". The first value written here was
        // a guess made before the repository was public, and it was wrong — GitHub
        // answers 404 for a repository that does not exist, which is the same answer it
        // gives for one that has published nothing, so a wrong name here is invisible
        // unless somebody checks it against the live API. Somebody did, on 20 Dec 2026.
        // Islet.Core's update checks now pin this string so the next guess fails loudly.
        Updater.Repository = Updater.Project;

        _updates = new UpdateController(_settings);
        _updates.ReadLastOutcome();
        UpdateCheck.Controller = _updates;
        // "Settings" is the nav entry GeneralSettingsView sits behind; see
        // MainWindow.BuildNav. The update card is the first thing on it.
        UpdateCheck.ShowUpdateCard = () => ShowSettings("Settings");

        // Downloads, swap scripts and the folder the previous version was kept in.
        // One sweep at startup, then never thought about again.
        UpdateApply.Tidy();

        // Must happen before the first window is created, which is why it sits here
        // rather than with the other settings-driven startup work further down.
        if (!_settings.UseHardwareRendering)
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode =
                System.Windows.Interop.RenderMode.SoftwareOnly;
        }

        // If game mode was on when Islet last stopped — a crash, a kill, a power cut
        // — the power plan and notification setting are still changed. Put them back
        // before anything else happens.
        Log.Phase("recover game mode");
        GameMode.RecoverIfInterrupted();
        DoNotDisturb.Shared.RecoverIfInterrupted();

        // Even when that module is off: a copy of Islet that was killed on battery left
        // the screen dim. After game mode, which may be holding a plan that this one set.
        PowerModule.RecoverIfInterrupted();

        // Even when that module is off: a copy of Islet that was killed may have left
        // somebody's window hidden, and nothing else will bring it back.
        DeskModule.RecoverIfInterrupted();

        // The shortcut on disk is the truth, not the flag in settings.json. If the
        // user deleted it by hand, or the app was moved so the shortcut points
        // nowhere, the setting follows the file rather than arguing with it.
        Log.Phase("check the startup shortcut");
        if (StartupShortcut.IsStale())
        {
            Log.Write("Startup shortcut points elsewhere; repointing it at this copy");
            StartupShortcut.Enable();
        }
        else if (StartupShortcut.NeedsBackgroundFlag())
        {
            // Every copy installed before this existed starts Islet with no
            // arguments, which means "open the window". Rewriting it here is what
            // makes the fix reach the people who already have Islet, instead of
            // only the ones who install it again.
            Log.Write("Startup shortcut opens the window at login; rewriting it to start in the tray");
            StartupShortcut.Enable();
        }
        _settings.StartAtLogin = StartupShortcut.IsEnabled;

        Log.Phase("register modules");
        _host = new ModuleHost();
        var expanded = e.Args.Any(a => string.Equals(a, "--expanded", StringComparison.OrdinalIgnoreCase));
        _host.Register(new DynamicIslandModule(_settings) { StartExpanded = expanded });
        _host.Register(new MenuBarModule(_settings));
        _host.Register(new MixerModule());
        _host.Register(new GameModeModule(_settings));

        // Off until asked for, like every module that watches something: this one
        // installs a system-wide keyboard hook.
        _host.Register(new TextReplaceModule());

        // Both watch something too: the clipboard module hooks the clipboard chain
        // and keeps a history on disk, and conversion shells out to ffmpeg when asked.
        _host.Register(new ClipboardModule());
        _host.Register(new ConvertModule());

        // Tier 1 and 2: a command palette on a global hotkey, keyboard window
        // snapping, and a way to see the tray icons Windows hides.
        _host.Register(new QuickModule());
        _host.Register(new PaletteModule());
        _host.Register(new SnapModule());

        // Saved arrangements of windows. Off by default, like Snap, because it moves them.
        _host.Register(new LayoutsModule());

        // Hot corners, and hiding a window in the tray. On, with both of them off
        // inside it, so that each one has a single switch.
        _host.Register(new DeskModule());
        _host.Register(new TrayTidyModule());

        // Watches what the menu bar already reads and says something when the
        // machine has been in trouble for a while. Off until asked for: it is the
        // one module that can interrupt you.
        _host.Register(new AlertsModule());
        _host.Register(new BluetoothModule());

        // Mute every microphone at once. The mute key and Win+Alt+K only reach the
        // default device, so on a call with the laptop open and a headset plugged
        // in, the laptop's own array stays live and nobody tells you. Also an
        // output priority list, and keeping an unplug from being suddenly loud.
        // Off by default: it wants a hotkey and it changes which device plays.
        _host.Register(new AudioModule());

        // A live picture of the webcam, on Ctrl+Alt+C. On by default, which is
        // safe here for a reason worth stating: enabling this module registers a
        // hot key and nothing else. The device is opened when the window opens
        // and released when it closes, so Islet is never why an indicator light
        // is on. If that ever stops being true, this default should change with it.
        _host.Register(new CameraModule());

        // A picture per screen and a folder to rotate through. On by default:
        // like the camera, enabling it only registers a hot key — nothing moves
        // until there is a folder to move through, and there is none to begin with.
        _host.Register(new WallpaperModule());

        // Brightness for every screen, including the external monitors Windows'
        // own slider cannot reach. On by default because it only reads until a
        // slider is moved; putting screens back at sign-in is the part that acts
        // unasked, and that stays off until somebody switches it on.
        _host.Register(new DisplayModule());

        // Scroll inversion for the wheel without touching the trackpad, which
        // Windows cannot do at all: its only switch is per-device, needs
        // administrator and re-enumerates the device. Plus cleaning mode, which
        // locks input so the screen can be wiped. Off by default — it installs
        // system-wide hooks and changes which way the screen moves.
        _host.Register(new InputModule());

        // Disk cleanup over a hard-coded allowlist of caches, and a face for
        // `winget upgrade`. Off by default because it deletes things, and nothing
        // is ever selected for deletion without being ticked first.
        _host.Register(new UpkeepModule());

        // Somewhere to put a file down between two folders, and a note that saves
        // itself. Off by default: it takes two hotkeys when it starts.
        _host.Register(new ShelfModule());

        // Keeps a corner of a window you cannot see in the island. On by default,
        // which is unusual for something that can act — but with no watch saved it
        // starts no capture, makes no Direct3D device, and reads nothing. It is a
        // facility until you point it at a window.
        _host.Register(new WatchModule());
        _host.Register(new MachineModule());

        // What starts when you sign in, and what each one costs. It reads when its page
        // is opened and at no other time.
        _host.Register(new StartupModule());

        // Countdown timers, a stopwatch and reminders. On by default: with nothing set it
        // reads no file and waits for nothing.
        // What this computer is connected by, and a speed test. It sends nothing until
        // somebody presses Run on its page.
        _host.Register(new NetworkModule());

        _host.Register(new TimersModule());

        // How long each app is in front. Off by default, because it is a record of what
        // somebody does. Encrypted, and in no log, backup or problem report.
        _host.Register(new UsageModule());

        // Speech into text, on this computer. Off by default, because it opens the microphone,
        // and only ever between its shortcut and the end of the sentence.
        _host.Register(new DictationModule());

        // Rename many files, find duplicates, and see what has a file open. On by default:
        // it does nothing at all until a button on its page is pressed.
        _host.Register(new FilesModule());

        // Screenshots, text and colours from the screen. Off until asked for: ShareX and
        // PowerToys do the same, and somebody may have them already.
        _host.Register(new CaptureModule());

        // What the laptop does when it is unplugged, and the theme by time of day. Off
        // until asked for: it changes the brightness, the power plan and the theme.
        var power = new PowerModule();
        _host.Register(power);
        power.Connect(new ModulePauser(_host, _settings.IsModuleEnabled));

        // A focus block, counting down in the island. On by default, and it costs one
        // object until somebody starts one: no timer, no file read, and a shortcut
        // bound to nothing.
        _host.Register(new PomodoroModule());

        // A ring of actions at the cursor, drawn from the palette's command list so
        // the two cannot drift apart. Off by default: it takes a chord.
        _host.Register(new RadialModule());

        // What your coding agents are doing. On by default, and it costs one object
        // until you open its page — the scan belongs to the view and runs only while
        // the view is on screen.
        _host.Register(new AgentsModule());

        // "When this happens, do that", with what the other modules offer the palette. Off by
        // default: it does things nobody pressed a button for.
        var automations = new AutomationsModule();
        _host.Register(automations);
        automations.Connect(_host, page => ShowSettings(page));

        // The palette offers what every other module can do, and opens their pages.
        _host.Modules.OfType<PaletteModule>().First().Connect(new PaletteHost(
            _host,
            page => ShowSettings(page),
            (module, on) =>
            {
                _settings.SetModuleEnabled(module.Id, on);
                _settings.Save();
            })
        {
            Pages = ["Home", "Shortcuts", "Settings"],
        });

        Log.Phase("create the tray icon");
        _tray = new TrayIcon(_host, _settings, () => ShowSettings(), () => Shutdown());
        Log.Phase("tray icon is on screen");

        // First run explains what Islet does and what it touches before any module
        // starts. Nothing here needs administrator, but saying so is the point.
        if (!_settings.HasSeenWelcome)
        {
            var welcome = new WelcomeWindow(_settings);
            if (welcome.ShowDialog() != true)
            {
                Log.Write("Welcome declined; exiting without starting anything");
                Shutdown();
                return;
            }

            _settings.HasSeenWelcome = true;
            _settings.Save();
        }

        foreach (var module in _host.Modules)
        {
            if (_settings.IsModuleEnabled(module)) _host.Start(module);
        }

        // For rules that begin with "when Islet starts". After the loop, so that every module
        // such a rule may ask for is running.
        automations.IsletStarted();

        // The handshake the swap helper is waiting for, answered here rather than at
        // the top of OnStartup on purpose: a process that exists is not the same as a
        // program that works, and the helper's whole job is to tell those apart. By
        // this line the tray icon is up and every module the user switched on is
        // running, which is as close to "it works" as a program can assert about
        // itself. Anything that throws before here leaves the marker unwritten, the
        // helper rolls back, and the user keeps the version they had.
        if (TokenAfter(e.Args, "--updated") is { } token) UpdateApply.ReportStarted(token);

        // Nothing happens for two minutes, nothing happens more than once a day,
        // nothing happens on a metered connection, and nothing happens at all unless
        // the user switched it on. UpdateScheduler holds all of those rules.
        _updateSchedule = new UpdateScheduler(_settings, _updates, update => _tray?.ShowUpdateFound(update));
        _updateSchedule.Start();

        // --quick opens the quick panel. Same idea as --mixer: it makes the
        // panel bindable to a hotkey by any launcher the user already has.
        if (e.Args.Any(a => string.Equals(a, "--quick", StringComparison.OrdinalIgnoreCase)) &&
            _host.Modules.OfType<QuickModule>().FirstOrDefault() is { } quickPanel &&
            _host.IsRunning(quickPanel.Id))
        {
            quickPanel.Toggle();
        }

        // --mixer opens the volume mixer straight away. Handy for a shortcut or a
        // hotkey app, and the only way to reach it without the tray.
        if (e.Args.Any(a => string.Equals(a, "--mixer", StringComparison.OrdinalIgnoreCase)) &&
            _host.Modules.OfType<MixerModule>().FirstOrDefault() is { } mixer &&
            _host.IsRunning(mixer.Id))
        {
            mixer.Toggle();
        }

        StartShowWindowListener();
        RegisterShortcuts();

        Log.Write($"Islet started on {WindowsVersion.Describe()}");
        _startedUp = true;

        // Plain `Islet.exe` opens the app window, as does --open (or --settings,
        // which people will try). --tray is what the sign-in shortcut passes, and
        // the switches that open one panel speak for themselves.
        //
        // The no-argument case is the one that matters: double-clicking the exe
        // while Islet is already running brings its window up, because the second
        // copy signals the first. Double-clicking it when Islet is NOT running used
        // to add a tray icon and show nothing at all, which looks like a program
        // that failed to start.
        //
        // --updated opens it too: the user pressed "Restart to finish" in that window
        // a few seconds ago, and showing them the new version number is the only
        // confirmation the update path gives.

        // --background is what the Startup-folder shortcut passes. Signing in is not
        // the same act as running a program: the user asked for Islet once, when they
        // turned the setting on, and what they want when they sign in is their
        // desktop, not a window. Without this the no-argument rule below applied to
        // the login shortcut too, so every morning began with Islet's window open and
        // 58 MB of built pages that stayed for the rest of the session.
        if (e.Args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var openWindow =
            e.Args.Length == 0 ||
            e.Args.Any(a => string.Equals(a, "--open", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));

        // After a restore, the page that says how it went.
        if (openWindow) ShowSettings(SettingsBackup.LastOutcome is null ? null : "Settings");
    }

    /// <summary>The argument after <paramref name="flag"/>, or null if there is not one.</summary>
    private static string? TokenAfter(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        }

        return null;
    }

    /// <summary>
    /// Open the app window, building it the first time it is asked for.
    ///
    /// It is kept rather than recreated: closing it only hides it, so a page you
    /// had scrolled and a dashboard you had running come back as you left them.
    /// </summary>

    /// <summary>
    /// Acts on what a second copy of Islet was asked to do.
    ///
    /// Islet lives in the tray, so a second copy is the ordinary case: it is what
    /// every shortcut and every hotkey bound in another launcher starts. The
    /// request is read here rather than at startup, because the startup path in
    /// this method's caller only ever runs in the FIRST copy — which is why
    /// --mixer and --quick quietly did nothing useful for as long as they existed.
    /// </summary>
    private void StartShowWindowListener()
    {
        SecondInstance.Listen(request => Dispatcher.BeginInvoke(() =>
        {
            switch (request)
            {
                case SecondInstance.Request.QuickPanel:
                    if (_host?.Modules.OfType<QuickModule>().FirstOrDefault() is { } quick &&
                        _host.IsRunning(quick.Id))
                    {
                        quick.Toggle();
                    }

                    break;

                case SecondInstance.Request.Mixer:
                    if (_host?.Modules.OfType<MixerModule>().FirstOrDefault() is { } mixer &&
                        _host.IsRunning(mixer.Id))
                    {
                        mixer.Toggle();
                    }

                    break;

                default:
                    ShowSettings();
                    break;
            }
        }));
    }

    /// <summary>
    /// Puts every action that can carry a shortcut into the registry.
    ///
    /// Almost all of them ship with no shortcut at all. A utility that claimed a
    /// dozen combinations the moment it was installed would collide with whatever
    /// the person already runs, and they would have no idea which of their keys
    /// Islet had taken. The shortcuts page is where they choose.
    ///
    /// The exception is the command palette, which has always opened with
    /// Ctrl+Alt+P and whose own setting is carried over by the module itself.
    ///
    /// A module that is switched off still gets its action listed, so the page
    /// shows the whole of Islet rather than only the parts running right now; the
    /// handler checks before acting and does nothing if the module is stopped.
    /// </summary>
    private void RegisterShortcuts()
    {
        if (_host is null) return;

        var registry = ShortcutRegistry.Shared;

        registry.Add(
            new ShortcutAction("app.window", "Islet", "Open the Islet window", default),
            () => ShowSettings());

        registry.Add(
            new ShortcutAction("app.shortcuts", "Islet", "Open the shortcuts page", default),
            () => ShowSettings("Shortcuts"));

        Bind<QuickModule>("quick.toggle", "Tools", "Show the quick panel", m => m.Toggle());
        Bind<MixerModule>("mixer.toggle", "Tools", "Show the volume mixer", m => m.Toggle());
        Bind<ConvertModule>("convert.show", "Tools", "Open Convert", m => m.Show());
        Bind<TrayTidyModule>("traytidy.show", "Tools", "Reveal hidden tray icons", m => m.ShowPanel());
        Bind<TextReplaceModule>("textreplace.list", "Tools", "Open the replacements list", m => m.ShowList());

        // StartCleaning does not return until input is unlocked, which is safe from
        // here: the thread goes on pumping inside the nested frame. Ships bound to
        // nothing, like the rest.
        Bind<InputModule>("input.cleaning", "Tools", "Start cleaning mode", m => m.StartCleaning());

        void Bind<T>(string id, string group, string name, Action<T> run) where T : class, IModule
        {
            registry.Add(new ShortcutAction(id, group, name, default), () =>
            {
                if (_host?.Modules.OfType<T>().FirstOrDefault() is not { } module) return;

                // Pressing a shortcut for a module that is switched off should do
                // nothing quietly, not throw inside the hot key pump.
                if (!_host.IsRunning(module.Id)) return;
                run(module);
            });
        }
    }
    private void ShowSettings(string? page = null)
    {
        if (_host is null || _settings is null) return;

        _main ??= new MainWindow(_settings, _host);
        _main.Reveal(page);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // A second copy, which found the mutex taken, asked the running one to
        // show itself and is now leaving. It started nothing, so there is nothing
        // to tear down — and running the teardown anyway wrote "Hot keys:
        // released", "Sensor helper stopped" and "Islet exited" into the log the
        // running copy shares, which reads exactly like the app shutting down.
        // Someone diagnosing from the log sees a shutdown that never happened.
        // Nothing was actually destroyed: StopAll has no modules, and Sensors.Stop
        // only kills a helper this process started, which is null here.
        if (!_startedUp)
        {
            base.OnExit(e);
            return;
        }

        _updateSchedule?.Dispose();
        _tray?.Dispose();
        _host?.StopAll();

        // The hotkey service outlives any one module by design: it owns a thread
        // and a message-only window, and a module Stop() only hands back its own
        // registration.
        HotKeys.Shared.Dispose();

        // The helper watches our process id and would exit on its own within a
        // couple of seconds, but an elevated process outliving the app that
        // started it — even briefly — is not a thing to leave to a timer.
        Sensors.Stop();

        _settings?.Save();

        try { _singleInstance?.ReleaseMutex(); } catch (ApplicationException) { }
        _singleInstance?.Dispose();

        Log.Write("Islet exited");

        // Last of all, and only here. The tray icon is gone, every module has been
        // stopped, the text-replacement module's keyboard hook went with it and the
        // single-instance mutex has been released — so Setup can replace these files
        // without fighting anything, and the swap helper's wait on this process id is
        // a formality rather than a race. UpdateApply explains why that ordering is
        // the whole design rather than a detail.
        var staged = _updates?.Staged;
        _updates?.Dispose();
        if (staged is not null) UpdateApply.Start(staged);

        // An update starts Islet again by itself, so only one of the two may.
        else if (BackupView.RestartWanted) BackupView.StartAgain();

        base.OnExit(e);
    }
}
