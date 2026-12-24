// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Generic;
using Islet.Core;

namespace Islet.Modules.Power;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class PowerModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        if (!CanTurnBatteryMode) yield break;

        var on = IsBatteryModeOn;
        yield return new ModuleCommand
        {
            Id = "power.battery-mode",
            Title = on ? "Turn battery mode off" : "Turn battery mode on",
            Subtitle = on
                ? "Puts everything back, and stays off until the laptop is next unplugged"
                : "Does now what happens when the laptop is unplugged, until it is plugged in again",
            Glyph = "\uEBC0",
            Keywords = "battery saver save power unplugged brightness plan laptop",
            Run = _ =>
            {
                TurnBatteryMode(!on);
                return IsBatteryModeOn == on ? "Battery mode could not be changed." : $"Battery mode is {(on ? "off" : "on")}.";
            },
        };
    }
}
