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
/// </summary>
public partial class WelcomeWindow : Window
{
    private readonly Settings _settings;

    public WelcomeWindow(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;

        InitializeComponent();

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
            DialogResult = true;
        };

        QuitButton.Click += (_, _) => DialogResult = false;

        SourceInitialized += (_, _) =>
            DarkTitleBar.Apply(new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }
}
