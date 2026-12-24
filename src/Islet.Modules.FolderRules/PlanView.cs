// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.FolderRules;

/// <summary>
/// Exactly what a rule would do now, file by file, and the only place where it can be switched on.
/// </summary>
internal sealed class PlanView : UserControl
{
    private readonly FolderRulesModule _module;
    private readonly FolderRule _rule;
    private readonly Action<string?> _done;
    private readonly StackPanel _inside;
    private readonly Action _leave;

    /// <param name="done">Gone back, with what there is to say about it.</param>
    internal PlanView(FolderRulesModule module, FolderRule rule, Action<string?> done, Action? change)
    {
        (_module, _rule, _done) = (module, rule.Tidied(), done);
        var page = new StackPanel();
        _inside = Look.Card(page, Tr("WHAT IT WOULD DO NOW"));
        Content = page;
        Change = change;
        Show(null);

        var stop = new CancellationTokenSource();
        _leave = stop.Cancel;
        _module.Keeper.Preview(_rule, plan =>
        {
            Plan = plan;
            Show(plan);
        }, stop.Token);
    }

    /// <summary>Back to the editor, or null when it did not come from there.</summary>
    private Action? Change { get; }

    /// <summary>Null while it is being worked out.</summary>
    internal Plan? Plan { get; private set; }

    internal void Leave() => _leave();

    private void Show(Plan? plan)
    {
        _inside.Children.RemoveRange(1, _inside.Children.Count - 1);
        _inside.Children.Add(new TextBlock { Text = Wording.NameOf(_rule), Style = Look.Find("SubHeading"), TextWrapping = TextWrapping.Wrap });
        if (_rule.Name.Length > 0) _inside.Children.Add(Look.Text(Wording.What(_rule)));
        _inside.Children.Add(Look.Hint(string.Join("  ·  ", Wording.Which(_rule))));

        // Not translated: colours of the theme.
        var summary = Look.Text(Summary(plan), plan?.Refused is null ? "Ink" : "Warn");
        summary.Margin = new Thickness(0, Space.Md, 0, 0);
        _inside.Children.Add(summary);
        Dispatcher.BeginInvoke(() => Look.Announce(summary, AutomationLiveSetting.Polite));

        var buttons = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        if (plan is { Refused: null })
        {
            if (plan.Steps.Count > 0) _inside.Children.Add(List(Tr("Files and where they would go"), [.. plan.Steps.Select(Line)]));
            if (plan.Cannot.Count > 0)
            {
                _inside.Children.Add(Look.Hint(Tr("These fit, and it cannot be done:")));
                _inside.Children.Add(List(Tr("Files it cannot be done to"), [.. plan.Cannot.Select(c => $"{Path.GetFileName(c.File.Path)}  –  {c.Why}")]));
            }

            var left = plan.LeftAlone.OrderBy(static l => l.Key).Select(static l => Wording.Of(l.Key, l.Value))
                .Concat(plan.TakenByOthers == 0 ? [] : [Plural(plan.TakenByOthers, $"{plan.TakenByOthers} is taken first by a rule further up", $"{plan.TakenByOthers} are taken first by a rule further up")]).ToList();
            if (left.Count > 0)
            {
                _inside.Children.Add(Look.Hint(Tr("These fit as well, and are left alone:")));
                foreach (var line in left) _inside.Children.Add(Look.Hint("•  " + line));
            }

            Buttons(plan, buttons);
        }

        if (Change is not null) buttons.Children.Add(Look.Button(Tr("Change the rule"), null, Change));
        buttons.Children.Add(Look.Button(Tr("Back", "to the list of rules"), Tr("Back to the list, and do nothing"), () => _done(null)));
        _inside.Children.Add(buttons);
        foreach (var button in buttons.Children.OfType<Button>()) button.Margin = new Thickness(0, 0, Space.Sm, Space.Sm);
    }

