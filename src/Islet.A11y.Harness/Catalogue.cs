// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Camera;
using Islet.Modules.Clipboard;
using Islet.Modules.Convert;
using Islet.Modules.Mixer;
using Islet.Modules.Palette;
using Islet.Modules.Quick;
using Islet.Modules.Radial;
using Islet.Modules.Shelf;
using Islet.Modules.Snap;
using Islet.Modules.TextReplace;
using Islet.Modules.TrayTidy;
using Islet.Modules.Watch;

namespace Islet.A11y.Harness;

/// <summary>One window the checker should walk, and how to put it on screen.</summary>
/// <param name="Key">What the checker names it on the command line.</param>
/// <param name="Title">The heading the checker prints its controls under.</param>
/// <param name="Open">Builds and shows it. Throws if it cannot be built.</param>
/// <param name="Intrusive">
/// True when opening it does something to the machine beyond drawing a window —
/// turning the webcam on, capturing the screen. These are off unless the checker
/// is run with -Intrusive, and are listed as not-walked when they are off, never
/// silently dropped.
/// </param>
internal sealed record WindowEntryPoint(
    string Key,
    string Title,
    Func<OpenedWindow[]> Open,
    bool Intrusive = false);

/// <summary>
/// Every window Islet has, except the app window (the checker already walks that
/// one through the running process) and the island (another session owns that
/// module; it is reported as unwalked rather than quietly left out).
/// </summary>
internal static class Catalogue
{
    internal static IReadOnlyList<WindowEntryPoint> All { get; } =
    [
        new("quick", "Quick panel", () => [Simple(new QuickWindow())]),
        new("clipboard", "Clipboard history", OpenClipboard),
        new("cleaned-link", "Cleaned-link toast", OpenToast),
        new("switcher", "Window switcher", OpenSwitcher),
        new("tabstrip", "Tab strip", OpenTabStrip),
        new("confirm-close", "Close confirmation", OpenConfirmClose),
        new("mixer", "Volume mixer", () => [Simple(new MixerWindow())]),
        new("shelf", "Shelf", OpenShelf),
        new("scratchpad", "Scratchpad", OpenScratchpad),
        new("palette", "Command palette", () => [Simple(new PaletteWindow(new PaletteSettings()))]),
        new("radial", "Radial menu", OpenRadial),
        new("ports", "Ports", () => [Simple(new Islet.App.PortsWindow())]),
        new("welcome", "First-run screen", () => [Simple(new Islet.App.WelcomeWindow(Settings.Load()))]),
        new("convert", "Convert", () => [Simple(new ConvertWindow())]),
        new("replacements", "Text replacements", OpenReplacements),
        new("tray-reveal", "Tray tidy reveal", OpenTrayReveal),
        new("watch-picker", "Watch picker", OpenWatchPicker, Intrusive: true),
        new("camera", "Camera", OpenCamera, Intrusive: true),
    ];

    /// <summary>
    /// A window built wrong on purpose, which the checker opens under -SelfTest
    /// and requires to come back red.
    ///
    /// <para>It is deliberately not in <see cref="All"/>, so an ordinary run
    /// never sees it. A checker that is green because it looked at nothing is
    /// indistinguishable from one that is green because everything is right, and
    /// the only way to tell the two apart is to hand it something that must
    /// fail. Three faults, one of each kind the checker claims to catch: a text
    /// box with no label, a button whose whole content is an icon glyph, and a
    /// list bound straight to a record, which is how the replacements list once
    /// read a C# declaration — and the user's bank details inside it — out to a
    /// screen reader.</para>
    /// </summary>
    internal static WindowEntryPoint Broken { get; } =
        new("broken", "Deliberately broken window", OpenBroken);

