// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;
using Microsoft.Win32;

namespace Islet.Modules.FolderRules;

/// <summary>
/// Writing a rule. It cannot be switched on from here: the way on leads through
/// <see cref="PlanView"/>, which shows what it would do.
/// </summary>
internal sealed class RuleEditor : UserControl
{
    private const long Megabyte = 1024 * 1024;

    private readonly FolderRule _before;
    private readonly TextBox _name = Look.Field(Tr("Name of the rule"), 380, FolderRule.LongestName);
    private readonly TextBox _folder = Look.Field(Tr("Folder to tidy"), 380, 400);
    private readonly CheckBox _below;
    private readonly List<(Group Group, CheckBox Box)> _groups = [];
    private readonly TextBox _endings = Look.Field(Tr("Other endings, separated by commas"), 380, 300);
    private readonly TextBox _words = Look.Field(Tr("Words in the name, separated by commas"), 380, 500);
    private readonly TextBox _least = Look.Field(Tr("At least this many megabytes"), 90, 9);
    private readonly TextBox _most = Look.Field(Tr("At most this many megabytes"), 90, 9);
    private readonly TextBox _days = Look.Field(Tr("Days"), 90, 4);
    private readonly TextBox _sites = Look.Field(Tr("Sites it was downloaded from, separated by commas"), 380, 500);
    private readonly TextBox _to = Look.Field(Tr("Folder to move to"), 380, 400);
    private readonly TextBox _pattern = Look.Field(Tr("New name"), 380, 150);
    private readonly TextBlock _wrong = Look.Text("", "Warn");
    private readonly TextBlock _daysHint = Look.Hint("");
    private readonly TextBlock _example = Look.Hint("");
    private readonly StackPanel _move = new(), _rename = new(), _recycle = new();
    private readonly ComboBox _deed;
    private Deed _do;
    private SubFolder _sub;

