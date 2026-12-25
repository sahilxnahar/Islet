// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Presenter.Tests;

internal static partial class Checks
{
    private static bool Until(Func<bool> done, int milliseconds = 3000)
    {
        var began = Stopwatch.GetTimestamp();
        while (!done())
        {
            if (Stopwatch.GetElapsedTime(began).TotalMilliseconds > milliseconds) return false;
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(2);
        }

        return true;
    }

    private static bool HasThread() => _module!.Tools.IsRunning;

    private static PresenterModule? _module;

    private static void ThreadChecks()
    {
        var windows = new PretendWindows();
        using var module = _module = new PresenterModule { OpenScenery = () => windows };
        module.Start();
        Check("switched on, it has no thread and has opened nothing", !HasThread() && windows.Did.Count == 0);
        module.Tools.Do(s => s.Undo(), onlyIfRunning: true);
        Check("and what makes no sense with nothing on starts none", !HasThread());

        module.Tools.Do(s => s.Dim(true));
        Check("the first tool brings the thread", HasThread() && Until(() => module.Tools.State.Dimmed));

        // The app is busy: this thread does nothing but wait, and runs nothing that was sent to it.
        module.Tools.Do(_ => windows.EscapePressed!());
        SpinWait.SpinUntil(() => { Thread.Sleep(5); return !HasThread() && windows.On.Count == 0; }, TimeSpan.FromSeconds(10));
        Check("Escape works while the app itself is busy, and the thread goes with the last tool", !HasThread() && windows.On.Count == 0);

        module.Tools.Do(AllOn);
        Until(() => module.Tools.State.Keys);
        module.Tools.Do(_ => throw new InvalidOperationException("pretend trouble"));
        Check("something that goes wrong ends everything rather than leave it covered", Until(() => !HasThread() && windows.On.Count == 0));

        for (var i = 0; i < 40; i++)
        {
            module.Tools.Do(s => s.ShowRings(true));
            module.Tools.Do(s => s.End());
            if (i % 3 == 0) Thread.Sleep(3);
        }

        module.Tools.Do(s => s.ShowKeys(true));
        Check("on and off again quickly loses nothing that was asked for", Until(() => module.Tools.State is { Keys: true, Rings: false }));

        var began = Stopwatch.GetTimestamp();
        module.Stop();
        Check("switching the module off ends everything before it returns", windows.On.Count == 0 && !HasThread() && windows.EscapePressed is null);
        Check("at once", Stopwatch.GetElapsedTime(began).TotalMilliseconds < 1000, $"{Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        module.Start();
        module.Tools.Do(_ => Thread.Sleep(4000));
        began = Stopwatch.GetTimestamp();
        module.Stop();
        Check("and one that hangs does not hang Islet with it", Stopwatch.GetElapsedTime(began).TotalSeconds < 3);
        Check("it ends when it can", Until(() => !HasThread(), 4000));
        _module = null;
    }

    private static void OptionChecks()
    {
        File.Delete(PresenterOptions.FilePath);
        Check("it is off until somebody switches it on", !new PresenterModule().EnabledByDefault);
        Check("the file is where the others are", PresenterOptions.FilePath == Path.Combine(Log.Directory, "presenter.json"));
        Check("without a file there are sensible choices", PresenterOptions.Load() == new PresenterOptions());
        var chosen = new PresenterOptions
        {
            Colour = "#2F80ED", Weight = 12, ZoomLevel = 3, DimAmount = 0.65, RingOnClicks = false, RingRoundPointer = false, ToolbarLeftOutOfCaptures = false,
        };
        chosen.Save();
        Check("what is chosen is there the next time", PresenterOptions.Load() == chosen);

        File.WriteAllText(PresenterOptions.FilePath, "{ not json");
        Check("a damaged file is no trouble", PresenterOptions.Load() == new PresenterOptions());
        var silly = PresenterOptions.Parse("""{ "Colour": "blue", "Weight": 9000, "ZoomLevel": 0, "DimAmount": 7 }""");
        Check("nothing in it can make a screen that cannot be used",
            silly.Colour == PresenterOptions.Colours[0] && silly.Weight == 40 && silly.ZoomLevel == 1.25 && silly.DimAmount == DimSheet.Darkest, silly.ToString());
        Check("not even null", PresenterOptions.Parse("null") == new PresenterOptions() && PresenterOptions.Parse("""{ "Colour": null }""").Ink == new PresenterOptions().Ink);
        File.Delete(PresenterOptions.FilePath);
    }

    /// <summary>
    /// What Windows, PowerToys, ShareX and the other modules have when nobody has changed
    /// anything, as far as is known.
    /// </summary>
    private static readonly string[] Taken =
    [
        // ShareX.
        "PrintScreen", "Ctrl+PrintScreen", "Alt+PrintScreen", "Shift+PrintScreen", "Ctrl+Shift+PrintScreen",

        // PowerToys: ZoomIt, Find My Mouse, Mouse Highlighter, Crosshairs, and the rest.
        "Ctrl+1", "Ctrl+2", "Ctrl+3", "Ctrl+4", "Ctrl+5", "Ctrl+6", "Ctrl+7", "Ctrl+8", "Win+Shift+F", "Win+Shift+H", "Win+Alt+P",
        "Win+Shift+C", "Win+Ctrl+T", "Win+Shift+M", "Win+Shift+T", "Win+Shift+V", "Alt+Space", "Win+Alt+Space", "Ctrl+Alt+V", "Win+Shift+Backtick",

        // Islet.
        "Ctrl+Shift+Space", "Ctrl+Alt+Shift+M", "Ctrl+Alt+Shift+T", "Ctrl+Alt+R", "Ctrl+Alt+W", "Ctrl+Alt+C", "Ctrl+Alt+V",
        "Ctrl+Alt+H", "Ctrl+Alt+P", "Ctrl+Alt+D", "Ctrl+Alt+Left", "Ctrl+Alt+Right",
    ];

    private static void CommandChecks()
    {
        var windows = new PretendWindows();
        using var module = new PresenterModule { OpenScenery = () => windows };
        Check("nothing is offered while it is off", !module.Commands().Any());
        module.Start();
        var off = module.Commands().ToList();
        Check("listing what it offers opens nothing", !module.Tools.IsRunning && windows.Did.Count == 0);
        Check("each command has a name that begins with the module's, and only one", off.All(c => c.Id.StartsWith("presenter.", StringComparison.Ordinal)) && off.DistinctBy(c => c.Id).Count() == off.Count);
        Check("with nothing on there is nothing to end or clear", off.All(c => c.Id is not ("presenter.end" or "presenter.clear")));

        foreach (var id in off.Select(c => c.Id))
        {
            var start = module.Commands().Single(c => c.Id == id);
            start.Run(default);
            Until(() => module.Commands().Single(c => c.Id == id).Title != start.Title);
            var stop = module.Commands().Single(c => c.Id == id);
            Check($"{id} says what it will do: “{start.Title}”, then “{stop.Title}”", start.Title != stop.Title);
            stop.Run(default);
            Check("  and the second undoes the first", Until(() => module.Commands().Single(c => c.Id == id).Title == start.Title));
            module.Tools.End(TimeSpan.FromSeconds(2));
        }

        module.Tools.Do(AllOn);
        Until(() => module.Tools.State.Keys);
        Check("with everything on they can be ended and the drawing cleared", module.Commands().Count(c => c.Id is "presenter.end" or "presenter.clear") == 2);
        module.Commands().Single(c => c.Id == "presenter.end").Run(default);
        Check("and ended means all of it", Until(() => !module.Tools.State.IsAnything && windows.On.Count == 0));

        var shortcuts = module.Shortcuts;
        Check("one shortcut has a key, and the others wait to be given one", shortcuts.Count(s => !s.Default.IsEmpty) == 1);
        var key = PresenterModule.DefaultShortcut;
        Check("it is Ctrl, Alt, Shift and P", key.ToString() == "Ctrl+Alt+Shift+P");
        Check("which nobody else uses", Taken.All(t => HotKey.TryParse(t, out var theirs) && theirs != key), Taken.FirstOrDefault(t => !HotKey.TryParse(t, out _)));
        Check("nor an editor or a browser", !ShadowedShortcuts.Known.Contains(key));
        Check("the names in the shortcut list never change", string.Join(' ', shortcuts.Select(s => s.Id)) ==
            "presenter.toolbar presenter.draw presenter.zoom presenter.dim presenter.pointer presenter.keys presenter.undo presenter.clear presenter.end");
        Check("and are in it while the module is on", ShortcutRegistry.Shared.Bindings.Count(b => b.Action.Id.StartsWith("presenter.", StringComparison.Ordinal)) == shortcuts.Length);
        module.Stop();
        Check("and gone when it is off", !ShortcutRegistry.Shared.Bindings.Any(b => b.Action.Id.StartsWith("presenter.", StringComparison.Ordinal)));
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    private static void PageChecks()
    {
        File.Delete(PresenterOptions.FilePath);
        var windows = new PretendWindows();
        using var module = new PresenterModule { OpenScenery = () => windows };
        module.Start();
        var page = (PresenterSettingsView)module.CreateSettingsView();
        Check("looking at the page changes nothing", !File.Exists(PresenterOptions.FilePath) && !module.Tools.IsRunning);
        Check("everything on it has a name for a screen reader",
            All<Control>(page).Where(c => c is ButtonBase or ComboBox).All(c => AutomationProperties.GetName(c).Length > 0));
        var text = string.Join('\n', All<TextBlock>(page).Select(t => t.Text));
        Check("it says how to get out", text.Contains("Escape ends everything", StringComparison.Ordinal));
        Check("it says what people see when the screen is shared", text.Contains("Share the whole screen", StringComparison.Ordinal) && text.Contains("only that window", StringComparison.Ordinal));
        Check("it says that a zoom stands still", text.Contains("a film stands still", StringComparison.Ordinal));
        Check("it says that typing is never shown", text.Contains("never what you type", StringComparison.Ordinal));

        var out1 = All<CheckBox>(page).Single(c => AutomationProperties.GetName(c).Contains("toolbar", StringComparison.Ordinal));
        out1.IsChecked = false;
        Check("a tick is saved at once, however it was made", !PresenterOptions.Load().ToolbarLeftOutOfCaptures);
        var dark = All<ComboBox>(page).Single(c => AutomationProperties.GetName(c).StartsWith("How dark", StringComparison.Ordinal));
        dark.SelectedIndex = dark.Items.Count - 1;
        Check("and so is a choice", PresenterOptions.Load().DimAmount == 0.8);

        // The toolbar, by itself: nothing is shown.
        var (stage, its) = Set();
        var bar = new ToolbarView(stage);
        stage.Changed += bar.Refresh;
        var buttons = bar.Buttons.ToList();
        Check("every button on the toolbar has a name, and shows it to a mouse", buttons.All(b => AutomationProperties.GetName(b).Length > 0 && b.ToolTip is ToolTip));
        Check("no two have the same", buttons.Select(AutomationProperties.GetName).Distinct().Count() == buttons.Count);
        Check("all of them can be reached with the keyboard", buttons.All(b => b.Focusable && b.IsTabStop));
        ToggleButton Named(string start) => (ToggleButton)buttons.Single(b => AutomationProperties.GetName(b).StartsWith(start, StringComparison.Ordinal));

        Check("the colours are away while there is nothing to draw with", ((FrameworkElement)bar.FindName("Inks")).Visibility == Visibility.Collapsed);
        Named("Arrow").IsChecked = true;
        Check("choosing a tool chooses it, also for a screen reader", stage.Tool == Tool.Arrow && !Named("Mouse").IsChecked!.Value);
        Check("and brings the colours", ((FrameworkElement)bar.FindName("Inks")).Visibility == Visibility.Visible);
        Named("Blue").IsChecked = true;
        Named("Thick").IsChecked = true;
        Check("a colour and a width are remembered", stage.Options is { Colour: "#2F80ED", Weight: 12 });
        Named("Dim").IsChecked = true;
        Check("a switch switches on", stage.State.Dimmed);
        Named("Dim").IsChecked = false;
        Check("and off", !stage.State.Dimmed);
        its.Broken.Add("open rings");
        Named("Ring").IsChecked = true;
        Check("one that did not work does not say that it is on", Named("Ring").IsChecked == false);
        stage.ShowKeys(true);
        Check("what was switched on elsewhere is shown", Named("Show the shortcut").IsChecked == true && its.Did.Count(d => d == "open keys") == 1);
    }
}
