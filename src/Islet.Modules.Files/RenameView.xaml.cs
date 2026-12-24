// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Files;

/// <summary>One line of the preview. The properties are public because a binding cannot see any others.</summary>
internal sealed class PreviewRow(RenameRow row)
{
    internal RenameItem Item => row.Item;

    public string Old => row.OldName;
    public string New => row.State == RowState.Same ? "stays the same" : row.NewName;
    public string Folder => row.Item.Folder;
    public RowState State => row.State;
    public string? Why => row.Why;

    public string Spoken => row.State switch
    {
        RowState.Same => $"{row.OldName}, stays the same",
        RowState.Ready => $"{row.OldName} becomes {row.NewName}",
        _ => $"{row.OldName} cannot be renamed to {row.NewName}. {row.Why}",
    };
}

/// <summary>
/// Rename many files: pick them, say how, read every old and new name, and only then press
/// the button. The names are worked out again after every change, away from the page.
/// </summary>
internal sealed partial class RenameView : UserControl
{
    private readonly RenameJournal _journal;
    private readonly RenameRunner _runner;
    private readonly DispatcherTimer _settle;

    private readonly List<RenameItem> _items = [];
    private RenamePlan _plan = RenamePlan.Empty;
    private CancellationTokenSource? _planning;
    private bool _running;
    private string? _problemPath;

    /// <summary>Raised with a file somebody wants to know the holder of.</summary>
    internal event Action<string>? AskWho;

    internal RenameView(RenameJournal? journal = null)
    {
        InitializeComponent();
        _journal = journal ?? new RenameJournal();
        _runner = new RenameRunner(_journal);

        // Runs once after the last key press and stops itself.
        _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _settle.Tick += async (_, _) => { _settle.Stop(); await PlanAsync(); };

        FillChoices();
        Wire();

        Loaded += async (_, _) => await LookForUndoAsync();
    }

    internal bool IsHoldingWork => _running || _items.Count > 0;

    /// <summary>Nothing left to work out. The harness and the checks wait for it.</summary>
    internal bool IsSettled => !_running && _planning is null && !_settle.IsEnabled;

    internal RenamePlan Plan => _plan;

    private void FillChoices()
    {
        Ui.Fill(CaseBox, (LetterCase.Keep, "Leave them"), (LetterCase.Lower, "all small"), (LetterCase.Upper, "ALL CAPITALS"),
            (LetterCase.Title, "Every Word"), (LetterCase.Sentence, "First word only"));
        Ui.Fill(ExtensionBox, (ExtensionChange.Keep, "Leave it"), (ExtensionChange.Lower, "small letters"),
            (ExtensionChange.Upper, "CAPITALS"), (ExtensionChange.Replace, "Change it to"));
        Ui.Fill(NumberBox, (Place.None, "None"), (Place.Before, "Before the name"), (Place.After, "After the name"));
        Ui.Fill(DigitsBox, [.. Enumerable.Range(1, 6).Select(i => (i, i.ToString(CultureInfo.CurrentCulture)))]);
        DigitsBox.SelectedIndex = 2;
        Ui.Fill(OrderBox, (ListOrder.Name, "Name"), (ListOrder.Changed, "Date changed"), (ListOrder.Created, "Date created"), (ListOrder.AsAdded, "As they were added"));
        Ui.Fill(DateBox, (Place.None, "None"), (Place.Before, "Before the name"), (Place.After, "After the name"));
        Ui.Fill(DateFromBox, (DateSource.Changed, "Date changed"), (DateSource.Created, "Date created"), (DateSource.Taken, "Date the photo was taken"),
            (DateSource.TakenOrChanged, "Date taken, or else date changed"));
        Ui.Fill(DateFormatBox, ("yyyy-MM-dd", "2026-12-31"), ("yyyyMMdd", "20261231"), ("yyyy-MM-dd HH.mm.ss", "2026-12-31 23.59.00"),
            ("yyyy-MM", "2026-12"), ("dd-MM-yyyy", "31-12-2026"));
        Ui.Fill(SeparatorBox, (" ", "A space"), ("-", "-"), ("_", "_"), (" - ", "A dash with spaces"), ("", "Nothing"));
    }

    private void Wire()
    {
        Ui.TakeDrops(this, async paths => await AddAsync(paths));
        Ui.PassWheelOn(Preview);

        ChooseFiles.Click += async (_, _) =>
        {
            // The shortcut itself, not what it points at: it is the shortcut's name on the list.
            var dialog = new OpenFileDialog { Title = "Files to rename", Multiselect = true, DereferenceLinks = false };
            if (dialog.ShowDialog() == true) await AddAsync(dialog.FileNames);
        };
        ChooseFolder.Click += async (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "Rename the files in this folder" };
            if (dialog.ShowDialog() == true) await AddAsync([dialog.FolderName]);
        };
        ClearButton.Click += (_, _) => { _items.Clear(); Changed(); };

