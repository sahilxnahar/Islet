// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.EyeBreaks;

/// <summary>The page. Whatever is chosen on it is saved and in force at once.</summary>
internal sealed class EyeBreaksSettingsView : UserControl
{
    private readonly EyeBreaksModule _module;
    private readonly TextBlock _state = Look.Hint("");
    private readonly WrapPanel _buttons = new() { Margin = new Thickness(0, Space.Md, 0, 0) };
    private Phase? _drawn;

    internal EyeBreaksSettingsView(EyeBreaksModule module)
    {
        _module = module;
        var options = module.Options;
        var page = new StackPanel();
        Content = page;

        var now = Look.Card(page, Tr("NOW"));
        now.Children.Add(_state);
        now.Children.Add(_buttons);

        var often = Look.Card(page, Tr("HOW OFTEN"));
        often.Children.Add(Look.Hint(Tr(
            "Only the time you use the computer counts. After two minutes away it starts again from nothing, because you have looked away already.")));
        var row = new WrapPanel();
        row.Children.Add(Look.Labelled(Tr("A break after"), Look.Choice(
            Tr("How much use until a break"), With(EyeBreakOptions.EveryChoices, options.EveryMinutes), options.EveryMinutes,
            Wording.Minutes, value => module.Change(module.Options with { EveryMinutes = value }))));
        row.Children.Add(Look.Labelled(Tr("For"), Look.Choice(
            Tr("How long a break is"), With(EyeBreakOptions.SecondsChoices, options.Seconds), options.Seconds,
            Wording.Seconds, value => module.Change(module.Options with { Seconds = value }))));
        often.Children.Add(row);

        var longRow = new WrapPanel { IsEnabled = options.LongBreaks };
        often.Children.Add(Look.Tick(Tr("A longer break now and then"), options.LongBreaks, on =>
        {
            longRow.IsEnabled = on;
            module.Change(module.Options with { LongBreaks = on });
        }));
        longRow.Children.Add(Look.Labelled(Tr("A longer break after"), Look.Choice(
            Tr("How much use until a longer break"), With(EyeBreakOptions.LongEveryChoices, options.LongEveryMinutes), options.LongEveryMinutes,
            Wording.Minutes, value => module.Change(module.Options with { LongEveryMinutes = value }))));
        longRow.Children.Add(Look.Labelled(Tr("For"), Look.Choice(
            Tr("How long a longer break is"), With(EyeBreakOptions.LongMinutesChoices, options.LongMinutes), options.LongMinutes,
            Wording.Minutes, value => module.Change(module.Options with { LongMinutes = value }))));
        often.Children.Add(longRow);

        var how = Look.Card(page, Tr("HOW IT LOOKS"));
        how.Children.Add(Look.Labelled(Tr("A break is"), Look.Choice(
            Tr("What a break looks like"), Enum.GetValues<Way>(), options.Way,
            static way => way == Way.Dim ? Tr("A notice, and the screens get softly darker") : Tr("A small notice in the corner"),
            value => module.Change(module.Options with { Way = value }))));
        how.Children.Add(Look.Hint(Tr(
            "Either way you can go on working: it never takes the keyboard, never stops a click, and goes away by itself. Skip it, or have it again in five minutes. Both are also in the command palette, and can have a shortcut.")));

        var waits = Look.Card(page, Tr("WHEN IT WAITS"));
        waits.Children.Add(Look.Hint(Tr(
            "A break that is due waits while a program has the whole screen, while a film or a call keeps the screen on, while a program uses the microphone, and during Do Not Disturb. It comes when that is over.")));
        waits.Children.Add(Look.Hint(Tr(
            "A Pomodoro focus block counts when it switches on Do Not Disturb, which it does unless you changed that. While Keep awake holds the screen on, Islet cannot tell that a film is playing in a window.")));

        Refresh();
        Loaded += (_, _) =>
        {
            module.Changed -= Refresh;
            module.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => module.Changed -= Refresh;
    }

    /// <summary>What a hand-edited file says joins the list, so that looking changes nothing.</summary>
    private static IEnumerable<int> With(int[] choices, int current) => choices.Append(current).Distinct().Order();

    private void Refresh()
    {
        // Not announced: it changes every minute by itself.
        _state.Text = Wording.Now(_module.Engine);

        var phase = _module.Engine?.Phase;
        if (phase == _drawn && _buttons.Children.Count > 0) return;
        _drawn = phase;
        var focused = _buttons.IsKeyboardFocusWithin;
        _buttons.Children.Clear();
        if (phase is Phase.Break or Phase.Waiting or Phase.Later)
            _buttons.Children.Add(Look.Button(Tr("Skip"), Tr("Skip this break"), () => _module.Engine?.Skip()));
        if (phase is Phase.Break or Phase.Waiting)
            _buttons.Children.Add(Look.Button(Tr("In five minutes"), Tr("Remind me again in five minutes"), () => _module.Engine?.Later()));
        if (phase is not Phase.Break)
            _buttons.Children.Add(Look.Button(Tr("Take a break now"), null, () => _module.Engine?.Now()));
        _buttons.Children.Add(phase == Phase.Paused
            ? Look.Button(Tr("Carry on"), Tr("Carry on with eye breaks"), () => _module.Engine?.Resume())
            : Look.Button(Tr("Pause"), Tr("Pause eye breaks"), () => _module.Engine?.Pause()));
        _buttons.IsEnabled = phase is not null;
        if (focused) _buttons.Children[0].Focus();
    }
}
