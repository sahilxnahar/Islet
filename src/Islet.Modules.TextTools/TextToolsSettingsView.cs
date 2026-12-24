// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.TextTools;

/// <summary>The shortcut, the actions and their order, the voices, and where it does not work.</summary>
internal sealed class TextToolsSettingsView : UserControl
{
    private static readonly string[] Always = ["en", "hi"];

    private readonly TextToolsModule _module;
    private readonly TextBlock _how = Look.Text("", "InkSoft");
    private readonly StackPanel _actions = new();
    private readonly StackPanel _voices = new();
    private Button? _try;

    internal TextToolsSettingsView(TextToolsModule module)
    {
        _module = module;
        var options = module.Options;
        var page = new StackPanel();
        Content = page;

        var how = Look.Card(page, Tr("THE BAR"));
        how.Children.Add(_how);
        how.Children.Add(Look.Hint(Tr("Select some text first. The arrow keys and Tab choose an action, Enter does it and Escape closes the bar. Any other key goes to your program as always, and closes the bar too.")));
        how.Children.Add(Look.Hint(Tr("An action that changes the text puts the new text in the same place. Undo in that program, Ctrl+Z as a rule, brings the old text back.")));
        how.Children.Add(Look.Tick(Tr("Show the bar by itself when I select text with the mouse"), options.ShowByItself, module.ShowByItself));
        how.Children.Add(Look.Hint(Tr("It then goes away after six seconds unless you use it, and takes no key but Escape. It cannot come by itself for text selected with the keyboard, or in a program that does not say what is selected.")));

        var actions = Look.Card(page, Tr("ACTIONS"));
        actions.Children.Add(Look.Hint(Tr("The bar has the ones you tick, in this order. It leaves out those that make no sense for the text, such as opening a link when there is none.")));
        actions.Children.Add(_actions);
        var reset = Look.Button(Tr("Start again"), Tr("Bring back all the actions in their first order"), () =>
        {
            options.Reset();
            options.Save();
            DrawActions();
        });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, Space.Md, 0, 0);
        actions.Children.Add(reset);
        actions.Children.Add(Look.Labelled(Tr("Search the web with"), Look.Choice(Tr("Search the web with"), Links.Engines.Select(e => e.Id), options.SearchWith, id => Array.Find(Links.Engines, e => e.Id == id).Name, id =>
        {
            options.SearchWith = id;
            options.Save();
        })));
        actions.Children.Add(Look.Hint(Tr("Searching and opening a link hand the text to your own browser, which sends it to that site. Nothing else here leaves your computer.")));