        foreach (var box in new[] { Find, ReplaceWith, NewName, NewExtension, NumberFrom, NumberStep }) box.TextChanged += (_, _) => Changed();
        foreach (var box in new[] { CaseBox, ExtensionBox, NumberBox, DigitsBox, OrderBox, DateBox, DateFromBox, DateFormatBox, SeparatorBox })
            box.SelectionChanged += (_, _) => Changed();

        // Checked and Unchecked, not Click: a screen reader raises only these.
        foreach (var box in new[] { MatchCase, UsePattern })
        {
            box.Checked += (_, _) => Changed();
            box.Unchecked += (_, _) => Changed();
        }

        Preview.SelectionChanged += (_, _) => Ui.ShowIf(RemoveSelected, Preview.SelectedItems.Count > 0 && !_running);
        Preview.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || _running) return;
            e.Handled = true;
            TakeOut(Preview.SelectedItems.Cast<PreviewRow>());
        };
        RemoveSelected.Click += (_, _) => TakeOut(Preview.SelectedItems.Cast<PreviewRow>());
        RemoveBad.Click += (_, _) => TakeOut(Preview.Items.Cast<PreviewRow>().Where(r => r.State == RowState.Refused));

        RenameButton.Click += async (_, _) => await RunAsync(undo: false);
        UndoButton.Click += async (_, _) => await RunAsync(undo: true);
        PutBackButton.Click += async (_, _) => await RunAsync(undo: true);
        WhoButton.Click += (_, _) => { if (_problemPath is { } path) AskWho?.Invoke(path); };
    }

    // ---- the list ----------------------------------------------------------

    internal async Task AddAsync(IReadOnlyList<string> paths)
    {
        if (_running) return;
        _running = true;
        Say("Looking at the files\u2026");

        try
        {
            var below = Subfolders.IsChecked == true;
            var already = _items.Select(i => i.Path).ToList();
            var (items, full) = await Task.Run(() => RenameList.Collect(paths, below, already));
            _items.AddRange(items);
            Say(full ? $"The list is full at {RenameList.Most:n0} files. Rename these first."
                : items.Count == 0 ? "There were no new files in that." : string.Empty);
        }
        finally
        {
            _running = false;
        }

        Changed();
    }

    private void TakeOut(IEnumerable<PreviewRow> rows)
    {
        var leaving = rows.Select(r => r.Item).ToHashSet();
        _items.RemoveAll(leaving.Contains);
        Changed();
    }

    // ---- the names ---------------------------------------------------------

    internal RenameRules Rules() => new()
    {
        Find = Find.Text,
        Replace = ReplaceWith.Text,
        MatchCase = MatchCase.IsChecked == true,
        UsePattern = UsePattern.IsChecked == true,
        NewName = NewName.Text,
        Case = Ui.Chosen<LetterCase>(CaseBox),
        Extension = Ui.Chosen<ExtensionChange>(ExtensionBox),
        NewExtension = NewExtension.Text,
        Number = Ui.Chosen<Place>(NumberBox),
        NumberFrom = Whole(NumberFrom) ?? 1,
        NumberStep = Whole(NumberStep) ?? 1,
        NumberDigits = Ui.Chosen<int>(DigitsBox),
        Date = Ui.Chosen<Place>(DateBox),
        DateFrom = Ui.Chosen<DateSource>(DateFromBox),
        DateFormat = Ui.Chosen<string>(DateFormatBox),
        Separator = Ui.Chosen<string>(SeparatorBox),
    };

    private static int? Whole(TextBox box) =>
        int.TryParse(box.Text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.CurrentCulture, out var value) ? value : null;

    /// <summary>Something that decides the names is different. The old answer stops being one at once.</summary>
    private void Changed()
    {
        var numbered = Ui.Chosen<Place>(NumberBox) != Place.None;
        var dated = Ui.Chosen<Place>(DateBox) != Place.None;
        Ui.ShowIf(NumberFields, numbered);
        Ui.ShowIf(DateFields, dated);
        Ui.ShowIf(SeparatorField, numbered || dated);
        Ui.ShowIf(NewExtension, Ui.Chosen<ExtensionChange>(ExtensionBox) == ExtensionChange.Replace);
        Ui.ShowIf(ExtensionHelp, Ui.Chosen<ExtensionChange>(ExtensionBox) == ExtensionChange.Replace);
        Ui.ShowIf(PatternHelp, UsePattern.IsChecked == true);
        Ui.ShowIf(ClearButton, _items.Count > 0);
        Ui.ShowIf(WhoButton, false);

        RenameButton.IsEnabled = false;
        _planning?.Cancel();
        _settle.Stop();
        _settle.Start();
    }

    private async Task PlanAsync()
    {
        using var planning = new CancellationTokenSource();
        _planning = planning;

        var rules = Rules();
        var order = rules.Number == Place.None ? ListOrder.Name : Ui.Chosen<ListOrder>(OrderBox);
        var items = _items.ToList();
        var badNumber = rules.Number != Place.None && (Whole(NumberFrom) is null || Whole(NumberStep) is null)
            ? "From and Step have to be whole numbers." : null;

        try
        {
            var (plan, rows) = await Task.Run(() =>
            {
                var made = RenamePlan.Build(RenameList.Sort(items, order), rules, planning.Token);

                // What cannot be renamed first, so that nobody has to look for it among thousands.
                return (made, made.Rows.OrderBy(r => r.State == RowState.Refused ? 0 : 1).Select(r => new PreviewRow(r)).ToList());
            }, planning.Token);

            if (planning.IsCancellationRequested) return;
            Show(badNumber is null ? plan : plan with { Problem = badNumber }, rows);
        }
        catch (OperationCanceledException)
        {
            // Another change came along, and is being worked out instead.
        }
        finally
        {
            if (_planning == planning) _planning = null;
        }
    }

    private void Show(RenamePlan plan, List<PreviewRow> rows)
    {
        _plan = plan;
        Preview.ItemsSource = rows;

        Ui.ShowIf(PreviewCard, rows.Count > 0);
        Ui.ShowIf(RemoveBad, plan.Refused > 0);
        Ui.ShowIf(RemoveSelected, false);

        PreviewText.Text = plan.Problem
            ?? (plan.Refused > 0 ? $"{FileWording.Files(plan.Refused)} cannot have the new name, shown first. Nothing is renamed until every name is good."
                : plan.Ready == 0 ? "No name would change yet."
                : "Every name, before and after. Nothing has happened yet.");

        RenameButton.IsEnabled = plan.CanRun && !_running;
        RenameButton.Content = plan.Ready > 0 ? $"Rename {FileWording.Files(plan.Ready)}" : "Rename";
        AutomationProperties.SetName(RenameButton, (string)RenameButton.Content);

        if (rows.Count > 0)
        {
            Say(plan.Problem ?? (plan.Refused > 0
                ? $"{FileWording.Count(plan.Refused, "name", "names")} cannot be used."
                : $"{FileWording.Files(plan.Ready)} would get a new name, {plan.Rows.Count - plan.Ready} would not change."));
        }
    }

    // ---- doing it ----------------------------------------------------------

    private async Task RunAsync(bool undo)
    {
        if (_running) return;
        _running = true;
        RenameButton.IsEnabled = UndoButton.IsEnabled = PutBackButton.IsEnabled = false;
        Ui.ShowIf(WhoButton, false);
        Say(undo ? "Putting the old names back\u2026" : "Renaming\u2026");

        try
        {
            var plan = _plan;
            var result = await Task.Run(() => undo ? _runner.Undo() : _runner.Run(plan));

            Say(string.Join(" ", new[]
                {
                    result.Problem ?? (undo ? $"{FileWording.Files(result.Changed)} got the old name back." : $"Renamed {FileWording.Files(result.Changed)}."),
                }
                .Concat(result.LeftAlone?.Take(5) ?? [])
                .Append(result.LeftAlone?.Count > 5 ? $"And {result.LeftAlone.Count - 5} more." : string.Empty)).Trim());

            _problemPath = result.ProblemPath;
            Ui.ShowIf(WhoButton, _problemPath is not null && File.Exists(_problemPath));

            // The list holds the old names, and the same rules on the new ones would add a second number.
            if (result.Worked)
            {
                _items.Clear();
                Show(RenamePlan.Empty, []);
                Ui.ShowIf(ClearButton, false);
            }
        }
        catch (Exception ex)
        {
            Log.Write($"files: the rename page failed: {ex.GetType().Name} {ex.HResult:X8}");
            Say("Something went wrong that Islet did not expect. The names it had changed are on record, and can be put back.");
        }
        finally
        {
            _running = false;
            UndoButton.IsEnabled = PutBackButton.IsEnabled = true;
            RenameButton.IsEnabled = _plan.CanRun;
            await LookForUndoAsync();
        }
    }

    private async Task LookForUndoAsync()
    {
        var (state, count) = await Task.Run(() =>
        {
            var read = _journal.Read();
            return (read, read?.StillRenamed ?? 0);
        });

        var interrupted = state is { Finished: false } && count > 0;
        Ui.ShowIf(Interrupted, interrupted);
        InterruptedText.Text = $"Islet stopped in the middle of it. {FileWording.Files(count)} still {(count == 1 ? "has" : "have")} a new or a temporary name.";
        Ui.ShowIf(UndoButton, !interrupted && count > 0);
        UndoButton.Content = $"Undo the last rename ({FileWording.Files(count)})";
        AutomationProperties.SetName(UndoButton, (string)UndoButton.Content);
    }

    private void Say(string text) => Ui.Say(Status, text);
}
