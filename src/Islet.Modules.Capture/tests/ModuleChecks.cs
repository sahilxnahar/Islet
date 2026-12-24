// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using Islet.Core;

namespace Islet.Modules.Capture.Tests;

internal static partial class Checks
{
    private static void OptionsChecks()
    {
        Console.WriteLine("Settings");

        Check("kept in the throwaway folder", CaptureOptions.FilePath.Contains("islet-checks", StringComparison.Ordinal));
        Check("nothing saved is the defaults", CaptureOptions.Load() is { Folder: "", Delay: 0, Format: PictureFormat.Png, KeepLineBreaks: false });

        var options = new CaptureOptions { Folder = @"C:\Somewhere", Format = PictureFormat.Jpeg, Delay = 5, Language = "en-GB", KeepLineBreaks = true, ColourFormat = ColourFormat.Hsl };
        options.Remember(new Rgb(1, 2, 3));
        options.Save();
        Check("what is saved comes back", CaptureOptions.Load().ToJson() == options.ToJson());

        var odd = CaptureOptions.Parse("""{ "Folder": null, "Language": null, "Delay": 7, "Format": 9, "RecentColours": ["#010203", "red", null] }""");
        Check("a file somebody has edited is put right", odd is { Folder: "", Language: "", Delay: 0, Format: PictureFormat.Png, RecentColours: ["#010203"] });

        File.WriteAllText(CaptureOptions.FilePath, "{ not json");
        Check("a broken one is not a crash", CaptureOptions.Load().Folder.Length == 0);
        File.Delete(CaptureOptions.FilePath);

        var many = new CaptureOptions();
        for (var i = 0; i < 20; i++) many.Remember(new Rgb((byte)i, 0, 0));
        many.Remember(new Rgb(15, 0, 0));
        Check("the last few colours, newest first and none twice",
            many.RecentColours.Count == CaptureOptions.MostColours && many.RecentColours[0] == "#0F0000" && many.RecentColours.Distinct().Count() == many.RecentColours.Count);
    }

    private static void ModuleChecks()
    {
        Console.WriteLine("The module");

        using var module = new CaptureModule();
        Check("off until somebody switches it on", !module.EnabledByDefault);

        var before = ShortcutRegistry.Shared.Bindings.Count;
        module.Start();
        module.Start();
        var mine = ShortcutRegistry.Shared.Bindings.Where(b => b.Action.Id.StartsWith("capture.", StringComparison.Ordinal)).ToList();
        Check("eleven entries on the shortcuts page, once", mine.Count == 11 && ShortcutRegistry.Shared.Bindings.Count == before + 11);
        Check("none of which takes a key by itself", mine.TrueForAll(b => b.Current.IsEmpty));

        var commands = module.Commands().ToList();
        Check("every tool is offered by name, and the three delays",
            CaptureModule.Actions.All(a => commands.Any(c => c.Id == a.Id)) && commands.Count == 13);
        Check("and recording, but not stopping it while there is nothing to stop",
            commands.Any(c => c.Id == "capture.record") && commands.Any(c => c.Id == "capture.trim") && !commands.Any(c => c.Id is CaptureModule.StopId or CaptureModule.PauseId));
        module.DoRecording(CaptureModule.StopId);
        module.DoRecording(CaptureModule.PauseId);
        Check("whose shortcuts then do nothing", module.Recording is { IsBusy: false });
        Check("each under an id of its own", commands.Select(c => c.Id).Distinct().Count() == commands.Count && commands.TrueForAll(c => c.Id.StartsWith("capture.", StringComparison.Ordinal)));
        Check("and each gets the palette out of the way first", commands.TrueForAll(c => c.OpensWindow && c.Title.Length > 0));

        Check("nothing is open while nothing is asked for", module.Capturer is { IsOpen: false, Windows.Count: 0 });
        module.Stop();
        Check("stopping gives all of it back", ShortcutRegistry.Shared.Bindings.Count == before && module.Capturer is null);
    }

    private static void PageChecks()
    {
        Console.WriteLine("What a screen reader is told");

        var options = new CaptureOptions { Language = "xx-YY" };
        options.Remember(new Rgb(0x1E, 0x88, 0xE5));
        var page = new CaptureSettingsView(options);
        Lay(page);
        Check("every control on the page has a name", Unnamed(page).Count == 0);

        var breaks = Find<CheckBox>(page).Single(c => (string)c.Content == "Keep the line breaks");
        var peer = new CheckBoxAutomationPeer(breaks);
        ((IToggleProvider)peer).Toggle();
        Check("a screen reader's press on the switch counts", options.KeepLineBreaks);
        ((IToggleProvider)peer).Toggle();
        Check("both ways", !options.KeepLineBreaks);
        Check("looking at the page does not change a language that is not installed", options.Language == "xx-YY");

        Find<Button>(page).Single(b => AutomationProperties.GetName(b) == "Copy #1E88E5").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check("a recent colour can be copied again", _copied!.GetText() == "#1E88E5");

        var session = Session();
        session.Step(1, 0, false);
        var capturer = new Capturer(options) { PickFolder = _ => null };
        var window = new OverlayWindow(session, session.Screens.Screens[0], capturer, () => ColourFormat.Hex);
        KeyChecks(window, session);
        session.Confirm();
        Lay((FrameworkElement)window.Content);
        Check("the bar comes up once an area is chosen", window.Bar is not null);
        Check("and every control on it has a name", window.Bar is not null && Unnamed(window.Bar).Count == 0);

        var hide = Find<RadioButton>(window.Bar!).Single(r => AutomationProperties.GetName(r).StartsWith("Hide", StringComparison.Ordinal));
        ((ISelectionItemProvider)new RadioButtonAutomationPeer(hide)).Select();
        Check("a screen reader can choose a tool", session.Drawing.Kind == MarkKind.Hide);
        window.Close();

        foreach (var other in (Window[])[new TextWindow(Pixels.Blank(10, 10), options), new QrWindow(Pixels.Blank(10, 10))])
        {
            Lay((FrameworkElement)other.Content);
            Check($"\"{other.Title}\" has names for all of it", Unnamed((FrameworkElement)other.Content).Count == 0);
            other.Close();
        }

        RecordingPageChecks();
    }

    private static void Lay(FrameworkElement element)
    {
        element.Measure(new Size(900, 2000));
        element.Arrange(new System.Windows.Rect(0, 0, 900, 2000));
        element.UpdateLayout();
    }

    private static List<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        Look(root);
        return found;

        void Look(DependencyObject at)
        {
            if (at is T match) found.Add(match);
            foreach (var child in LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>()) Look(child);
        }
    }

    private static List<Control> Unnamed(DependencyObject root) =>
        Find<Control>(root).Where(c => c is Button or CheckBox or RadioButton or ComboBox or TextBox or Slider or ProgressBar &&
            string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c)?.GetName())).ToList();
}