    internal static WindowEntryPoint? Find(string key) =>
        string.Equals(key, Broken.Key, StringComparison.OrdinalIgnoreCase)
            ? Broken
            : All.FirstOrDefault(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase));

    private sealed record Row(string Trigger, string Expansion, bool Enabled);

    private static OpenedWindow[] OpenBroken()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };

        // Fault one: focusable, and nothing to derive a name from.
        panel.Children.Add(new TextBox { Width = 200, Margin = new Thickness(0, 0, 0, 8) });

        // Fault two: the content is a private-use glyph, which Narrator reads as
        // nothing at all.
        panel.Children.Add(new Button
        {
            Content = "\uE711",
            Width = 40,
            Margin = new Thickness(0, 0, 0, 8),
        });

        // Fault three: no item template, so every row's name is the record's
        // ToString — the exact defect that shipped once.
        var list = new ListBox
        {
            Height = 90,
            ItemsSource = new[]
            {
                new Row("@iban", "GB00 BANK 0000 0000 0000 00", true),
                new Row("@addr", "1 Example Street", true),
            },
        };

        AutomationProperties.SetName(list, "Replacements");
        panel.Children.Add(list);

        // Fault four, which is not a name at all: a binding to a property that
        // does not exist. WPF resolves it to nothing, says so only on a trace
        // source, and the label simply is not there. This is the shape of the
        // switcher's missing subtitle line, and it is here so that the harness's
        // binding watch is proved to be listening rather than assumed to be.
        var broken = new TextBlock { DataContext = new Row("x", "y", true) };
        broken.SetBinding(TextBlock.TextProperty, new Binding("ThereIsNoSuchProperty"));
        panel.Children.Add(broken);

        var window = new Window
        {
            Title = "Islet accessibility self-test",
            Width = 320,
            Height = 240,
            Content = panel,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };

        return [Simple(window)];
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// Shows a window without activating it.
    ///
    /// <para>ShowActivated matters more here than it looks. Half of these windows
    /// hide themselves on Deactivated, because a panel summoned by a hot key that
    /// stayed up after you clicked elsewhere would be a nuisance. A window that is
    /// never activated never deactivates, so the handler never runs — and as a
    /// side effect the checker does not steal the foreground from whatever the
    /// user is doing while it runs.</para>
    /// </summary>
    private static OpenedWindow Simple(Window window, Action? revive = null)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();

        var handle = new WindowInteropHelper(window).EnsureHandle();
        return new OpenedWindow(window, handle, revive ?? (() => window.Show()));
    }

    // ------------------------------------------------------------------

    private static OpenedWindow[] OpenClipboard()
    {
        var options = new ClipboardOptions();
        var store = new ClipboardStore(options);

        // The watcher is constructed but never started: starting it would hook the
        // real clipboard, and this process has no business watching what the user
        // copies. The window only needs it to paste, which nothing here does.
        var watcher = new ClipboardWatcher(options, store);

        store.Add(new ClipboardEntry
        {
            Kind = ClipboardEntryKind.Text,
            Text = Seed.MustNeverBePrinted[0],
            SourceApp = "chrome",
        });

        store.Add(new ClipboardEntry
        {
            Kind = ClipboardEntryKind.Text,
            Text = Seed.MustNeverBePrinted[1],
            SourceApp = "explorer",
            IsPinned = true,
        });

        store.Add(new ClipboardEntry
        {
            Kind = ClipboardEntryKind.Text,
            Text = "https://example.com/thing",
            OriginalText = "https://example.com/thing?utm_source=mail",
            RemovedParameters = ["utm_source"],
            SourceApp = "outlook",
        });

        return [Simple(new ClipboardHistoryWindow(store, watcher))];
    }

    /// <summary>
    /// The toast puts itself away after six seconds, which is correct and useless
    /// to a walk. Its timer is private and there is no seam for stopping it, so it
    /// is stopped by reflection — if that ever stops working the harness says so
    /// out loud rather than letting the window vanish mid-walk and reporting a
    /// clean pass over nothing.
    /// </summary>
    private static OpenedWindow[] OpenToast()
    {
        CleanedLinkToast.Show(["utm_source", "fbclid"], () => { });

        var toast = Application.Current.Windows.OfType<CleanedLinkToast>().FirstOrDefault()
            ?? throw new InvalidOperationException("the toast did not appear");

        var field = typeof(CleanedLinkToast).GetField("_life", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "CleanedLinkToast._life is gone, so the toast cannot be held open long enough to walk");

        (field.GetValue(toast) as DispatcherTimer)?.Stop();

        var handle = new WindowInteropHelper(toast).EnsureHandle();
        return [new OpenedWindow(toast, handle, () => { })];
    }

    private static OpenedWindow[] OpenSwitcher()
    {
        var window = new SwitcherWindow(null);

        // Open() builds the list from the windows really on screen and shows the
        // thing itself, so it is called in place of Show(). What it lists is the
        // user's own open windows — their titles are data, and the checker masks
        // every list row for exactly that reason.
        window.Open();

        var handle = new WindowInteropHelper(window).EnsureHandle();
        return [new OpenedWindow(window, handle, window.Open)];
    }

    /// <summary>
    /// The strip needs a group, and a group is a list of real window handles whose
    /// windows it moves about. The only handle it is given is one of ours: a one
    /// pixel window of this process's own, so that a strip with a tab in it can be
    /// walked without touching anything of the user's.
    /// </summary>
    private static OpenedWindow[] OpenTabStrip()
    {
        var decoy = new Window
        {
            Title = "Islet accessibility check",
            Width = 320,
            Height = 200,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };

        decoy.Show();
        var decoyHandle = new WindowInteropHelper(decoy).EnsureHandle();

        var group = new TabGroup();
        group.Add(decoyHandle);

        var strip = new TabStripWindow(group);
        strip.Follow();

        var handle = new WindowInteropHelper(strip).EnsureHandle();
        return [new OpenedWindow(strip, handle, strip.Follow)];
    }

    /// <summary>
    /// Built through its private constructor rather than through Ask, which wants
    /// a live WindowEntry and then blocks on ShowDialog.
    /// </summary>
    [SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "A reflection failure here must be reported as 'could not open', not crash the run.")]
    private static OpenedWindow[] OpenConfirmClose()
    {
        var ctor = typeof(ConfirmCloseWindow).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(string), typeof(string)],
            modifiers: null)
            ?? throw new InvalidOperationException("ConfirmCloseWindow's two-string constructor is gone");

        var window = (Window)ctor.Invoke([
            "Close \u201cQuarterly review\u201d?",
            "This window has unsaved work.  Islet will ask the application to close it, "
            + "the same way the close button does.",
        ]);

        return [Simple(window)];
    }

    private static OpenedWindow[] OpenShelf()
    {
        var store = new ShelfStore();
        store.Add(Seed.ShelfFiles(Log.Directory));

        return [Simple(new ShelfWindow(store, new ShelfOptions()))];
    }

    private static OpenedWindow[] OpenScratchpad()
    {
        var buffer = new ScratchpadBuffer();
        buffer.Load();

        return [Simple(new ScratchpadWindow(buffer, new ShelfOptions()))];
    }

    private static OpenedWindow[] OpenRadial()
    {
        var window = new RadialWindow();
        var options = new RadialOptions();

        window.Open(options, HotKeyModifiers.None);

        var handle = new WindowInteropHelper(window).EnsureHandle();
        return [new OpenedWindow(window, handle, () => window.Open(options, HotKeyModifiers.None))];
    }

    private static OpenedWindow[] OpenReplacements()
    {
        var store = new ReplacementStore();
        store.Load();

        return [Simple(new ReplacementsWindow(store))];
    }

    private static OpenedWindow[] OpenTrayReveal() => [Simple(new RevealWindow())];

    private static OpenedWindow[] OpenWatchPicker()
    {
        // Screen capture is a 2004 API and Islet's floor is 1809, so the module
        // guards every call site. On an older machine the picker is reported as
        // not reached, with this as the reason, rather than quietly skipped.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            throw new InvalidOperationException(
                "the picker needs Windows 10 2004 for screen capture; this machine is older");
        }

        var device = CaptureDevice.Create()
            ?? throw new InvalidOperationException("Direct3D would not give this machine a capture device");

        return [Simple(new WatchPicker(device, null))];
    }

    private static OpenedWindow[] OpenCamera()
    {
        var options = new CameraOptions();
        return [Simple(new CameraWindow(options))];
    }
}
