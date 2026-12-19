// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Automation;

namespace Islet.Modules.TrayTidy;

/// <summary>Where an icon currently sits.</summary>
internal enum TrayPlacement
{
    /// <summary>Drawn on the taskbar itself.</summary>
    Taskbar = 0,

    /// <summary>Tucked into the hidden-icons flyout behind the chevron.</summary>
    Hidden = 1,
}

/// <summary>A live notification-area icon, as the shell is showing it right now.</summary>
/// <param name="Name">The accessible name, which is the icon's current tooltip —
/// so it is up to date in a way the registry's recorded tooltip is not.</param>
/// <param name="ClassName">The shell's own class for the button, which is how
/// the fixed controls are told apart from application icons.</param>
internal sealed record LiveTrayIcon(string Name, TrayPlacement Placement, string ClassName);

/// <summary>
/// Reads the notification area through UI Automation, and clicks icons in it.
///
/// Why UI Automation and not the usual trick: on Windows 11 the tray is a XAML
/// island with no child windows at all. <c>TrayNotifyWnd</c> has zero children and
/// there is no <c>ToolbarWindow32</c> anywhere in <c>Shell_TrayWnd</c>, so
/// <c>TB_GETBUTTON</c> and cross-process reads have nothing to aim at. UI
/// Automation is the only interface left that can see these icons, and it is a
/// documented one.
///
/// The cost is that the hidden icons only exist in the tree while the flyout is
/// open, so reading them means opening it for a moment. That is visible, and the
/// module tells the user so rather than pretending otherwise.
/// </summary>
internal static class TrayScanner
{
    private const string TaskbarClass = "Shell_TrayWnd";
    private const string OverflowClass = "TopLevelWindowForOverflowXamlIsland";
    /// <summary>
    /// The chevron's accessible name is not stable: it reads "Show Hidden Icons"
    /// normally and "Show Hidden Icons Hide" while the flyout is open, so it is
    /// matched on this fragment rather than compared whole. That makes finding it
    /// language-dependent, which is a real limit and is written down in the README.
    /// </summary>
    private const string ChevronNameFragment = "Hidden Icons";

    /// <summary>
    /// Classes the shell uses for its own fixed controls — clock, volume, network,
    /// battery, show-desktop. They are not application icons and have no registry
    /// row, so listing them alongside the things a user can actually tidy would be
    /// noise.
    /// </summary>
    private static readonly string[] ShellChromeClasses =
    [
        "SystemTray.OmniButton",
        "SystemTray.OmniButtonCenter",
        "SystemTray.AccentButton",
        "SystemTray.ShowDesktopButton",
    ];

    /// <summary>Automation id Explorer gives every icon drawn on the taskbar.</summary>
    private const string TaskbarIconId = "SystemTrayIcon";

    /// <summary>Automation id it gives every icon inside the flyout.</summary>
    private const string OverflowIconId = "NotifyItemIcon";

    /// <summary>
    /// Icons currently drawn on the taskbar. This includes the shell's own clock,
    /// volume and network, which are not application icons and are filtered by the
    /// caller — the scanner reports what is there rather than guessing intent.
    /// </summary>
    internal static IReadOnlyList<LiveTrayIcon> ReadTaskbar()
    {
        var taskbar = Taskbar();
        if (taskbar is null) return [];

        return Collect(taskbar, TaskbarIconId, TrayPlacement.Taskbar)
            .Where(i => !ShellChromeClasses.Contains(i.ClassName, StringComparer.Ordinal))
            .Where(i => !i.Name.Contains(ChevronNameFragment, StringComparison.Ordinal))
            .ToList();
    }

    /// <summary>
    /// Icons in the hidden-icons flyout. Opens the flyout, reads it and closes it
    /// again; the flyout is on screen for a fraction of a second while this runs.
    /// Returns an empty list when there is no chevron, which is what Windows shows
    /// when nothing is hidden.
    /// </summary>
    internal static IReadOnlyList<LiveTrayIcon> ReadHidden()
    {
        if (!OpenFlyout()) return [];

        try
        {
            var flyout = Flyout();
            return flyout is null ? [] : Collect(flyout, OverflowIconId, TrayPlacement.Hidden);
        }
        finally
        {
            CloseFlyout();
        }
    }