        var voices = Look.Card(page, Tr("READ ALOUD"));
        voices.Children.Add(Look.Hint(Tr("Uses the voices that are installed in Windows, without the internet. Islet looks at the language of each sentence and takes the voice you chose for it.")));
        voices.Children.Add(_voices);
        voices.Children.Add(Look.Labelled(Tr("Speed"), Look.Choice(Tr("Speed of reading"), TextToolsOptions.Speeds, options.Speed, ReadingNotice.SpeedName, module.SetSpeed)));
        voices.Children.Add(Look.Hint(Tr("More voices and languages are added in Windows, under Settings > Time & language > Speech > Manage voices. The natural voices of Narrator are only for Narrator, so they are not in these lists.")));
        var open = Look.Button(Tr("Open Windows' settings"), Tr("Open the Speech page of Windows' settings"), module.OpenSpeechSettings);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, Space.Md, 0, 0);
        voices.Children.Add(open);

        var where = Look.Card(page, Tr("WHERE IT WORKS"));
        where.Children.Add(Look.Hint(Tr("Most programs say what is selected when they are asked, the way a screen reader asks. Where one does not, Islet copies the text with Ctrl+Insert, reads it, and puts everything that was on the clipboard back.")));
        where.Children.Add(Look.Hint(Tr("These do not work: password boxes, programs that run as administrator, terminals that do not say what is selected, most games, remote desktops and virtual machines, and text in pictures or scanned pages.")));
        where.Children.Add(Look.Hint(Tr("Text on a web page or in a PDF can be read, and not changed: the bar then shows the new text for you to copy. In a word processor the changed text may lose its bold and its links.")));

        var after = Look.Card(page, Tr("WHAT HAPPENS TO YOUR TEXT"));
        after.Children.Add(Look.Hint(Tr("It is in memory while the bar is open or while it is read aloud, and is then forgotten. It is never saved, and never in Islet's log or backups.")));
        after.Children.Add(Look.Hint(Tr("When the clipboard has to be used, Islet's own history leaves it out, and Windows and other clipboard programs are asked not to keep it. Another program that ignores that may still see it.")));

        Loaded += (_, _) =>
        {
            module.Changed += Refresh;
            DrawVoices();
            Refresh();
        };
        Unloaded += (_, _) => module.Changed -= Refresh;
        DrawActions();
        DrawVoices();
        Refresh();
    }

    internal void Refresh()
    {
        var key = TextToolsModule.Chosen(TextToolsModule.ShowId);
        _how.Text = _module.Bar is null ? Tr("Text Tools is switched off. Switch it on at the top of this page to use it.")
            : key.IsEmpty ? Tr("There is no shortcut yet. Choose one on the Shortcuts page, or start from the command palette.")
            : Tr($"Select text in any program and press {key}. The shortcut can be changed on the Shortcuts page.");
        if (_try is not null) _try.IsEnabled = _module.Reader is not null;
    }

    private void DrawActions()
    {
        _actions.Children.Clear();
        var options = _module.Options;
        for (var i = 0; i < options.Actions.Count; i++)
        {
            var action = TextActions.Find(options.Actions[i].Id)!;
            var row = new Grid { Margin = new Thickness(0, Space.Xs, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var sign = action.IsGlyph ? ReadingNotice.Picture(action.Sign, 16, "Muted") : Look.Text(action.Sign, "Muted");
            sign.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(sign);

            var tick = Look.Tick(action.Name(), options.Actions[i].On, on =>
            {
                options.Switch(action.Id, on);
                options.Save();
            });
            tick.Margin = new Thickness(0);
            tick.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tick, 1);
            row.Children.Add(tick);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Arrow("\uE70E", Tr($"Move {action.Name()} up"), action.Id, -1, i > 0));
            buttons.Children.Add(Arrow("\uE70D", Tr($"Move {action.Name()} down"), action.Id, 1, i < options.Actions.Count - 1));
            Grid.SetColumn(buttons, 2);
            row.Children.Add(buttons);
            _actions.Children.Add(row);
        }
    }

    private Button Arrow(string glyph, string spoken, string id, int by, bool can)
    {
        var button = Look.Button("", spoken, () =>
        {
            if (!_module.Options.Move(id, by)) return;
            _module.Options.Save();
            DrawActions();

            // The list is drawn again, and the keyboard stays with the line that moved. At an
            // end the arrow that was pressed cannot be pressed again, so then with the other.
            var at = _module.Options.Actions.FindIndex(a => a.Id == id);
            var pair = (StackPanel)((Grid)_actions.Children[at]).Children[2];
            var same = (Button)pair.Children[by < 0 ? 0 : 1];
            _ = (same.IsEnabled ? same : (Button)pair.Children[by < 0 ? 1 : 0]).Focus();
        });
        button.Content = ReadingNotice.Picture(glyph, TypeScale.Caption);
        button.Padding = new Thickness(Space.Sm, 6, Space.Sm, 6);
        button.Margin = new Thickness(0, 0, Space.Xs, 0);
        button.IsEnabled = can;
        return button;
    }

    /// <summary>English and Hindi always, so that a missing voice is seen, and every other language that has one.</summary>
    private void DrawVoices()
    {
        _voices.Children.Clear();
        var (options, installed) = (_module.Options, _module.InstalledVoices());
        foreach (var language in Always.Concat(installed.Select(v => v.TwoLetters)).Distinct())
        {
            var name = Voices.NameOf(language);
            var able = installed.Where(v => v.TwoLetters == language).ToList();
            if (able.Count == 0)
            {
                var none = Look.Text(Tr($"{name}: Windows has no voice for it yet, so Islet cannot read it aloud."), "Warn");
                none.Margin = new Thickness(0, Space.Md, 0, 0);
                _voices.Children.Add(none);
                continue;
            }

            _voices.Children.Add(Look.Labelled(name, Look.Choice(Tr($"Voice for {name}"), able, Voices.For(language, installed, options.Voices), v => v!.Described, voice =>
            {
                options.Voices[language] = voice!.Id;
                options.Save();
                _module.Reader?.Again();
            })));
        }

        // Not translated: it is read by the voice for English.
        _try = Look.Button(Tr("Try it"), Tr("Hear the voice for English"), () => _module.ReadAloud("This is how your text will sound. You can pause, go back a sentence, or change the speed."));
        _try.HorizontalAlignment = HorizontalAlignment.Left;
        _try.Margin = new Thickness(0, Space.Md, 0, 0);
        _try.IsEnabled = _module.Reader is not null;
        _voices.Children.Add(_try);
    }
}