    /// <param name="show">Somebody wants to see what the rule would do.</param>
    /// <param name="save">Somebody wants to keep it switched off.</param>
    internal RuleEditor(FolderRule rule, bool isNew, Action<FolderRule> show, Action<FolderRule> save, Action cancel)
    {
        _before = rule.Tidied();
        (_do, _sub) = (_before.Do, _before.Sub);

        var page = new StackPanel();
        Content = page;

        var which = Look.Card(page, isNew ? Tr("NEW RULE") : Tr("CHANGE THIS RULE"));
        _name.Text = _before.Name;
        which.Children.Add(Look.Labelled(Tr("Name, if you like"), _name));
        _folder.Text = _before.Folder;
        which.Children.Add(Look.Labelled(Tr("Folder to tidy"), WithPicker(_folder, Tr("Choose the folder to tidy"))));
        _below = Look.Tick(Tr("Also in the folders inside it"), _before.Below, static _ => { });
        which.Children.Add(_below);
        which.Children.Add(Look.Hint(Tr("Folders that hold a program or a Git repository, hidden ones, links to other places, and folders that a rule moves files into are always passed over.")));

        var files = Look.Card(page, Tr("WHICH FILES"));
        files.Children.Add(Look.Hint(Tr("Everything you fill in has to be true. Leave a part empty and it does not matter.")));
        var ticks = new WrapPanel();
        foreach (var group in Enum.GetValues<Group>())
        {
            var box = Look.Tick(Wording.NameOf(group), _before.Groups.Contains(group), static _ => { });
            box.MinWidth = 190;
            _groups.Add((group, box));
            ticks.Children.Add(box);
        }

        files.Children.Add(ticks);
        _endings.Text = string.Join(", ", _before.Endings);
        files.Children.Add(Look.Labelled(Tr("Or with one of these endings, such as log, bak"), _endings));
        _words.Text = string.Join(", ", _before.Words);
        files.Children.Add(Look.Labelled(Tr("With any of these in the name"), _words));
        _least.Text = Megabytes(_before.LeastBytes);
        _most.Text = Megabytes(_before.MostBytes);
        files.Children.Add(new WrapPanel { Children = { Look.Labelled(Tr("At least, in MB"), _least), Look.Labelled(Tr("At most, in MB"), _most) } });
        _sites.Text = string.Join(", ", _before.Sites);
        files.Children.Add(Look.Labelled(Tr("Downloaded from one of these sites, such as example.com"), _sites));
        files.Children.Add(Look.Hint(Tr("Most browsers have Windows note where a file came from. Where nothing was noted, the rule leaves the file alone.")));
        _days.Text = _before.Days > 0 ? _before.Days.ToString(CultureInfo.CurrentCulture) : "";
        files.Children.Add(Look.Labelled(Tr("Not new or changed for this many days"), _days));
        files.Children.Add(_daysHint);

        var what = Look.Card(page, Tr("WHAT HAPPENS TO THEM"));
        _deed = Look.Choice(Tr("What happens to them"), Enum.GetValues<Deed>(), _do, static d => d switch
        {
            Deed.Rename => Tr("Rename them"),
            Deed.Recycle => Tr("Send them to the Recycle Bin"),
            _ => Tr("Move them to a folder"),
        }, d =>
        {
            _do = d;
            ShowDeed();
        });
        what.Children.Add(_deed);

        _to.Text = _before.To;
        _move.Children.Add(Look.Labelled(Tr("Folder to move to"), WithPicker(_to, Tr("Choose the folder to move to"))));
        _move.Children.Add(Look.Labelled(Tr("Inside it"), Look.Choice(Tr("Inside it"), Enum.GetValues<SubFolder>(), _sub, static s => s switch
        {
            SubFolder.Month => Tr("A folder for each month, such as 2026-12"),
            SubFolder.Type => Tr("A folder for each type, such as Pictures"),
            _ => Tr("All together"),
        }, s => _sub = s)));
        _move.Children.Add(Look.Hint(Tr("On the same drive. If the name is taken there, the file gets a number.")));

        _pattern.Text = _before.Pattern;
        _pattern.TextChanged += (_, _) => ShowExample();
        _rename.Children.Add(Look.Labelled(Tr("New name, without the ending"), _pattern));
        var pieces = new WrapPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
        foreach (var (piece, label) in new[]
            {
                ("{name}", Tr("Name it has")), ("{date}", Tr("Date")), ("{year}", Tr("Year")), ("{month}", Tr("Month")), ("{day}", Tr("Day")), ("{time}", Tr("Time")),
            })
        {
            var button = Look.Button(label, Tr($"Put in: {label}"), () => Insert(piece));
            button.Margin = new Thickness(0, 0, Space.Sm, Space.Sm);
            pieces.Children.Add(button);
        }

        _rename.Children.Add(pieces);
        _rename.Children.Add(_example);
        _rename.Children.Add(Look.Hint(Tr("Each file is renamed once. The date is when it was last changed or came to the folder, whichever is later.")));
        _recycle.Children.Add(Look.Hint(Tr("After the number of days above. If the Recycle Bin is off or too full, the rule does nothing. It never deletes a file for good.")));
        what.Children.Add(_move);
        what.Children.Add(_rename);
        what.Children.Add(_recycle);

        var end = Look.Card(page, Tr("NEXT"));
        end.Children.Add(Look.Text(Tr("You see a list of what the rule would do now. Nothing happens before you switch it on there.")));
        _wrong.Margin = new Thickness(0, Space.Sm, 0, 0);
        end.Children.Add(_wrong);
        Look.Say(_wrong, null);
        var buttons = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        buttons.Children.Add(Look.Button(Tr("See what it would do"), null, () => Take(show), primary: true));
        buttons.Children.Add(Look.Button(Tr("Save, switched off"), null, () => Take(save)));
        buttons.Children.Add(Look.Button(Tr("Cancel"), Tr("Cancel, and keep everything as it was"), cancel));
        end.Children.Add(buttons);

        ShowDeed();
        ShowExample();
    }

