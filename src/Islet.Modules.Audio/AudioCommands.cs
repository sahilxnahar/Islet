// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Audio;

/// <summary>What the command palette can ask this module to do.</summary>
public sealed partial class AudioModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        var muted = MicrophonesMuted;

        yield return new ModuleCommand
        {
            Id = "audio.mute-microphones",
            Title = muted ? "Unmute every microphone" : "Mute every microphone",
            Subtitle = muted ? "You can be heard again" : "The laptop's own as well as the headset's",
            Glyph = muted ? "\uE720" : "\uF781",
            Keywords = "mic microphone call meeting silence quiet unmute teams zoom",

            // The state named in the title, not a flip: something else may have
            // changed it since, and "Mute" must never be what makes somebody heard.
            Run = _ => Sentence(SetMute(!muted).Summary()),
        };

        if (_options.PriorityIds.Count == 0) yield break;

        yield return new ModuleCommand
        {
            Id = "audio.apply-priority",
            Title = "Switch to the best speakers on your list",
            Subtitle = "Whichever is highest in the order you set and plugged in",
            Glyph = "\uE7F5",
            Keywords = "output device headphones sound audio priority default",
            Run = _ =>
            {
                ApplyPriorityNow();
                return LastDecision;
            },
        };
    }

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..] + ".";
}
