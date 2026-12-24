// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.App.Tests;

/// <summary>
/// Pictures of the pages, to look at.
///
/// Only pages that show nothing about the person or their computer beyond how busy it is.
/// The clipboard, the shelf, the replacements, Watch and Connection are left out by name.
/// </summary>
internal static class Drawing
{
    private static readonly string[] Pages =
        ["Home", "Features", "Dynamic Island", "Menu bar", "Pomodoro", "Quick panel", "Alerts", "Battery mode and dark theme", "Window snapping", "Shortcuts", "Settings"];

    private static readonly string[] Private = ["Text replacements", "Clipboard history", "Shelf and scratchpad", "Watch", "Connection"];

    internal static void All(string folder, HashSet<string> only)
    {
        foreach (var theme in (string[])["Dark", "Light", "Night sky", "Desert"])
        {
            if (Skip(theme)) continue;
            Stage.Use(theme);
            var busy = Window(running: true);
            Shoot(busy, theme, "Home");
            Hide(busy);

            var window = Window(running: false);
            Shoot(window, theme, "Home, nothing running");
            foreach (var button in Sidebar.Rows(window))
            {
                var title = (string)button.Content;
                if (Private.Contains(title) || !Pages.Contains(title)) continue;
                if (title == "Home") continue;
                button.IsChecked = true;
                Shoot(window, theme, title);
            }

            Sidebar.Go(window, "Home");
            Hide(window);

            var welcome = Stage.Show(new WelcomeWindow(new Settings(), null));
            var essentials = Stage.Under<RadioButton>(welcome).First(b => (string)b.Content == "Essentials");
            essentials.IsChecked = true;
            essentials.BringIntoView();
            Shoot(welcome, theme, "Welcome");
            welcome.Close();
        }

        if (Skip("sizes")) return;
        Stage.Use("Dark");
        foreach (var (name, width, height, scale) in ((string, double, double, double)[])
                 [("small", 820, 560, 1), ("125", 1080, 720, 1.25), ("200", 960, 540, 2)])
        {
            var window = Window(running: false);
            window.Width = width;
            window.Height = height;
            foreach (var title in (string[])["Home", "Features", "Pomodoro"])
            {
                Sidebar.Go(window, title);
                Shoot(window, "Size " + name, title, scale);
            }

            Hide(window);
        }

        var narrow = Window(running: false);
        ((System.Windows.Controls.Primitives.ToggleButton)narrow.FindName("NarrowSwitch")).IsChecked = true;
        Shoot(narrow, "Narrow", "Home");
        Hide(narrow);

        bool Skip(string name) => only.Count > 0 && !only.Contains(name);

        void Shoot(Window window, string theme, string title, double scale = 1)
        {
            Stage.Settle();
            Stage.Wait(title == "Home" ? 3500 : 150);
            Stage.Save(window, Path.Combine(folder, $"{theme} - {title}.png"), scale);
        }

        // Closing it hides it, and Home stops its timer when it is hidden.
        void Hide(Window window) => window.Hide();
    }

    /// <summary>The real window and modules, none started, except for a pretend timer and recorder.</summary>
    private static MainWindow Window(bool running)
    {
        Theme.Options.Favourites = ["layouts", "pomodoro", "mixer"];
        Theme.Options.OpenGroups = ["On screen"];
        Theme.Options.NarrowSidebar = false;

        var settings = new Settings();
        var host = new ModuleHost();
        foreach (var module in ModuleList.Create(settings).Modules)
        {
            host.Register(running && module.Id == "pomodoro"
                ? HomeChecks.Focus(() => "18:24 left", () => { })
                : running && module.Id == "capture" ? HomeChecks.Recorder(() => { }) : module);
        }

        if (running) foreach (var pretend in host.Modules.OfType<Pretend>()) host.Start(pretend);

        var window = Stage.Show(new MainWindow(settings, host));
        Application.Current.MainWindow = window;
        return window;
    }
}
