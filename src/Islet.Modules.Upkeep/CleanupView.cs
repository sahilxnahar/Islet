// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The cleanup page.
///
/// The shape of this page is the feature. Three rules decide every control on it:
///
///   * Scan first. There is no button that deletes something nobody has measured.
///     Until a scan has run there is one button on the page and it says "Look".
///   * Nothing is ticked. Not one box, not on the first run and not on the
///     hundredth — a selection is not remembered between visits, because a
///     remembered tick is a tick nobody made today.
///   * The button that deletes says what it will delete, in bytes and by name,
///     and the list above it spells out which of those go to the Recycle Bin and
///     which do not.
///
/// Afterwards the page shows what was actually freed, measured by walking the same
/// folders again. A file that was locked is still there and still counted, so the
/// number goes down and says why, rather than reporting what we meant to remove.
/// </summary>
internal sealed class CleanupView : UserControl, IRetainsWork, IDisposable
{
    private readonly CleanupRunner _runner = new();
    private readonly StackPanel _rows = new();
    private readonly StackPanel _heavyRows = new();
    private readonly Border _heavyCard;
    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBlock> _sizes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _measured = new(StringComparer.Ordinal);

    private readonly Button _scanButton;
    private readonly Button _deleteButton;
    private readonly TextBlock _status;
    private readonly TextBlock _plan;
    private readonly StackPanel _results;

    private CancellationTokenSource? _work;
    private bool _busy;

