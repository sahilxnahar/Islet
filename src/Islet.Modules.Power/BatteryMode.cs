// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Power;

internal sealed record PowerPlan(Guid Id, string Name)
{
    /// <summary>The Power saver that comes with Windows. The same on every computer.</summary>
    internal static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
}

/// <summary>Windows' power plans, and the brightness each one holds. A seam, so the checks never touch the real ones.</summary>
internal interface IPowerPlans
{
    /// <summary>The plan in force at this moment.</summary>
    Guid? Active { get; }

    /// <summary>The plan in force once game mode is out of the way. The same one when it is not on.</summary>
    Guid? Underneath { get; }

    bool SetUnderneath(Guid plan);

    bool Exists(Guid plan);

    string NameOf(Guid plan);

    IReadOnlyList<PowerPlan> All();

    /// <summary>
    /// How many seconds of nobody touching it before the plan, on battery, turns the screen
    /// off and puts the laptop to sleep. Nought is never.
    /// </summary>
    (int? ScreenOff, int? Sleep) IdleOnBattery(Guid plan);

    /// <summary>
    /// The brightness a plan holds for mains or for battery, in percent. Windows keeps the
    /// two apart and moves the screen from one to the other as the cable comes and goes.
    /// </summary>
    int? ReadBrightness(Guid plan, bool onMains);

    /// <summary>Changes what the plan holds. The screen follows at the next <see cref="Refresh"/>.</summary>
    bool WriteBrightness(Guid plan, bool onMains, int percent);

    /// <summary>Has Windows look at the plan in force again.</summary>
    void Refresh();
}

internal sealed record PlanChange(Guid Found, Guid Set);

internal sealed record BrightnessChange(Guid Plan, bool OnMains, int Found, int Set);

/// <summary>What to put back. On disk for as long as there is anything in it.</summary>
internal sealed record BatteryNote(PlanChange? Plan, List<BrightnessChange> Brightness)
{
    internal bool IsEmpty => Plan is null && Brightness.Count == 0;
}

