// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.EyeBreaks;

/// <summary>
/// The reminder, in the corner, for as long as the break is. It goes away by itself, never takes
/// the keyboard and never stops anybody, because a reminder that has to be obeyed is switched off.
/// </summary>
internal sealed class BreakNotice : CornerNotice
{
    private readonly TextBlock _left;

    internal BreakNotice(bool isLong, Action skip, Action later)
        : this(isLong, Look.Text("", "Muted"), skip, later)
    {
    }

    private BreakNotice(bool isLong, TextBlock left, Action skip, Action later)
        : base(Tr("Islet: eye break"), Inside(isLong, left, skip, later), 340)
    {
        _left = left;

        // Once, when it comes. The seconds are for looking at, not for listening to.
        ContentRendered += (_, _) =>
        {
            if (Content is Border { Child: StackPanel { Children: [TextBlock title, ..] } }) Look.Announce(title, AutomationLiveSetting.Polite);
        };
    }

    internal static StackPanel Inside(bool isLong, TextBlock left, Action skip, Action later)
    {
        var title = Look.Text(isLong ? Tr("Time for a longer break") : Tr("Look up for a moment"), size: TypeScale.Subtitle);
        var what = isLong
            ? Tr("Get up, stretch, and look at something other than a screen.")
            : Tr("Look at something far away until this goes.");
        AutomationProperties.SetName(title, $"{title.Text}. {what}");

        var body = Look.Text(what, "InkSoft");
        body.Margin = new Thickness(0, Space.Xs, 0, 0);
        left.Margin = new Thickness(0, Space.Xs, 0, 0);

        var answers = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        answers.Children.Add(Look.Button(Tr("Skip"), Tr("Skip this break"), skip));
        answers.Children.Add(Look.Button(Tr("In five minutes"), Tr("Remind me again in five minutes"), later));

        var panel = new StackPanel();
        panel.Children.Add(title);
        panel.Children.Add(body);
        panel.Children.Add(left);
        panel.Children.Add(answers);
        return panel;
    }

    internal void Say(TimeSpan left) => _left.Text = Wording.Left(left);
}

internal static class Wording
{
    internal static string Left(TimeSpan left)
    {
        var seconds = (int)Math.Ceiling(left.TotalSeconds);
        if (seconds <= 90) return Plural(seconds, $"{seconds} second left", $"{seconds} seconds left");
        var clock = $"{seconds / 60}:{seconds % 60:00}";
        return Tr($"{clock} left");
    }

    internal static string Minutes(int minutes) => Plural(minutes, $"{minutes} minute", $"{minutes} minutes");

    internal static string Seconds(int seconds) => Plural(seconds, $"{seconds} second", $"{seconds} seconds");

    /// <summary>One line for the page and the palette.</summary>
    internal static string Now(BreakEngine? engine)
    {
        if (engine is null) return Tr("Switch the module on to be reminded.");
        switch (engine.Phase)
        {
            case Phase.Break:
                return Tr("A break is on now.");
            case Phase.Paused:
                return Tr("Paused. No breaks come until you carry on.");
            case Phase.Later:
                return Tr("A break comes in a few minutes, as you asked.");
            case Phase.Waiting:
                return engine.Hold switch
                {
                    Hold.FullScreen => Tr("A break is due. It waits until nothing has the whole screen."),
                    Hold.ScreenHeldOn => Tr("A break is due. It waits because something, such as a film or a call, keeps the screen on."),
                    Hold.Microphone => Tr("A break is due. It waits because a program is using the microphone, as in a call."),
                    _ => Tr("A break is due. It waits until Do Not Disturb is off."),
                };
            default:
                var minutes = Math.Max(1, (int)Math.Ceiling(engine.UntilNext.TotalMinutes));
                return Plural(minutes, $"The next break comes after about {minutes} more minute of use.", $"The next break comes after about {minutes} more minutes of use.");
        }
    }
}