    /// <summary>
    /// Clicks a hidden icon, by the name <see cref="ReadHidden"/> gave for it.
    ///
    /// The flyout has to be open for the icon to exist, so this opens it, invokes
    /// and lets the click close it. Returns false when the icon is no longer there,
    /// which happens routinely: its application may have exited since the scan.
    /// </summary>
    internal static bool InvokeHidden(string name)
    {
        if (!OpenFlyout()) return false;

        var invoked = false;
        try
        {
            var flyout = Flyout();
            if (flyout is null) return false;

            foreach (AutomationElement element in Find(flyout, OverflowIconId))
            {
                if (!NameMatches(element, name)) continue;

                if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)
                    && pattern is InvokePattern invoke)
                {
                    invoke.Invoke();
                    invoked = true;
                }

                break;
            }
        }
        catch (ElementNotAvailableException)
        {
            // The flyout closed under us. Nothing was clicked; say so.
        }
        finally
        {
            // Invoking usually dismisses the flyout itself. Closing an already
            // closed flyout is harmless, and leaving one open would be rude.
            if (!invoked) CloseFlyout();
        }

        return invoked;
    }

    /// <summary>True when the shell is showing a chevron, i.e. something is hidden.</summary>
    internal static bool HasHiddenIcons() => Chevron() is not null;

    /// <summary>
    /// Whether this element is the icon the caller asked for.
    ///
    /// The whole accessible name cannot be compared, because for many icons it is
    /// the tooltip and the tooltip carries live status: "NordVPN Disconnected"
    /// becomes "NordVPN Connected", "Steam" becomes "Steam - synchronizing". Only
    /// the first line is stable enough to identify an icon by, so an exact match
    /// is tried first and the first line is the fallback.
    /// </summary>
    private static bool NameMatches(AutomationElement element, string name)
    {
        try
        {
            var current = element.Current.Name;
            if (current is null) return false;

            return string.Equals(current, name, StringComparison.Ordinal)
                || string.Equals(FirstLine(current), FirstLine(name), StringComparison.Ordinal);
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
    }

    private static string FirstLine(string value) => value.Split('\n', 2)[0].Trim();

    private static List<LiveTrayIcon> Collect(
        AutomationElement scope, string automationId, TrayPlacement placement)
    {
        var icons = new List<LiveTrayIcon>();

        try
        {
            foreach (AutomationElement element in Find(scope, automationId))
            {
                string name;
                try
                {
                    name = element.Current.Name;
                }
                catch (ElementNotAvailableException)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(name)) continue;

                string className;
                try
                {
                    className = element.Current.ClassName ?? string.Empty;
                }
                catch (ElementNotAvailableException)
                {
                    className = string.Empty;
                }

                icons.Add(new LiveTrayIcon(name, placement, className));
            }
        }
        catch (ElementNotAvailableException)
        {
            // The taskbar was rebuilt mid-scan — Explorer restarting, usually.
            // Whatever was collected before that is still true.
        }

        return icons;
    }

    private static AutomationElementCollection Find(AutomationElement scope, string automationId) =>
        scope.FindAll(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));

    private static AutomationElement? Taskbar()
    {
        try
        {
            return AutomationElement.RootElement.FindFirst(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, TaskbarClass));
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }

    private static AutomationElement? Flyout()
    {
        try
        {
            return AutomationElement.RootElement.FindFirst(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, OverflowClass));
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }

    private static AutomationElement? Chevron()
    {
        var taskbar = Taskbar();
        if (taskbar is null) return null;

        try
        {
            foreach (AutomationElement candidate in Find(taskbar, TaskbarIconId))
            {
                var name = candidate.Current.Name;
                if (name is not null && name.Contains(ChevronNameFragment, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }

            return null;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }

    private static bool OpenFlyout()
    {
        if (Flyout() is not null) return true;

        var chevron = Chevron();
        if (chevron is null) return false;

        try
        {
            if (!chevron.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)
                || pattern is not InvokePattern invoke)
            {
                return false;
            }

            invoke.Invoke();
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }

        // The flyout is an animated XAML popup: it is not in the tree the instant
        // Invoke returns. Poll rather than sleep a fixed amount, so a fast machine
        // is not punished and a slow one is not cut off.
        for (var i = 0; i < 25; i++)
        {
            if (Flyout() is not null) return true;
            Thread.Sleep(40);
        }

        return false;
    }

    private static void CloseFlyout()
    {
        var chevron = Chevron();
        if (chevron is null || Flyout() is null) return;

        try
        {
            // Invoking the chevron again toggles the flyout shut. Sending Escape
            // would do it too, but that goes to whatever has focus, which may not
            // be the flyout by the time it arrives.
            if (chevron.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)
                && pattern is InvokePattern invoke)
            {
                invoke.Invoke();
            }
        }
        catch (ElementNotAvailableException)
        {
            // Already gone, which is the outcome wanted.
        }
    }
}
