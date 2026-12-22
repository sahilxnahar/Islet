// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The disk page: where the space went, and what is safe to get back.
///
/// It answers the first question before it offers to do anything about the second,
/// because that is the order a person actually has the questions in. The old page
/// here listed a dozen cache folders and totalled them; it could not say why a
/// drive with eleven gigabytes of component store and forty of node_modules looked
/// full, so somebody reading it concluded their disk was haunted and installed
/// something worse.
///
/// Four rules decide every control:
///
///   * Measure first. Until a scan has run there is one button and it says "Look".
///   * Nothing is ticked, ever, by arriving. There is a button that ticks the rows
///     that cost nothing, and it is a button somebody presses.
///   * A row that Islet cannot act on has no box. Not a disabled box — no box. A
///     box that does nothing gets ticked and believed.
///   * Every row says what it is, what clearing it costs, and whether it comes
///     back. Afterwards the page measures again and reports what the disk actually
///     got back, counting what went to the Recycle Bin separately, because bytes
///     in the Recycle Bin are still bytes on the disk.
/// </summary>
internal sealed class SpaceView : UserControl, IRetainsWork, IDisposable
{
    private readonly SpaceSurvey _survey = new();

    private readonly Dictionary<string, SpaceRow> _rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.Ordinal);

    private readonly StackPanel _listing = new();
    private readonly StackPanel _results = new();
    private readonly Button _scanButton;
    private readonly Button _safeButton;
    private readonly Button _clearButton;
    private readonly TextBlock _status;
    private readonly TextBlock _headline;
    private readonly TextBlock _plan;

    private CancellationTokenSource? _work;
    private bool _busy;

    internal SpaceView()
    {
        _scanButton = new Button
        {
            Content = "Look at what is there",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _scanButton.Click += (_, _) => StartScan();

        _safeButton = new Button
        {
            Content = "Tick the ones that cost nothing",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = false,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _safeButton.Click += (_, _) => TickTheSafeOnes();

        _clearButton = new Button
        {
            Content = "Nothing is selected",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = false,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _clearButton.Click += (_, _) => StartClear();

        _status = new TextBlock { Style = Find("Hint"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        _headline = new TextBlock { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        _plan = new TextBlock
        {
            Style = Find("Hint"),
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(ScanCard());
        root.Children.Add(_listing);
        root.Children.Add(ActionCard());
        root.Children.Add(_results);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        ShowDrive();
    }

    /// <summary>True while a scan or a clear is running, so the window keeps the page.</summary>
    public bool IsHoldingWork => _busy;

    public void Dispose()
    {
        var work = _work;
        _work = null;

        if (work is null) return;

        try { work.Cancel(); }
        catch (ObjectDisposedException) { /* already gone */ }

        work.Dispose();
    }

    // ---- the fixed parts of the page ----

    private static Border Intro()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT THIS PAGE IS", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "A measured account of where your disk went, biggest first, and then — only for " +
            "the parts where it is honest — an offer to get some of it back. Every number " +
            "below is a walk of the folder, not an estimate."));
        panel.Children.Add(Hint(
            "Some of the largest things on a Windows drive cannot be cleared by a program " +
            "running as you, and two of them should not be cleared at all. Those rows are " +
            "here anyway, measured, with Windows' own command written out where there is " +
            "one. Islet does not run those commands and does not delete by hand instead."));
        panel.Children.Add(Hint(
            "There is no memory cleaner here and there will not be: freeing memory on " +
            "Windows means pushing pages out of a working set, and they fault straight back " +
            "in. No registry cleaning, no sweep by age, no guess about what looks like junk."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Border ScanCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP ONE — MEASURE", Style = Find("Heading") });
        panel.Children.Add(_headline);
        panel.Children.Add(_scanButton);
        panel.Children.Add(_status);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Border ActionCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP TWO — CLEAR", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "Nothing arrives ticked. The first button ticks only the rows that cost you " +
            "nothing at all — no re-login, no re-download, no slower build. The second says " +
            "exactly what it will take before it takes it."));
        panel.Children.Add(_safeButton);
        panel.Children.Add(_plan);
        panel.Children.Add(_clearButton);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private void ShowDrive()
    {
        var drive = SpaceSurvey.Drive();

        _headline.Text = drive.Known
            ? $"Drive {drive.Name.TrimEnd('\\')} — {FolderSize.Describe(drive.Used)} used of " +
              $"{FolderSize.Describe(drive.Total)}, {FolderSize.Describe(drive.Free)} free."
            : "Islet could not read how full the drive is.";
    }

    // ---- scanning ----

    private void StartScan()
    {
        if (_busy) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        _rows.Clear();
        _boxes.Clear();
        _listing.Children.Clear();
        _results.Children.Clear();

        _scanButton.IsEnabled = false;
        _scanButton.Content = "Looking…";
        _safeButton.IsEnabled = false;
        _clearButton.IsEnabled = false;
        _clearButton.Content = "Nothing is selected";
        _plan.Visibility = Visibility.Collapsed;
        _status.Text = "Walking each place and adding up what is in it. The component store and " +
                       "your own folders take the longest. You can switch pages; this keeps going.";

        ShowDrive();

        var found = new List<SpaceRow>();

        Task.Run(() =>
        {
            try
            {
                _survey.Scan(
                    onRow: row => found.Add(row),
                    onProgress: where => Dispatcher.BeginInvoke(() =>
                        _status.Text = $"Measuring {where}…"),
                    token);

                Dispatcher.BeginInvoke(() => FinishScan(found));
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(StoppedEarly);
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: disk survey failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    StoppedEarly();
                    _status.Text = "Something went wrong while looking. The log has the detail.";
                });
            }
        }, token);
    }

    private void StoppedEarly()
    {
        _busy = false;
        _scanButton.IsEnabled = true;
        _scanButton.Content = "Look again";
    }

    /// <summary>
    /// Draws the whole listing once, in size order.
    ///
    /// Deliberately not row-by-row as the scan lands: the point of the page is the
    /// order, and a list that reorders itself under the cursor for four minutes is
    /// unreadable. The status line carries the progress instead.
    /// </summary>
    private void FinishScan(List<SpaceRow> found)
    {
        _busy = false;
        _scanButton.IsEnabled = true;
        _scanButton.Content = "Look again";

        found.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));

        var absent = new List<string>();

        foreach (var group in new[]
        {
            SpaceGroup.Windows, SpaceGroup.Developer, SpaceGroup.Apps,
            SpaceGroup.Browsers, SpaceGroup.Leftovers, SpaceGroup.Bin,
        })
        {
            var inGroup = found
                .Where(r => r.Group == group)
                // Shown when there is something to show, when the folder is there
                // but could not be read, or when it is there and only Windows can
                // clear it — that last one is 88 MB of finished Windows Update
                // downloads on this machine, and "not on this machine" is a lie.
                .Where(r => r.Bytes > 0
                            || (r.Available && r.Unreadable > 0)
                            || (r.Present && r.ManualCommand is not null))
                .ToList();

            absent.AddRange(found
                .Where(r => r.Group == group && !inGroup.Contains(r))
                .Select(r => r.Label));

            if (inGroup.Count == 0) continue;

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = Title(group) + "  —  " + FolderSize.Describe(inGroup.Sum(r => r.Bytes)),
                Style = Find("Heading"),
            });

            foreach (var row in inGroup)
            {
                _rows[row.Key] = row;
                panel.Children.Add(Draw(row));
            }

            _listing.Children.Add(new Border { Style = Find("Card"), Child = panel });
        }

        var total = found.Sum(r => r.Bytes);
        var clearable = found.Where(r => r.CanTick).Sum(r => r.Bytes);

        _status.Text =
            $"Measured {FolderSize.Describe(total)} across {found.Count(r => r.Bytes > 0)} places, " +
            $"of which Islet can clear {FolderSize.Describe(clearable)}. Nothing is ticked.";

        var caveat = new StackPanel();
        caveat.Children.Add(new TextBlock { Text = "ABOUT THAT TOTAL", Style = Find("Heading") });
        caveat.Children.Add(Hint(
            "It is not a share of the drive and it will not add up to one. Windows' component " +
            "store is hard-linked into the folders that use it, so its bytes are counted twice " +
            "by anything that walks the disk — including this, which is why that row says so. " +
            "Treat each row as the answer and the total as a sense of scale."));

        _listing.Children.Insert(0, new Border { Style = Find("Card"), Child = caveat });

        if (absent.Count > 0)
        {
            _listing.Children.Add(new Border
            {
                Style = Find("Card"),
                Child = Hint("Nothing on this machine: " + string.Join(", ", absent) + "."),
            });
        }

        _safeButton.IsEnabled = found.Any(r => r.IsObviouslySafe);
        UpdatePlan();
    }

    private static string Title(SpaceGroup group) => group switch
    {
        SpaceGroup.Windows => "WINDOWS ITSELF",
        SpaceGroup.Developer => "PACKAGE MANAGERS AND BUILD TOOLS",
        SpaceGroup.Apps => "APPLICATIONS",
        SpaceGroup.Browsers => "BROWSERS",
        SpaceGroup.Leftovers => "LEFT BEHIND",
        _ => "THE RECYCLE BIN",
    };

    private StackPanel Draw(SpaceRow row)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // A box only where there is something a tick would do. Everywhere else the
        // column is an empty indent, so the rows still line up.
        if (row.CanTick)
        {
            var box = new CheckBox
            {
                IsChecked = false,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
            };
            box.Checked += (_, _) => UpdatePlan();
            box.Unchecked += (_, _) => UpdatePlan();

            _boxes[row.Key] = box;
            Grid.SetColumn(box, 0);
            top.Children.Add(box);
        }
        else
        {
            var spacer = new Border { Width = 28, Margin = new Thickness(0, 0, 12, 0) };
            Grid.SetColumn(spacer, 0);
            top.Children.Add(spacer);
        }

        var label = new TextBlock
        {
            Text = row.Label + Badge(row),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetColumn(label, 1);
        top.Children.Add(label);

        var size = new TextBlock
        {
            Text = row.Bytes > 0 ? FolderSize.Describe(row.Bytes) : "—",
            Style = Find("Hint"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 86,
            TextAlignment = TextAlignment.Right,
        };
        Grid.SetColumn(size, 2);
        top.Children.Add(size);

        stack.Children.Add(top);

        Detail(stack, row.What);
        Detail(stack, "Costs you: " + row.Cost);
        Detail(stack, "Comes back: " + row.Comeback);

        if (row.Evidence is not null) Detail(stack, row.Evidence);
        if (row.SizeCaveat is not null) Detail(stack, row.SizeCaveat);
        if (row.Reason is not null) Detail(stack, row.Reason);

        if (row.Detail is not null)
        {
            var detail = Hint(row.Detail);
            detail.Margin = new Thickness(40, 4, 0, 0);
            detail.FontFamily = new System.Windows.Media.FontFamily("Consolas, Cascadia Mono, Consolas");
            stack.Children.Add(detail);
        }

        if (row.ManualCommand is not null)
        {
            Detail(stack, row.Action == SpaceAction.WindowsTool
                ? "Islet cannot do this one. Windows' own command, to run yourself in a terminal " +
                  "with administrator rights:"
                : "To do it yourself:");

            var command = new TextBox
            {
                Text = row.ManualCommand,
                IsReadOnly = true,
                IsReadOnlyCaretVisible = true,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                FontFamily = new System.Windows.Media.FontFamily("Consolas, Cascadia Mono, Consolas"),
                Margin = new Thickness(40, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
            };
            stack.Children.Add(command);
        }

        return stack;
    }

    private static string Badge(SpaceRow row) => row.Action switch
    {
        SpaceAction.WindowsTool => "   · needs Windows' own tool",
        SpaceAction.LookOnly when row.RecyclePaths.Count > 0 => "   · left behind",
        SpaceAction.LookOnly => "   · Islet will not touch this",
        _ => row.Caution switch
        {
            SpaceCaution.Safe => "   · costs nothing",
            SpaceCaution.Careful => "   · think before ticking",
            _ => string.Empty,
        },
    };

    private static void Detail(StackPanel stack, string text)
    {
        var line = Hint(text);
        line.Margin = new Thickness(40, 2, 0, 0);
        stack.Children.Add(line);
    }

    // ---- ticking and clearing ----

    private void TickTheSafeOnes()
    {
        foreach (var (key, box) in _boxes)
        {
            if (_rows.TryGetValue(key, out var row) && row.IsObviouslySafe) box.IsChecked = true;
        }
    }

    private List<SpaceRow> Selected()
    {
        var chosen = new List<SpaceRow>();

        foreach (var (key, box) in _boxes)
        {
            if (box.IsChecked == true && _rows.TryGetValue(key, out var row)) chosen.Add(row);
        }

        chosen.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        return chosen;
    }

    private void UpdatePlan()
    {
        var chosen = Selected();

        if (chosen.Count == 0)
        {
            _clearButton.IsEnabled = false;
            _clearButton.Content = "Nothing is selected";
            _clearButton.Style = Find("GhostButton");
            _plan.Visibility = Visibility.Collapsed;
            return;
        }

        var bytes = chosen.Sum(r => r.Bytes);

        _clearButton.IsEnabled = !_busy;
        _clearButton.Style = Find("PrimaryButton");
        _clearButton.Content = chosen.Count == 1
            ? $"Clear {FolderSize.Describe(bytes)} — {chosen[0].Label}"
            : $"Clear {FolderSize.Describe(bytes)} from {chosen.Count} places";

        var lines = new List<string>();
        foreach (var row in chosen)
        {
            var fate = row.Category?.IsRecycleBin == true
                ? "emptied for good, with no way back"
                : row.RecyclePaths.Count > 0 || row.Category?.Removal == Removal.Recycle
                    ? "sent to the Recycle Bin"
                    : "deleted";

            lines.Add($"•  {row.Label} — {FolderSize.Describe(row.Bytes)}, {fate}");
        }

        _plan.Text = string.Join('\n', lines);
        _plan.Visibility = Visibility.Visible;
    }

    private void StartClear()
    {
        if (_busy) return;

        var chosen = Selected();
        if (chosen.Count == 0) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        _clearButton.IsEnabled = false;
        _clearButton.Content = "Working…";
        _scanButton.IsEnabled = false;
        _safeButton.IsEnabled = false;
        _results.Children.Clear();
        _status.Text = "Clearing. Anything that is open will be left where it is and reported.";

        Task.Run(() =>
        {
            try
            {
                var outcomes = _survey.Clear(chosen, onEach: null, token);
                Dispatcher.BeginInvoke(() => ShowResults(outcomes));
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(StoppedEarly);
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: clearing failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    StoppedEarly();
                    _status.Text = "Something went wrong while clearing. The log has the detail.";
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
        panel.Children.Add(new TextBlock { Text = "WHAT THE DISK ACTUALLY GOT BACK", Style = Find("Heading") });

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

            panel.Children.Add(new TextBlock
            {
                Text = outcome.Refused
                    ? $"{outcome.Label} — nothing was done; it was not reachable."
                    : $"{outcome.Label} — {FolderSize.Describe(outcome.BytesRemoved)}" +
                      (outcome.WentToRecycleBin ? " moved to the Recycle Bin" : " deleted") +
                      (outcome.BytesAfter > 0
                          ? $", {FolderSize.Describe(outcome.BytesAfter)} left in use"
                          : string.Empty),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        var summary = new System.Text.StringBuilder();
        summary.Append("The disk has ").Append(FolderSize.Describe(freed)).Append(" back.");

        if (moved > 0)
        {
            summary.Append(" A further ").Append(FolderSize.Describe(moved))
                   .Append(" went to the Recycle Bin, which is still on the disk until you empty it — ")
                   .Append("there is a row for that above.");
        }

        if (skipped > 0)
        {
            summary.Append(' ').Append(skipped.ToString(CultureInfo.CurrentCulture))
                   .Append(" item(s) were in use or refused and were left alone.");
        }

        if (refused > 0)
        {
            summary.Append(' ').Append(refused.ToString(CultureInfo.CurrentCulture))
                   .Append(" place(s) could not be reached at all.");
        }

        panel.Children.Add(Hint(summary.ToString()));
        panel.Children.Add(Hint(
            "These figures are a second walk of the same folders, not a total of what was " +
            "asked for. Anything that could not be removed is still there and still counted."));

        _results.Children.Add(new Border { Style = Find("Card"), Child = panel });

        foreach (var box in _boxes.Values) box.IsChecked = false;
        _safeButton.IsEnabled = false;
        UpdatePlan();

        ShowDrive();
        _status.Text = "The sizes above are from before. Look again for current ones.";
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