/// <summary>
/// Makes the changes, and puts them back.
///
/// The rules are the ones <see cref="DoNotDisturb"/> follows. What is about to change is
/// written down before it changes, so that a crash, a kill or a flat battery is undone at
/// the next start. And only its own work is undone: whatever is no longer as this left it
/// was changed by somebody, and stays.
///
/// It lowers the brightness Windows keeps for battery, not the brightness of the moment.
/// The mains value is never touched, so the screen is right again the instant the cable
/// goes in, whether or not Islet is still there to see it.
///
/// It changes the plan underneath game mode, so the two can overlap and end in either
/// order. See <see cref="GameMode.SetPlanUnderneath"/>.
/// </summary>
internal sealed class BatteryMode
{
    internal static string DefaultNotePath => Path.Combine(Log.Directory, "battery-mode-restore.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly IPowerPlans _windows;
    private readonly string _notePath;
    private readonly List<string> _paused = [];
    private BatteryNote _note = Nothing;

    internal BatteryMode(IPowerPlans windows, string notePath)
    {
        _windows = windows;
        _notePath = notePath;
    }

    private static BatteryNote Nothing => new(null, []);

    /// <summary>
    /// How the note reaches the disk. The checks that tell thousands of stories leave out the
    /// wait for the disk to confirm each one, and nothing else.
    /// </summary>
    internal Action<string, string> Write { get; init; } = static (path, text) => AtomicFile.WriteAllText(path, text);

    internal IModulePauser? Modules { get; set; }

    internal bool IsOn { get; private set; }

    /// <summary>Which modules this stopped, by id.</summary>
    internal IReadOnlyList<string> Paused => _paused;

    /// <param name="onMains">
    /// True when somebody switched it on by hand while plugged in. Then the mains value
    /// has to be lowered too, or nothing would be seen to happen.
    /// </param>
    internal void Enter(PowerOptions options, bool onMains)
    {
        if (IsOn) return;

        // Left by an earlier run and not dealt with at the start. Settle it first, or this
        // would mistake its own leftovers for what the user had.
        RecoverIfInterrupted();

        IsOn = true;
        Apply(options, onMains);
        Log.Write($"Battery mode on: {(Actions() is { Count: > 0 } done ? string.Join("; ", done) : "nothing needed changing")}");
    }

    /// <summary>Brings what is in force in line with settings that have just been edited.</summary>
    internal void Change(PowerOptions options, bool onMains)
    {
        if (IsOn) Apply(options, onMains);
    }

    internal void Leave()
    {
        if (!IsOn) return;
        IsOn = false;

        PutBack();
        foreach (var id in _paused) Modules?.Resume(id);
        _paused.Clear();

        Log.Write(_note.IsEmpty ? "Battery mode off, settings put back" : "Battery mode off, but Windows refused some of it; it will be tried again at the next start");
    }

    /// <summary>For a run that ended without <see cref="Leave"/>. Does nothing when there is no note.</summary>
    internal void RecoverIfInterrupted()
    {
        if (IsOn || !File.Exists(_notePath)) return;

        try
        {
            _note = JsonSerializer.Deserialize<BatteryNote>(File.ReadAllText(_notePath), Json) is { Brightness: not null } read
                ? read
                : Nothing;
        }
        catch (JsonException)
        {
            Log.Write("Battery mode: the note from last time is damaged, so nothing could be put back");
            _note = Nothing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Battery mode: the note from last time could not be read ({ex.GetType().Name})");
            return;
        }

        PutBack();
        if (_note.IsEmpty) Log.Write("Battery mode did not shut down cleanly last time; put back");
    }

    /// <summary>What is changed at the moment, in words for the page.</summary>
    internal IReadOnlyList<string> Actions()
    {
        var done = new List<string>();

        if (_note.Brightness.Count > 0)
        {
            var one = _note.Brightness[0];
            done.Add(string.Format(CultureInfo.CurrentCulture, "brightness {0}%, was {1}%", one.Set, one.Found));
        }

        if (_note.Plan is { } plan) done.Add($"{_windows.NameOf(plan.Set)} plan, was {_windows.NameOf(plan.Found)}");
        if (_paused.Count > 0) done.Add(_paused.Count == 1 ? "1 module stopped" : $"{_paused.Count} modules stopped");
        return done;
    }

    // ---- making the changes ----

    private void Apply(PowerOptions options, bool onMains)
    {
        // Brightness belongs to a plan, so it comes off before the plan changes and goes on
        // after. The screen is told once, at the end, and does not flash on the way.
        var stale = PutBackBrightness();
        if (_note.Plan is { } had && had.Set != options.WantedPlan) PutBackPlan();
        if (_note.Plan is null) TakePlan(options.WantedPlan);

        var lowered = options.LowerBrightness && TakeBrightness(options.Brightness, onMains);
        SaveNote();
        if (stale || lowered) _windows.Refresh();

        foreach (var id in _paused.Where(id => !options.PauseModules.Contains(id)).ToList())
        {
            _paused.Remove(id);
            Modules?.Resume(id);
        }

        foreach (var id in options.PauseModules.Where(id => !_paused.Contains(id)))
        {
            if (Modules?.Pause(id) == true) _paused.Add(id);
        }
    }

    private void TakePlan(Guid? wanted)
    {
        if (wanted is not { } plan || _windows.Underneath is not { } found || found == plan) return;

        if (!_windows.Exists(plan))
        {
            Log.Write("Battery mode: the chosen power plan is not on this computer; plan left alone");
            return;
        }

        _note = _note with { Plan = new PlanChange(found, plan) };
        if (SaveNote() && _windows.SetUnderneath(plan)) return;
        _note = _note with { Plan = null };
    }

    /// <returns>Whether anything was changed.</returns>
    private bool TakeBrightness(int level, bool onMains)
    {
        // Usually one plan. Two while game mode covers the other: the screen shows the first
        // now, and would jump to the second when the game ends.
        var kept = _note.Brightness;
        var changes = new List<BrightnessChange>();
        foreach (var plan in new[] { _windows.Active, _windows.Underneath }.OfType<Guid>().Distinct())
        {
            foreach (var mains in onMains ? [true, false] : new[] { false })
            {
                // Windows would not take this one back a moment ago. What it holds now is ours.
                if (kept.Exists(k => k.Plan == plan && k.OnMains == mains)) continue;

                // Lowering only. Somebody who already has it darker than this wants that.
                if (_windows.ReadBrightness(plan, mains) is { } found && found > level)
                    changes.Add(new BrightnessChange(plan, mains, found, level));
            }
        }

        if (changes.Count == 0) return false;

        _note = _note with { Brightness = [.. kept, .. changes] };
        if (!SaveNote())
        {
            _note = _note with { Brightness = kept };
            return false;
        }

        changes.RemoveAll(c => !_windows.WriteBrightness(c.Plan, c.OnMains, c.Set));
        _note = _note with { Brightness = [.. kept, .. changes] };
        return changes.Count > 0;
    }

    // ---- putting them back ----

    private void PutBack()
    {
        var changed = PutBackBrightness();
        PutBackPlan();
        if (changed) _windows.Refresh();
        SaveNote();
    }

    /// <summary>What Windows refuses stays in the note, to be tried again. Everything else leaves it.</summary>
    /// <returns>Whether the screen has anything new to be told.</returns>
    private bool PutBackBrightness()
    {
        var changed = false;
        var refused = new List<BrightnessChange>();

        foreach (var one in _note.Brightness)
        {
            if (!_windows.Exists(one.Plan)) continue;

            var now = _windows.ReadBrightness(one.Plan, one.OnMains);
            if (now is not null && now != one.Set) continue;

            if (now is not null && _windows.WriteBrightness(one.Plan, one.OnMains, one.Found)) changed = true;
            else refused.Add(one);
        }

        _note = _note with { Brightness = refused };
        return changed;
    }

    private void PutBackPlan()
    {
        if (_note.Plan is not { } plan) return;

        var now = _windows.Underneath;
        if (now is null) return;

        if (now == plan.Set && _windows.Exists(plan.Found) && !_windows.SetUnderneath(plan.Found)) return;
        if (now != plan.Set) Log.Write("Battery mode: the power plan was changed by hand meanwhile; left as it is");
        _note = _note with { Plan = null };
    }

    /// <summary>Writes the note, or removes it once there is nothing in it. False if it could not be written.</summary>
    private bool SaveNote()
    {
        try
        {
            if (_note.IsEmpty) File.Delete(_notePath);
            else Write(_notePath, JsonSerializer.Serialize(_note, Json));
            return true;
        }
        catch (DirectoryNotFoundException) when (_note.IsEmpty)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Changing a setting without a record of having done it is how a laptop ends up
            // dim with no clue which app did it.
            Log.Write($"Battery mode: could not keep a note of what to put back ({ex.GetType().Name})");
            return false;
        }
    }
}
