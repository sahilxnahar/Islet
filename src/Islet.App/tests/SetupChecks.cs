// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Controls;
using Islet.Core;
using static Islet.App.Tests.Program;

namespace Islet.App.Tests;

internal static class SetupChecks
{
    internal static void Run()
    {
        var real = ModuleList.Create(new Settings()).Modules.Select(m => m.Id).ToHashSet();
        Check(Setups.All.Select(s => s.Name).SequenceEqual(["Essentials", "Windows and layouts", "Focus", "Battery and quiet", "Everything on screen"]), "the five setups are there");

        var unknown = Setups.All.SelectMany(s => s.ModuleIds).Where(id => !real.Contains(id)).ToList();
        Check(unknown.Count == 0, "every module named in them exists" + Those(unknown));

        var both = Setups.All.SelectMany(s => s.ModuleIds).Where(Setups.Deliberate.ContainsKey).ToList();
        Check(both.Count == 0, "none of them has a module that is to stay a choice of its own" + Those(both));

        // The reasons are the task's: downloads, microphone, camera, administrator, input.
        foreach (var id in (string[])["dictation", "camera", "audio", "input", "text-replace", "radial", "upkeep", "network", "capture"])
            Check(Setups.Deliberate.ContainsKey(id), $"{id} stays a choice of its own, because {Setups.Deliberate.GetValueOrDefault(id)}");

        // ---- using one
        var setup = new Setup("Pretend", "For the checks.", ["a", "b", "c", "d", "gone"]);
        var settings = new Settings();
        settings.SetModuleEnabled("b", true);
        settings.SetModuleEnabled("c", false);
        settings.SetModuleEnabled("other", true);
        var (a, b, c, d) = (new Pretend("a", "A"), new Pretend("b", "B"), new Pretend("c", "C"), new Pretend("d", "D", available: false));
        var other = new Pretend("other", "Other");
        var host = new ModuleHost();
        foreach (var module in (IModule[])[a, b, c, d, other]) host.Register(module);
        host.Start(b);
        host.Start(other);
        var before = Enabled(settings);

        var plan = Setups.Plan(setup, settings, host.Modules);
        Check(Ids(plan.WillSwitchOn) == "a c" && Ids(plan.AlreadyOn) == "b" && Ids(plan.CannotRun) == "d", "it says which it will switch on, which are on, and which cannot run here");
        Check(Enabled(settings) == before && !host.IsRunning("a"), "looking at it changes nothing");

        var run = new SetupRun(plan, settings);
        foreach (var _ in run.Start(host))
        {
        }

        Check(host.IsRunning("a") && host.IsRunning("c") && settings.IsModuleEnabled(a) && settings.IsModuleEnabled(c), "it switches on what it said");
        Check(host.IsRunning("b") && host.IsRunning("other") && b.Starts == 1 && !host.IsRunning("d"), "and leaves everything else as it was");
        Check(ReferenceEquals(Setups.Last, run), "it is remembered");

        run.Undo(host);
        Check(!host.IsRunning("a") && !host.IsRunning("c"), "undo switches those off again");
        Check(host.IsRunning("b") && host.IsRunning("other") && Enabled(settings) == before && !settings.Modules.ContainsKey("a"), "and puts the settings back exactly");
        Check(Setups.Last is null, "and there is nothing left to undo");

        // ---- the same on a new computer, with the real ones
        var fresh = new Settings();
        var none = new List<string>();
        foreach (var each in Setups.All)
        {
            var would = Setups.Plan(each, fresh, ModuleList.Create(fresh).Modules);
            Note($"{each.Name}, on a new computer, switches on {would.WillSwitchOn.Count}: {SetupPlan.Names(would.WillSwitchOn)}. On already: {SetupPlan.Names(would.AlreadyOn)}.");
            if (would.WillSwitchOn.Count == 0) none.Add(each.Name);
        }

        Check(none.Count == 0, "each of them does something there" + Those(none));

        // ---- the welcome window
        var welcomed = new Settings();
        var window = Stage.Show(new WelcomeWindow(welcomed));
        var picker = (SetupPicker)((ContentControl)window.FindName("SetupHost")).Content;
        var choices = Stage.Under<RadioButton>(picker).ToList();
        Check(choices.Count == 6 && choices[0].IsChecked == true && picker.Plan is null, "the welcome window offers them, and begins with none chosen");
        choices[1].IsChecked = true;
        Stage.Settle();
        var says = Stage.Under<TextBlock>(picker).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Check(picker.Plan!.WillSwitchOn.All(m => says.Any(s => s.StartsWith("Will switch on: ", StringComparison.Ordinal) && s.Contains(m.Name, StringComparison.Ordinal))), "it names every module it would switch on");
        Check(picker.Plan.WillSwitchOn.All(m => !welcomed.IsModuleEnabled(m)), "and has not switched it on");
        Check(window.ActualHeight <= System.Windows.SystemParameters.WorkArea.Height, "the window fits the screen");
        window.Close();
        Check(picker.Plan.WillSwitchOn.All(m => !welcomed.IsModuleEnabled(m)), "closing it without agreeing switches nothing on");
    }

    private static string Those(List<string> which) => which.Count == 0 ? "" : ": " + string.Join(", ", which);

    private static string Ids(IEnumerable<IModule> modules) => string.Join(' ', modules.Select(m => m.Id));

    private static string Enabled(Settings settings) => string.Join(' ', settings.Modules.OrderBy(m => m.Key).Select(m => $"{m.Key}={m.Value}"));
}
