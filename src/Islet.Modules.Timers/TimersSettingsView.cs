// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Shared;

namespace Islet.Modules.Timers;

/// <summary>What happens when something is due. Saved the moment anything changes.</summary>
internal sealed class TimersSettingsView : UserControl
{
    internal TimersSettingsView(TimersModule module)
    {
        var options = module.Options;
        var page = new StackPanel();
        Content = page;

        var due = Look.Card(page, "WHEN SOMETHING IS DUE");
        due.Children.Add(Look.Hint(
            "A notice stays in the corner of the screen until you answer it. It never takes the " +
            "keyboard, so it is safe to go on typing."));

        var whenQuiet = Look.Tick("Play the sound during Do Not Disturb too", options.SoundWhenQuiet, on =>
        {
            options.SoundWhenQuiet = on;
            options.Save();
        });
        whenQuiet.IsEnabled = options.Sound != SoundChoice.None;

        due.Children.Add(Look.Labelled("Sound", Look.Choice("Sound when something is due",
            Enum.GetValues<SoundChoice>(), options.Sound, Describe, sound =>
            {
                options.Sound = sound;
                whenQuiet.IsEnabled = sound != SoundChoice.None;
                options.Save();
            })));

        // A length from a hand-edited file joins the list, so that looking changes nothing.
        due.Children.Add(Look.Labelled("Snooze for", Look.Choice("How long to snooze for",
            TimersOptions.SnoozeChoices.Append(options.SnoozeMinutes).Distinct().Order(), options.SnoozeMinutes, Wording.Minutes, minutes =>
            {
                options.SnoozeMinutes = minutes;
                options.Save();
            })));

        var quiet = Look.Card(page, "DO NOT DISTURB");
        quiet.Children.Add(Look.Hint(
            "Timers and reminders are still shown while Do Not Disturb is on, because you set them " +
            "on purpose, but without a sound. That includes the Do Not Disturb that game mode and " +
            "a Pomodoro focus block switch on."));
        quiet.Children.Add(whenQuiet);

        var asleep = Look.Card(page, "SLEEP AND SHUTTING DOWN");
        asleep.Children.Add(Look.Hint(
            "Nothing here wakes the laptop. Whatever came due while it was asleep, or while Islet " +
            "was closed, is shown as soon as it can be and says how late it is. Timers keep " +
            "counting in the meantime."));
    }

    private static string Describe(SoundChoice sound) => sound switch
    {
        SoundChoice.None => "No sound",
        SoundChoice.Repeat => "Again and again, for a minute",
        _ => "Once",
    };
}