    internal CleanupView()
    {
        _scanButton = new Button
        {
            Content = "Look at what is there",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _scanButton.Click += (_, _) => StartScan();

        _deleteButton = new Button
        {
            Content = "Nothing is selected",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = false,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _deleteButton.Click += (_, _) => StartClean();

        _status = new TextBlock { Style = Find("Hint"), Margin = new Thickness(0, 12, 0, 0) };
        _plan = new TextBlock
        {
            Style = Find("Hint"),
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        _results = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };

        _heavyCard = new Border { Style = Find("Card"), Visibility = Visibility.Collapsed };
        var heavyPanel = new StackPanel();
        heavyPanel.Children.Add(new TextBlock { Text = "COMES BACK OVER THE NETWORK", Style = Find("Heading") });
        heavyPanel.Children.Add(Hint(
            "These are caches of things that were downloaded. Clearing them is safe and " +
            "frees real space, and the next build or install has to fetch it all again."));
        heavyPanel.Children.Add(_heavyRows);
        _heavyCard.Child = heavyPanel;

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(ScanCard());
        root.Children.Add(new Border { Style = Find("Card"), Child = Listing() });
        root.Children.Add(_heavyCard);
        root.Children.Add(ActionCard());
        root.Children.Add(_results);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        // Deliberately no Unloaded handler. Switching to the other page unloads this
        // one, and a scan of several large trees should not be thrown away because
        // somebody glanced at the updates list. The owning view disposes this when
        // the whole thing goes, and only when nothing is running.
    }

    /// <summary>True while a scan or a delete is running, so the window does not drop the page.</summary>
    public bool IsHoldingWork => _busy;

    /// <summary>Stops whatever is running and releases the token that drives it.</summary>
    public void Dispose()
    {
        var work = _work;
        _work = null;

        if (work is null) return;

        try { work.Cancel(); }
        catch (ObjectDisposedException) { /* already gone */ }

        work.Dispose();
    }

    // ---- the page ----

    private static Border Intro()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT THIS WILL AND WILL NOT DO", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "Every line below is a folder that a program fills with things it is prepared " +
            "to lose. Nothing is ticked, nothing is deleted until you press the button, " +
            "and the button says what it will take."));
        panel.Children.Add(Hint(
            "There is no memory cleaner here, and there will not be. Freeing memory on " +
            "Windows means pushing pages out of the working set, and they fault straight " +
            "back in the moment the program is used — so the graph goes down and the " +
            "machine gets slower. It is the single most common feature in this kind of " +
            "tool and it is a lie with an animation."));
        panel.Children.Add(Hint(
            "Nothing outside a written-down list of folders is touched. No sweep by age, " +
            "no search of your home directory, no guess about what looks like junk."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Border ScanCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP ONE", Style = Find("Heading") });
        panel.Children.Add(_scanButton);
        panel.Children.Add(_status);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private StackPanel Listing()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT IS THERE", Style = Find("Heading") });
        panel.Children.Add(_rows);
        return panel;
    }

    private Border ActionCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP TWO", Style = Find("Heading") });
        panel.Children.Add(_plan);
        panel.Children.Add(_deleteButton);

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- scanning ----

    private void StartScan()
    {
        if (_busy) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        _rows.Children.Clear();
        _heavyRows.Children.Clear();
        _results.Children.Clear();
        _boxes.Clear();
        _sizes.Clear();
        _measured.Clear();
        _heavyCard.Visibility = Visibility.Collapsed;

        _scanButton.IsEnabled = false;
        _scanButton.Content = "Looking…";
        _deleteButton.IsEnabled = false;
        _deleteButton.Content = "Nothing is selected";
        _plan.Visibility = Visibility.Collapsed;
        _status.Text = "Walking each folder and adding up what is in it. This takes a moment the first time.";

        // Rows are built up front, before any of them has a number, so the page shows
        // the whole list immediately and fills it in rather than appearing a line at
        // a time in an order nobody chose.
        foreach (var category in _runner.Categories) AddRow(category);

        Task.Run(() =>
        {
            try
            {
                _runner.Scan(
                    scan => Dispatcher.BeginInvoke(() => ShowScan(scan)),
                    token);

                Dispatcher.BeginInvoke(FinishScan);
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(() => { _busy = false; _scanButton.IsEnabled = true; _scanButton.Content = "Look again"; });
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: scan failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    _busy = false;
                    _scanButton.IsEnabled = true;
                    _scanButton.Content = "Look again";
                    _status.Text = "Something went wrong while looking. The log has the detail.";
                });
            }
        }, token);
    }

    private void AddRow(CleanupCategory category)
    {
        var box = new CheckBox
        {
            // Nothing is ticked. This is the only place a tick could be set, and it
            // is not set here either.
            IsChecked = false,
            IsEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        box.Checked += (_, _) => UpdatePlan();
        box.Unchecked += (_, _) => UpdatePlan();

        var size = new TextBlock
        {
            Text = "…",
            Style = Find("Hint"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 86,
            TextAlignment = TextAlignment.Right,
        };

        var label = new TextBlock
        {
            Text = category.Label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(box, 0);
        Grid.SetColumn(label, 1);
        Grid.SetColumn(size, 2);
        top.Children.Add(box);
        top.Children.Add(label);
        top.Children.Add(size);

        var detail = Hint(category.Why);
        detail.Margin = new Thickness(24, 2, 0, 0);
        detail.Name = string.Empty;

        var row = new StackPanel { Margin = new Thickness(0, 8, 0, 8), Tag = category.Key };
        row.Children.Add(top);
        row.Children.Add(detail);

        _boxes[category.Key] = box;
        _sizes[category.Key] = size;

        if (category.Redownloads) _heavyRows.Children.Add(row);
        else _rows.Children.Add(row);
    }

    private void ShowScan(CategoryScan scan)
    {
        var key = scan.Category.Key;
        if (!_sizes.TryGetValue(key, out var size) || !_boxes.TryGetValue(key, out var box)) return;

        _measured[key] = scan.Bytes;

        if (!scan.Available)
        {
            size.Text = "—";
            box.IsEnabled = false;
            Explain(key, scan.Reason ?? "Not on this machine.");
            return;
        }

        // A folder this process may write to but not read is a real case, not a
        // curiosity: C:\Windows\Temp is exactly that on this machine. Saying
        // "already empty" about it would be a guess dressed as a measurement.
        var unmeasurable = scan.Bytes == 0 && scan.Unreadable > 0;

        size.Text = unmeasurable ? "—" : FolderSize.Describe(scan.Bytes);

        // A category with nothing in it is left unticable. Offering to delete
        // nothing is a button that does nothing and reports a success.
        box.IsEnabled = scan.Bytes > 0;

        if (scan.Reason is not null) Explain(key, scan.Reason);
        else if (scan.Bytes == 0) Explain(key, "Already empty.");
    }

    private void Explain(string key, string reason)
    {
        var row = Row(key);
        if (row is null) return;

        var line = Hint(reason);
        line.Margin = new Thickness(24, 2, 0, 0);
        row.Children.Add(line);
    }

    private StackPanel? Row(string key)
    {
        foreach (var panel in _rows.Children.OfType<StackPanel>())
        {
            if (Equals(panel.Tag, key)) return panel;
        }

        foreach (var panel in _heavyRows.Children.OfType<StackPanel>())
        {
            if (Equals(panel.Tag, key)) return panel;
        }

        return null;
    }

    private void FinishScan()
    {
        _busy = false;
        _scanButton.IsEnabled = true;
        _scanButton.Content = "Look again";

        var total = _measured.Values.Sum();
        _status.Text = total > 0
            ? $"Found {FolderSize.Describe(total)} across {_measured.Count(m => m.Value > 0)} places. " +
              "Nothing has been selected; tick what you want to lose."
            : "Nothing to reclaim. That is a good answer.";

        if (_heavyRows.Children.Count > 0) _heavyCard.Visibility = Visibility.Visible;

        UpdatePlan();
    }

    // ---- the plan, and the button that carries it out ----

    private List<CleanupCategory> Selected()
    {
        var chosen = new List<CleanupCategory>();

        foreach (var category in _runner.Categories)
        {
            if (_boxes.TryGetValue(category.Key, out var box) && box.IsChecked == true) chosen.Add(category);
        }

        return chosen;
    }

    private void UpdatePlan()
    {
        var chosen = Selected();

        if (chosen.Count == 0)
        {
            _deleteButton.IsEnabled = false;
            _deleteButton.Content = "Nothing is selected";
            _deleteButton.Style = Find("GhostButton");
            _plan.Visibility = Visibility.Collapsed;
            return;
        }

        var bytes = chosen.Sum(c => _measured.TryGetValue(c.Key, out var value) ? value : 0);

        // The button's face is the whole contract: how much, and from how many
        // places. The list above it names them and says which are final.
        _deleteButton.IsEnabled = !_busy;
        _deleteButton.Style = Find("PrimaryButton");
        _deleteButton.Content = chosen.Count == 1
            ? $"Delete {FolderSize.Describe(bytes)} — {chosen[0].Label}"
            : $"Delete {FolderSize.Describe(bytes)} from {chosen.Count} places";

        var lines = new List<string>();
        foreach (var category in chosen)
        {
            var size = FolderSize.Describe(_measured.TryGetValue(category.Key, out var value) ? value : 0);
            var fate = category.IsRecycleBin
                ? "emptied for good, with no way back"
                : category.Removal == Removal.Recycle
                    ? "sent to the Recycle Bin"
                    : "deleted";

            lines.Add($"•  {category.Label} — {size}, {fate}");
        }

        _plan.Text = string.Join('\n', lines);
        _plan.Visibility = Visibility.Visible;
    }

    private void StartClean()
    {
        if (_busy) return;

        var chosen = Selected();
        if (chosen.Count == 0) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        var keys = chosen.Select(c => c.Key).ToList();

        _deleteButton.IsEnabled = false;
        _deleteButton.Content = "Working…";
        _scanButton.IsEnabled = false;
        _results.Children.Clear();
        _status.Text = "Deleting. Anything that is open will be left where it is.";

        Task.Run(() =>
        {
            try
            {
                var outcomes = _runner.Clean(keys, onEach: null, token);
                Dispatcher.BeginInvoke(() => ShowResults(outcomes));
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(() => { _busy = false; _scanButton.IsEnabled = true; });
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: clean failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    _busy = false;
                    _scanButton.IsEnabled = true;
                    _status.Text = "Something went wrong while deleting. The log has the detail.";
                });
            }
        }, token);
    }

    private void ShowResults(IReadOnlyList<CleanOutcome> outcomes)
    {
        _busy = false;
        _scanButton.IsEnabled = true;
        _scanButton.Content = "Look again";

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT WAS ACTUALLY FREED", Style = Find("Heading") });

        long freed = 0;
        long moved = 0;
        var skipped = 0;
        var refused = 0;

        foreach (var outcome in outcomes)
        {
            if (outcome.Refused) refused++;
            skipped += outcome.EntriesSkipped;

            if (outcome.WentToRecycleBin) moved += outcome.BytesRemoved;
            else freed += outcome.BytesRemoved;

            var line = new TextBlock
            {
                Text = outcome.Refused
                    ? $"{outcome.Label} — nothing was done; the folder was not reachable."
                    : $"{outcome.Label} — {FolderSize.Describe(outcome.BytesRemoved)}" +
                      (outcome.WentToRecycleBin ? " moved to the Recycle Bin" : " deleted") +
                      (outcome.BytesAfter > 0
                          ? $", {FolderSize.Describe(outcome.BytesAfter)} left in use"
                          : string.Empty),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            };

            panel.Children.Add(line);
        }

        var summary = new System.Text.StringBuilder();
        summary.Append("The disk has ").Append(FolderSize.Describe(freed)).Append(" back.");

        if (moved > 0)
        {
            // This is the sentence most cleaners do not write. Moving bytes to the
            // Recycle Bin frees nothing until the bin is emptied, and counting them
            // as freed is the oldest trick in the genre.
            summary.Append(" A further ").Append(FolderSize.Describe(moved))
                   .Append(" went to the Recycle Bin, which is still on the disk until you empty it.");
        }

        if (skipped > 0)
        {
            summary.Append(' ').Append(skipped.ToString(CultureInfo.CurrentCulture))
                   .Append(" item(s) were in use and were left alone.");
        }

        if (refused > 0)
        {
            summary.Append(' ').Append(refused.ToString(CultureInfo.CurrentCulture))
                   .Append(" place(s) could not be reached at all.");
        }

        panel.Children.Add(Hint(summary.ToString()));
        panel.Children.Add(Hint(
            "These figures are a second measurement of the same folders, not a total of " +
            "what was asked for. Anything that could not be removed is still counted."));

        _results.Children.Add(new Border { Style = Find("Card"), Child = panel });

        // Every tick is cleared and every size is stale now. Rather than leave a
        // page whose numbers are wrong, the selection goes back to nothing and the
        // only button left is the one that measures again.
        foreach (var box in _boxes.Values) box.IsChecked = false;
        foreach (var size in _sizes.Values) size.Text = "—";
        _measured.Clear();
        UpdatePlan();

        _status.Text = "Those figures are from before. Look again for current ones.";
    }

    // ---- small builders ----

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static System.Windows.Style? Find(string key) =>
        Application.Current?.TryFindResource(key) as System.Windows.Style;
}