    internal bool HasChanges => Draft() is not { } draft || draft.Substance != _before.Substance || draft.Name != _before.Name;

    internal string Wrong => _wrong.Text;

    // ---- for the checks, which fill in what a person would ----

    internal (TextBox Folder, TextBox To, TextBox Days, TextBox Pattern, TextBox Least, ComboBox Deed, IReadOnlyList<(Group Group, CheckBox Box)> Groups) Fields => (_folder, _to, _days, _pattern, _least, _deed, _groups);

    internal void Begin() => Dispatcher.BeginInvoke(() => (_folder.Text.Length == 0 ? _folder : _name).Focus());

    private void Take(Action<FolderRule> then)
    {
        var draft = Draft();
        var wrong = draft is null ? Tr("Sizes and days have to be numbers.") : draft.Missing();
        Look.Say(_wrong, wrong, AutomationLiveSetting.Assertive);
        if (wrong is null) then(draft!);
    }

    private FolderRule? Draft()
    {
        if (!Number(_least, out var least) || !Number(_most, out var most) || !Number(_days, out var days)) return null;
        return (_before with
        {
            Name = _name.Text,
            Folder = _folder.Text,
            Below = _below.IsChecked == true,
            Groups = [.. _groups.Where(static g => g.Box.IsChecked == true).Select(static g => g.Group)],
            Endings = List(_endings),
            Words = List(_words),
            LeastBytes = (long)(least * Megabyte),
            MostBytes = (long)(most * Megabyte),
            Days = (int)Math.Min(days, FolderRule.MostDays),
            Sites = List(_sites),
            Do = _do,
            To = _to.Text,
            Sub = _sub,
            Pattern = _pattern.Text,
        }).Tidied();

        static string[] List(TextBox box) => box.Text.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        static bool Number(TextBox box, out double value)
        {
            value = 0;
            return box.Text.Trim().Length == 0 || (double.TryParse(box.Text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.CurrentCulture, out value) && value is >= 0 and < 1e8);
        }
    }

    private static string Megabytes(long bytes) => bytes == 0 ? "" : ((double)bytes / Megabyte).ToString("0.######", CultureInfo.CurrentCulture);

    private void ShowDeed()
    {
        _move.Visibility = _do == Deed.Move ? Visibility.Visible : Visibility.Collapsed;
        _rename.Visibility = _do == Deed.Rename ? Visibility.Visible : Visibility.Collapsed;
        _recycle.Visibility = _do == Deed.Recycle ? Visibility.Visible : Visibility.Collapsed;
        _daysHint.Text = _do == Deed.Recycle ? Tr("Needed for the Recycle Bin.") : Tr("Counted from when the file came to the folder or was last changed, whichever is later.");
    }

    private void ShowExample()
    {
        var pattern = _pattern.Text.Trim();
        var problem = pattern.Length == 0 ? "" : Naming.Problem(pattern);

        // Not translated: a file from a camera is called this everywhere.
        var example = problem is null ? Naming.Fill(pattern, "IMG_2041.jpg", DateTime.Now) : "";
        _example.Text = problem ?? Tr($"IMG_2041.jpg becomes {example}");
        _example.Visibility = _example.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Insert(string piece)
    {
        var at = _pattern.CaretIndex;
        _pattern.Text = _pattern.Text.Remove(_pattern.SelectionStart, _pattern.SelectionLength).Insert(_pattern.SelectionStart, piece);
        _pattern.CaretIndex = at + piece.Length;
        _pattern.Focus();
    }

    private static WrapPanel WithPicker(TextBox field, string spoken)
    {
        var button = Look.Button(Tr("Choose…"), spoken, () =>
        {
            var picker = new OpenFolderDialog { Title = spoken, InitialDirectory = Disk.IsFolder(field.Text) ? field.Text : "" };
            if (picker.ShowDialog(Window.GetWindow(field)) == true) field.Text = picker.FolderName;
        });
        button.Margin = new Thickness(Space.Sm, 0, 0, 0);
        return new WrapPanel { Children = { field, button } };
    }
}
