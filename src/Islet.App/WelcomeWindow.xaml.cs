// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// Shown once, before anything starts.
///
/// It is a disclosure, not a permission prompt: Islet needs no Windows permission
/// to do what it does, and a dialog that asks for consent it does not need is
/// theatre. What it does instead is say plainly what is read, what is written and
/// what is never sent — and give a way out before a single module runs.
///
/// And it offers the setups, because the other thing a new person cannot know is what there
/// is to switch on. The choice to begin with is none of them.
/// </summary>
public partial class WelcomeWindow : Window
{
    private readonly Settings _settings;

    /// <param name="host">The modules the setups are about. Left out, a list is made to read the names from.</param>
    public WelcomeWindow(Settings settings, ModuleHost? host = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;

        InitializeComponent();
        PageText.Translate(this);

        var setups = new SetupPicker(settings, (host ?? ModuleList.Create(settings)).Modules, without: Tr("I will choose myself"));
        SetupHost.Content = setups;

        // The list of what it would switch on is under the choices, and may be out of sight.
        setups.Changed += () => Dispatcher.BeginInvoke(() => SetupHost.BringIntoView(), System.Windows.Threading.DispatcherPriority.Background);

        StartWithWindows.IsChecked = _settings.StartAtLogin || !StartupShortcut.IsEnabled;

        StartButton.Click += (_, _) =>
        {
            var wanted = StartWithWindows.IsChecked == true;
            if (wanted != StartupShortcut.IsEnabled)
            {
                if (wanted) StartupShortcut.Enable();
                else StartupShortcut.Disable();
            }

            _settings.StartAtLogin = StartupShortcut.IsEnabled;

            // Written down and not started: nothing runs until this window has been
            // answered, and then everything that is switched on starts together.
            if (setups.Plan is { WillSwitchOn.Count: > 0 } plan) _ = new SetupRun(plan, _settings);
            DialogResult = true;
        };

        QuitButton.Click += (_, _) => DialogResult = false;

        SourceInitialized += (_, _) =>
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            DarkTitleBar.Apply(handle);

            // SizeToContent="Height" on the first window anyone ever sees: on a short
            // screen it grows past the work area and the "Get started" button goes
            // under the taskbar, which on a first run is the whole thing broken.
            //
            // A ceiling rather than a resize, because SizeToContent runs on every
            // layout pass and would undo a SetWindowPos on the next one. WPF honours
            // MaxHeight while sizing to content, so this is the one lever that holds.
            if (Screens.FromWindow(handle) is { } screen && screen.Scale > 0)
                MaxHeight = (screen.WorkArea.Height / screen.Scale) - 8;
        };
    }
}
