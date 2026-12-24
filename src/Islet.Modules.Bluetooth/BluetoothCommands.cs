// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Bluetooth;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class BluetoothModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        // With nothing chosen the switch would do nothing, so choosing comes first.
        if (_options.Devices.Count == 0)
        {
            yield return new ModuleCommand
            {
                Id = "bluetooth.on-sleep",
                Title = "Choose what Bluetooth drops on sleep",
                Subtitle = "Nothing is chosen yet",
                Glyph = "\uE702",
                Keywords = "headphones headset disconnect devices battery",
                OpensWindow = true,
                Run = context =>
                {
                    if (context.OpenPage is not { } open) return $"Open Islet and choose {Name}.";

                    open(Name);
                    return null;
                },
            };

            yield break;
        }

        var on = _options.DisconnectOnSleep;

        yield return new ModuleCommand
        {
            Id = "bluetooth.on-sleep",
            Title = on ? "Keep Bluetooth devices connected on sleep" : "Disconnect your Bluetooth devices on sleep",
            Subtitle = on ? "Your chosen devices are dropped at the moment" : "Only the ones you chose",
            Glyph = "\uE702",
            Keywords = "headphones headset devices battery phone",
            Run = _ =>
            {
                _options.DisconnectOnSleep = !on;
                Apply();
                return on ? "They stay connected when this PC sleeps." : "They are dropped when this PC sleeps.";
            },
        };
    }
}
