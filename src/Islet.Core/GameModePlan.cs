// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>
/// The power plan underneath game mode, for something else that wants to change it.
///
/// Game mode remembers one plan and puts it back when it ends, without looking. So a
/// feature that changes the plan while a game is on has two ways to go wrong. Setting it
/// directly takes High performance away from the game. Putting it back afterwards does
/// not work either, because game mode ends later and restores what it remembered.
///
/// Changing what game mode remembers has neither problem. The game keeps its plan, and
/// whichever of the two ends first, the last one to end leaves the right plan behind. The
/// note game mode keeps for a crash is rewritten too, so the same is true after a crash.
///
/// Call it on the thread game mode is switched on, which in Islet is the UI thread.
/// </summary>
public static partial class GameMode
{
    /// <summary>
    /// The plan in force, or the one that will be when game mode ends. Null if Windows
    /// would not say.
    /// </summary>
    public static Guid? PlanUnderneath =>
        IsActive && _previousPowerScheme is { } held ? held : ActivePlan;

    /// <summary>The plan in force at this moment, whoever chose it.</summary>
    public static Guid? ActivePlan
    {
        get
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out var active) != 0 || active == IntPtr.Zero) return null;

            try { return Marshal.PtrToStructure<Guid>(active); }
            finally { _ = LocalFree(active); }
        }
    }

    /// <summary>
    /// Makes <paramref name="plan"/> the one in force, now or as soon as game mode ends.
    /// False if Windows refused it.
    /// </summary>
    public static bool SetPlanUnderneath(Guid plan)
    {
        if (!IsActive || _previousPowerScheme is not { } held) return Activate(plan);

        // Game mode remembers a plan even when Windows refused it High performance. Then
        // nothing is covering the plan underneath, so it has to change as well.
        var covered = held == HighPerformance || ActivePlan != held;
        if (!covered && !Activate(plan)) return false;

        _previousPowerScheme = plan;
        SaveRestorePoint();
        return true;
    }

    private static bool Activate(Guid plan)
    {
        var result = PowerSetActiveScheme(IntPtr.Zero, ref plan);
        if (result != 0) Log.Write($"Power plan change refused, code {result}");
        return result == 0;
    }
}