    private void Buttons(Plan plan, WrapPanel buttons)
    {
        var count = plan.Steps.Count;
        var isOn = _module.Store.Find(_rule.Id) is { On: true } now && now.Substance == _rule.Substance && _module.Store.IsSeen(now);
        if (!_module.IsOn)
        {
            _inside.Children.Add(Look.Hint(Tr("Folder rules are switched off, so nothing is done now. If you switch this rule on, it starts when they are.")));
            buttons.Children.Add(Look.Button(Tr("Switch the rule on"), null, () => On(true), primary: true));
            return;
        }

        if (count == 0)
        {
            if (!isOn) buttons.Children.Add(Look.Button(Tr("Switch it on"), null, () => On(true), primary: true));
            return;
        }

        buttons.Children.Add(Look.Button(isOn ? Plural(count, $"Do this to {count} file", $"Do this to {count} files") : Plural(count, $"Switch it on and do this to {count} file", $"Switch it on and do this to {count} files"),
            null, () => On(true), primary: true));
        buttons.Children.Add(Look.Button(isOn ? Tr("Leave these where they are") : Tr("Switch it on for new files only"),
            Tr("The files in this list stay as they are, now and later"), () => On(false)));
    }

    private void On(bool doThem)
    {
        if (Plan is not { } plan) return;
        IsEnabled = false;
        var name = Wording.NameOf(_rule);
        if (!doThem || plan.Steps.Count == 0 || !_module.IsOn)
        {
            string? wrong = null;
            _module.SwitchOn(_rule, plan, doThem, how => wrong = how.Refused);
            _done(wrong ?? Tr($"{name} is switched on."));
            return;
        }

        _module.SwitchOn(_rule, plan, doThem: true, how => _done(how.Refused ?? Wording.Went(how)));
    }

    private string Summary(Plan? plan) =>
        plan is null ? Tr("Looking through the folder…")
        : plan.Refused is { } refused ? refused
        : plan.Steps.Count == 0 ? Tr("Nothing now. No file in the folder is for this rule.")
        : _rule.Do switch
        {
            Deed.Rename => Plural(plan.Steps.Count, $"{plan.Steps.Count:N0} file would be renamed:", $"{plan.Steps.Count:N0} files would be renamed:"),
            Deed.Recycle => Plural(plan.Steps.Count, $"{plan.Steps.Count:N0} file would go to the Recycle Bin:", $"{plan.Steps.Count:N0} files would go to the Recycle Bin:"),
            _ => Plural(plan.Steps.Count, $"{plan.Steps.Count:N0} file would be moved:", $"{plan.Steps.Count:N0} files would be moved:"),
        };

    /// <summary>In the folder by its name alone, anywhere else by the whole path.</summary>
    private string Line(PlannedStep step)
    {
        var from = Short(step.File.Path);
        return step.To.Length == 0 ? $"{from}  –  {Wording.Size(step.File.Length)}" : $"{from}  →  {(_rule.Do == Deed.Rename ? Path.GetFileName(step.To) : Short(step.To))}";
    }

    private string Short(string path) => Disk.IsWithin(path, _rule.Folder) && path.Length > _rule.Folder.Length ? path[(_rule.Folder.TrimEnd('\\').Length + 1)..] : path;

    /// <summary>All of them, however many: only the lines that are on the screen are built.</summary>
    private static ListBox List(string spoken, IReadOnlyList<string> lines)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetResourceReference(TextBlock.ForegroundProperty, "InkSoft");
        text.SetValue(TextBlock.FontSizeProperty, Look.Secondary);
        var list = new ListBox { ItemsSource = lines, ItemTemplate = new DataTemplate { VisualTree = text }, MaxHeight = 320, Margin = new Thickness(0, Space.Sm, 0, 0), BorderThickness = new Thickness(1), Padding = new Thickness(Space.Xs) };
        list.SetResourceReference(BackgroundProperty, "Sunken");
        list.SetResourceReference(BorderBrushProperty, "Line");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
        AutomationProperties.SetName(list, spoken);
        return list;
    }
}
