// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.FocusGuard;

internal static class Wording
{
    internal static string Minutes(int minutes) => Plural(minutes, $"{minutes} minute", $"{minutes} minutes");

    internal static string Under(Said what) => what switch
    {
        Said.Offer => Tr("You chose this as a distraction, and a focus block is on."),
        Said.PutAway => Tr("You asked for that during a focus block. It is still open, on the taskbar."),
        _ => Tr("Windows did not let Islet put it away. It may be running as administrator, or have no minimise button."),
    };

    /// <summary>One line for the page.</summary>
    internal static string Now(GuardEngine? engine, DateTime local)
    {
        if (engine is null) return Tr("Switch the module on to use this.");
        if (engine.IsStoodDown && !engine.IsOwn) return Tr("Stopped for this Pomodoro block. It starts again with the next one.");
        if (!engine.CanStop) return Tr("No focus block is on, so nothing is watched.");
        if (!engine.IsWatching) return Tr("The Pomodoro block is paused, or another timer hides it, so nothing is watched.");
        switch (engine.Hold)
        {
            case Hold.FullScreen: return Tr("A block is on. The app in front is left alone, because a program has the whole screen.");
            case Hold.Call: return Tr("A block is on. The app in front is left alone, because you are on a call.");
            case Hold.Asking: return Tr("A block is on. The app in front is left alone, because it is asking something.");
        }

        if (engine.Left is not { } left) return Tr("A Pomodoro block is on, and the apps below are guarded.");
        var until = (local + left).ToString("t", CultureInfo.CurrentCulture);
        return Tr($"A block is on until {until}.");
    }
}
