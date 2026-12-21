// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The messaging downloads page.
///
/// Four steps, in order, and no step can be reached before the one above it:
///
///   1. Look. Every folder on the list is walked and measured. Nothing is ticked,
///      no rule exists yet, and the page is a report.
///   2. Set a rule. Per folder, off by default, and the line under it says how
///      many files and how many bytes that rule would take — updated as the rule
///      is changed, still without touching anything.
///   3. Preview. Names, counts, sizes, and every file the rule matched that will
///      not be taken, with the reason it will not.
///   4. Remove, to the Recycle Bin. The button says how much and from where. The
///      report afterwards is built by looking at the disk, so a file that was
///      locked appears as still there rather than as freed space.
///
/// There is no schedule here and no "do this at startup". A rule being on means
/// "this is what I would like removed when I press the button", not "do this while
/// I am not looking".
/// </summary>
internal sealed class MessagingView : UserControl, IRetainsWork, IDisposable
{
    private readonly IReadOnlyList<MessagingFolder> _folders = MessagingFolders.Build();
    private readonly Dictionary<string, RetentionRule> _rules;
    private readonly Dictionary<string, MessagingScan> _scans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FolderRow> _rows = new(StringComparer.Ordinal);
    private readonly List<RetentionPlan> _plans = [];

    private readonly StackPanel _list = new();
    private readonly StackPanel _previewPanel = new();
    private readonly StackPanel _results = new();
    private readonly Border _previewCard;

    private readonly Button _scanButton;
    private readonly Button _previewButton;
    private readonly Button _removeButton;
    private readonly TextBlock _status;

    private CancellationTokenSource? _work;
    private bool _busy;
    private bool _scanned;

    internal MessagingView()
    {
        _rules = MessagingRules.Load(_folders);

        _scanButton = new Button
        {
            Content = "Look at what is there",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _scanButton.Click += (_, _) => StartScan();

        _previewButton = new Button
        {
            Content = "No rule is on",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = false,
        };
        _previewButton.Click += (_, _) => ShowPreview();

        _removeButton = new Button
        {
            Content = "Nothing to remove",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = false,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _removeButton.Click += (_, _) => StartSweep();

        _status = new TextBlock { Style = Find("Hint"), Margin = new Thickness(0, 12, 0, 0) };

        _previewCard = new Border { Style = Find("Card"), Visibility = Visibility.Collapsed };
        var previewOuter = new StackPanel();
        previewOuter.Children.Add(new TextBlock { Text = "WHAT WOULD GO", Style = Find("Heading") });
        previewOuter.Children.Add(_previewPanel);
        previewOuter.Children.Add(_removeButton);
        _previewCard.Child = previewOuter;

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(ScanCard());
        root.Children.Add(new Border { Style = Find("Card"), Child = Listing() });
        root.Children.Add(PreviewStepCard());
        root.Children.Add(_previewCard);
        root.Children.Add(_results);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        BuildRows();
    }

    /// <summary>True while a walk or a sweep is running, so the window does not drop the page.</summary>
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

    // ---- the page ----

    private static Border Intro()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHERE THE CHAT APPS PUT THINGS", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "WhatsApp, Telegram and Signal save what people send you into folders of their " +
            "own and never take anything out again. Years of somebody else's forwarded " +
            "video is a normal thing to find here."));
        panel.Children.Add(Hint(
            "Every folder below is written down in Islet by name. Nothing is found by " +
            "searching your home directory, and no folder outside this list can be " +
            "reached. Some of them are an app's own data rather than saved copies; those " +
            "are measured and shown, and they cannot be given a rule."));
        panel.Children.Add(Hint(
            "Rules are off until you turn one on, they only ever run when you press the " +
            "button on this page, and everything removed goes to the Recycle Bin. A file " +
            "that will not go to the Recycle Bin is left where it is and named — it is " +
            "never deleted outright instead."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Border ScanCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP ONE — LOOK", Style = Find("Heading") });
        panel.Children.Add(_scanButton);
        panel.Children.Add(_status);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private StackPanel Listing()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "THE FOLDERS", Style = Find("Heading") });
        panel.Children.Add(_list);
        return panel;
    }

    private Border PreviewStepCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP TWO — SEE EXACTLY WHAT WOULD GO", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "Nothing is removed by this button. It lists the files each rule would take, " +
            "what that adds up to, and every file a rule matched that Islet will not touch " +
            "and why."));
        panel.Children.Add(_previewButton);

        return new Border { Style = Find("Card"), Child = panel };
    }

    // ---- one folder's row ----

    /// <summary>The controls for one folder, kept so the scan can fill them in.</summary>
    private sealed class FolderRow
    {
        internal required MessagingFolder Folder { get; init; }

        internal required StackPanel Panel { get; init; }

        internal required TextBlock Size { get; init; }

        internal required TextBlock Detail { get; init; }

        internal required StackPanel Breakdown { get; init; }

        internal StackPanel? RuleBox { get; init; }

        internal CheckBox? Enabled { get; init; }

        internal ComboBox? Days { get; init; }

        internal Dictionary<MediaKind, CheckBox> Kinds { get; } = [];

        internal TextBlock? Effect { get; init; }
    }

    private void BuildRows()
    {
        foreach (var folder in _folders) _list.Children.Add(BuildRow(folder));
    }

    private Border BuildRow(MessagingFolder folder)
    {
        var size = new TextBlock
        {
            Text = "—",
            Style = Find("Hint"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 96,
            TextAlignment = TextAlignment.Right,
        };

        var label = new TextBlock
        {
            Text = folder.Label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(label, 0);
        Grid.SetColumn(size, 1);
        head.Children.Add(label);
        head.Children.Add(size);

        var path = Hint(folder.Path);
        path.Margin = new Thickness(0, 2, 0, 0);

        var detail = Hint(folder.Why + "  (" + MessagingFolders.Describe(folder.Evidence) + ")");
        detail.Margin = new Thickness(0, 4, 0, 0);

        var breakdown = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 14), Tag = folder.Key };
        panel.Children.Add(head);
        panel.Children.Add(path);
        panel.Children.Add(detail);
        panel.Children.Add(breakdown);

        FolderRow row;

        if (!folder.Sweepable)
        {
            var refusal = Hint(folder.NotSweepableReason ?? "Islet will not remove anything from this folder.");
            refusal.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(refusal);

            row = new FolderRow
            {
                Folder = folder,
                Panel = panel,
                Size = size,
                Detail = detail,
                Breakdown = breakdown,
            };
        }
        else
        {
            var enabled = new CheckBox
            {
                Content = "Remove received files older than",
                IsChecked = _rules.TryGetValue(folder.Key, out var saved) && saved.Enabled,
                IsEnabled = false,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };

            var days = new ComboBox
            {
                IsEnabled = false,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 108,
            };

            foreach (var choice in (int[])[7, 14, 30, 60, 90, 180, 365])
            {
                days.Items.Add(new ComboBoxItem
                {
                    Content = choice == 365 ? "a year" : $"{choice} days",
                    Tag = choice,
                });
            }

            var current = _rules.TryGetValue(folder.Key, out var rule) ? rule.OlderThanDays : 30;
            days.SelectedIndex = IndexOfDays(days, current);

            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(enabled);
            line.Children.Add(days);

            var kinds = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

            // Hidden until a walk has found something here. An empty folder, or one
            // belonging to an app nobody installed, has nothing to make a rule about,
            // and a row of greyed-out boxes under "Not on this machine" is four lines
            // of furniture saying nothing.
            var ruleBox = new StackPanel
            {
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed,
            };
            ruleBox.Children.Add(line);
            ruleBox.Children.Add(kinds);

            var effect = Hint("Look first; the rule will say what it would take.");
            effect.Margin = new Thickness(0, 8, 0, 0);
            ruleBox.Children.Add(effect);

            panel.Children.Add(ruleBox);

            row = new FolderRow
            {
                Folder = folder,
                Panel = panel,
                Size = size,
                Detail = detail,
                Breakdown = breakdown,
                RuleBox = ruleBox,
                Enabled = enabled,
                Days = days,
                Effect = effect,
            };

            foreach (var kind in (MediaKind[])[MediaKind.Video, MediaKind.Image, MediaKind.Audio, MediaKind.Document, MediaKind.Other])
            {
                var box = new CheckBox
                {
                    Content = Capitalise(Retention.Describe(kind)),
                    IsChecked = _rules.TryGetValue(folder.Key, out var r) && r.Kinds.Contains(kind),
                    IsEnabled = false,
                    Margin = new Thickness(0, 0, 16, 4),
                };

                box.Checked += (_, _) => RuleChanged(folder.Key);
                box.Unchecked += (_, _) => RuleChanged(folder.Key);

                kinds.Children.Add(box);
                row.Kinds[kind] = box;
            }

            enabled.Checked += (_, _) => RuleChanged(folder.Key);
            enabled.Unchecked += (_, _) => RuleChanged(folder.Key);
            days.SelectionChanged += (_, _) => RuleChanged(folder.Key);
        }

        _rows[folder.Key] = row;

        return new Border
        {
            Child = panel,
            Margin = new Thickness(0, 0, 0, 0),
        };
    }

    private static int IndexOfDays(ComboBox box, int days)
    {
        for (var i = 0; i < box.Items.Count; i++)
        {
            if (box.Items[i] is ComboBoxItem item && item.Tag is int value && value == days) return i;
        }

        return 2;
    }

    // ---- step one ----

    private void StartScan()
    {
        if (_busy) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        _scans.Clear();
        _plans.Clear();
        _results.Children.Clear();
        _previewPanel.Children.Clear();
        _previewCard.Visibility = Visibility.Collapsed;

        foreach (var row in _rows.Values)
        {
            row.Breakdown.Children.Clear();
            row.Size.Text = "…";
        }

        _scanButton.IsEnabled = false;
        _scanButton.Content = "Looking…";
        _previewButton.IsEnabled = false;
        _removeButton.IsEnabled = false;
        _status.Text = "Walking each folder. A folder with a hundred thousand files in it takes a moment.";

        var folders = _folders;

        Task.Run(() =>
        {
            try
            {
                foreach (var folder in folders)
                {
                    token.ThrowIfCancellationRequested();

                    var scan = MessagingScanner.Measure(folder, token);
                    Dispatcher.BeginInvoke(() => ShowScan(scan));
                }

                Dispatcher.BeginInvoke(FinishScan);
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _busy = false;
                    _scanButton.IsEnabled = true;
                    _scanButton.Content = "Look again";
                });
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: messaging scan failed: {ex.Message}");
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

    private void ShowScan(MessagingScan scan)
    {
        _scans[scan.Folder.Key] = scan;

        if (!_rows.TryGetValue(scan.Folder.Key, out var row)) return;

        if (!scan.Exists)
        {
            row.Size.Text = "—";
            row.Breakdown.Children.Add(Small("Not on this machine. Nothing to do."));
            Enable(row, false);
            return;
        }

        if (scan.Count == 0)
        {
            row.Size.Text = "nothing";
            row.Breakdown.Children.Add(Small(
                scan.LinksSkipped > 0
                    ? "This folder is a shortcut to somewhere else. Islet does not follow one."
                    : "Empty."));
            Enable(row, false);
            return;
        }

        row.Size.Text = FolderSize.Describe(scan.Bytes);

        var now = DateTime.Now;

        row.Breakdown.Children.Add(Small(
            $"{scan.Count:N0} files." +
            (scan.Unreadable > 0 ? $"  {scan.Unreadable} folders inside could not be read, so this is at least that much." : string.Empty) +
            (scan.LinksSkipped > 0 ? $"  {scan.LinksSkipped} shortcuts were stepped over, not followed." : string.Empty) +
            (scan.Truncated ? $"  Stopped after {MessagingScanner.FileLimit:N0} files; there are more." : string.Empty)));

        var kinds = new List<string>();
        foreach (var kind in (MediaKind[])[MediaKind.Video, MediaKind.Image, MediaKind.Audio, MediaKind.Document, MediaKind.Other])
        {
            var count = scan.CountOf(kind);
            if (count == 0) continue;
            kinds.Add($"{Retention.Describe(kind)} {count:N0} ({FolderSize.Describe(scan.BytesOf(kind))})");
        }

        if (kinds.Count > 0) row.Breakdown.Children.Add(Small("By kind — " + string.Join(";  ", kinds)));

        var buckets = MessagingScanner.Buckets(scan.Files, now);
        if (buckets.Count > 0)
        {
            var text = buckets.Select(b => $"{b.Label}: {b.Files:N0} ({FolderSize.Describe(b.Bytes)})");
            row.Breakdown.Children.Add(Small("By age — " + string.Join(";  ", text)));
        }

        Enable(row, scan.Folder.Sweepable);
        UpdateEffect(row);
    }

    private static void Enable(FolderRow row, bool on)
    {
        if (row.RuleBox is not null) row.RuleBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (row.Enabled is not null) row.Enabled.IsEnabled = on;
        if (row.Days is not null) row.Days.IsEnabled = on;
        foreach (var box in row.Kinds.Values) box.IsEnabled = on;
    }

    private void FinishScan()
    {
        _busy = false;
        _scanned = true;
        _scanButton.IsEnabled = true;
        _scanButton.Content = "Look again";

        var present = _scans.Values.Where(s => s.Exists && s.Count > 0).ToList();
        var total = present.Sum(s => s.Bytes);

        var on = _rules.Values.Count(r => r.Enabled && r.Kinds.Count > 0);

        _status.Text = present.Count == 0
            ? "None of these folders has anything in it. Either the apps are not installed, or " +
              "they have not saved anything here."
            : $"{FolderSize.Describe(total)} across {present.Count} " +
              (present.Count == 1 ? "folder" : "folders") +
              ". Nothing has been removed. " +
              (on == 0
                  ? "No rule is on."
                  : on == 1
                      ? "One rule is on; it runs only when you press the button below."
                      : $"{on} rules are on; they run only when you press the button below.");

        UpdateAllEffects();
    }

    // ---- step two: rules and their effect ----

    private void RuleChanged(string key)
    {
        if (!_rows.TryGetValue(key, out var row)) return;
        if (!_rules.TryGetValue(key, out var rule)) return;

        rule.Enabled = row.Enabled?.IsChecked == true;

        if (row.Days?.SelectedItem is ComboBoxItem item && item.Tag is int days)
        {
            rule.OlderThanDays = days;
        }

        rule.Kinds.Clear();
        foreach (var (kind, box) in row.Kinds)
        {
            if (box.IsChecked == true) rule.Kinds.Add(kind);
        }

        MessagingRules.Save(_rules.Values);

        UpdateEffect(row);
        UpdateAllEffects();

        // A rule changed invalidates a preview that was built from the old one.
        _plans.Clear();
        _previewCard.Visibility = Visibility.Collapsed;
        _removeButton.IsEnabled = false;
        _removeButton.Content = "Nothing to remove";
        _removeButton.Style = Find("GhostButton");
    }

    private void UpdateEffect(FolderRow row)
    {
        if (row.Effect is null) return;

        if (!_scans.TryGetValue(row.Folder.Key, out var scan) || !scan.Exists || scan.Count == 0)
        {
            row.Effect.Text = _scanned ? "Nothing here." : "Look first; the rule will say what it would take.";
            return;
        }

        if (!_rules.TryGetValue(row.Folder.Key, out var rule) || !rule.Enabled)
        {
            row.Effect.Text = "Off. Nothing in this folder will be touched.";
            return;
        }

        if (rule.Kinds.Count == 0)
        {
            row.Effect.Text = "On, but no kind is ticked, so it would take nothing.";
            return;
        }

        var plan = Retention.Plan(row.Folder, scan.ResolvedRoot ?? string.Empty, scan.Files, rule, DateTime.Now);

        var text = plan.Removing.Count == 0
            ? "Nothing in this folder is old enough yet."
            : $"Would remove {plan.Removing.Count:N0} files, {FolderSize.Describe(plan.BytesRemoving)}, to the Recycle Bin.";

        if (plan.Skipping.Count > 0)
        {
            text += $"  {plan.Skipping.Count:N0} matched and will be left alone — press the button below to see why.";
        }

        row.Effect.Text = text;
    }

    private void UpdateAllEffects()
    {
        var on = 0;

        foreach (var row in _rows.Values)
        {
            if (row.Enabled is null) continue;
            UpdateEffect(row);

            if (_rules.TryGetValue(row.Folder.Key, out var rule) && rule.Enabled && rule.Kinds.Count > 0) on++;
        }

        _previewButton.IsEnabled = _scanned && on > 0 && !_busy;
        _previewButton.Content = on == 0
            ? "No rule is on"
            : on == 1 ? "Show me exactly what would go" : $"Show me exactly what would go ({on} rules)";
        _previewButton.Style = on > 0 && _scanned ? Find("PrimaryButton") : Find("GhostButton");
    }

    private void ShowPreview()
    {
        _plans.Clear();
        _previewPanel.Children.Clear();

        var now = DateTime.Now;

        foreach (var folder in _folders)
        {
            if (!folder.Sweepable) continue;
            if (!_scans.TryGetValue(folder.Key, out var scan) || !scan.Exists) continue;
            if (!_rules.TryGetValue(folder.Key, out var rule) || !rule.Enabled) continue;

            var plan = Retention.Plan(folder, scan.ResolvedRoot ?? string.Empty, scan.Files, rule, now);
            if (plan.Removing.Count == 0 && plan.Skipping.Count == 0) continue;

            _plans.Add(plan);
            _previewPanel.Children.Add(PreviewFor(plan, rule));
        }

        _previewCard.Visibility = Visibility.Visible;

        var removing = _plans.Sum(p => p.Removing.Count);
        var bytes = _plans.Sum(p => p.BytesRemoving);

        if (removing == 0)
        {
            _removeButton.IsEnabled = false;
            _removeButton.Content = "Nothing to remove";
            _removeButton.Style = Find("GhostButton");
            return;
        }

        _removeButton.IsEnabled = true;
        _removeButton.Style = Find("PrimaryButton");
        _removeButton.Content = _plans.Count == 1
            ? $"Move {removing:N0} files ({FolderSize.Describe(bytes)}) to the Recycle Bin"
            : $"Move {removing:N0} files ({FolderSize.Describe(bytes)}) from {_plans.Count} folders to the Recycle Bin";
    }

    private static StackPanel PreviewFor(RetentionPlan plan, RetentionRule rule)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 12) };

        panel.Children.Add(new TextBlock
        {
            Text = plan.Folder.Label,
            TextWrapping = TextWrapping.Wrap,
        });

        var kinds = string.Join(", ", rule.Kinds.Select(Retention.Describe));
        panel.Children.Add(Small(
            $"Rule: {kinds}, older than {rule.OlderThanDays} days. " +
            $"A file exactly {rule.OlderThanDays} days old is kept."));

        if (plan.Removing.Count > 0)
        {
            panel.Children.Add(Small(
                $"Would move {Files(plan.Removing.Count)}, {FolderSize.Describe(plan.BytesRemoving)}, " +
                "to the Recycle Bin."));

            // The largest first: a list of ten names out of forty thousand is only
            // useful if it is the ten that matter, and what matters here is size.
            foreach (var file in plan.Removing.OrderByDescending(f => f.Bytes).Take(10))
            {
                panel.Children.Add(Small(
                    $"    {FileNameOf(file.Path)} — {FolderSize.Describe(file.Bytes)}, " +
                    $"{Days(file.Stamp)}"));
            }

            if (plan.Removing.Count > 10)
            {
                panel.Children.Add(Small($"    … and {plan.Removing.Count - 10:N0} more."));
            }
        }
        else
        {
            panel.Children.Add(Small("Nothing in this folder matches."));
        }

        if (plan.Skipping.Count > 0)
        {
            panel.Children.Add(Small(
                $"Left alone: {Files(plan.Skipping.Count)}, {FolderSize.Describe(plan.BytesSkipping)}."));

            foreach (var group in plan.Skipping.GroupBy(s => s.Reason).OrderByDescending(g => g.Count()))
            {
                panel.Children.Add(Small(
                    $"    {group.Count():N0} — {Retention.Describe(group.Key)}."));
            }
        }

        return panel;
    }

    // ---- step three ----

    private void StartSweep()
    {
        if (_busy || _plans.Count == 0) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        _removeButton.IsEnabled = false;
        _removeButton.Content = "Moving them…";
        _previewButton.IsEnabled = false;
        _scanButton.IsEnabled = false;
        _results.Children.Clear();

        var plans = _plans.ToList();
        var roots = plans.ToDictionary(
            p => p.Folder.Key,
            p => _scans.TryGetValue(p.Folder.Key, out var scan) ? scan.ResolvedRoot : null,
            StringComparer.Ordinal);

        Task.Run(() =>
        {
            var outcomes = new List<SweepOutcome>();

            try
            {
                foreach (var plan in plans)
                {
                    token.ThrowIfCancellationRequested();
                    outcomes.Add(MessagingSweeper.Sweep(plan, roots[plan.Folder.Key], token));
                }

                Dispatcher.BeginInvoke(() => FinishSweep(outcomes));
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(() => FinishSweep(outcomes));
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: messaging sweep failed: {ex.Message}");
                Dispatcher.BeginInvoke(() => FinishSweep(outcomes));
            }
        }, token);
    }

    private void FinishSweep(List<SweepOutcome> outcomes)
    {
        _busy = false;
        _scanButton.IsEnabled = true;
        _previewButton.IsEnabled = true;
        _removeButton.IsEnabled = false;
        _removeButton.Content = "Done — look again to see where things stand";
        _removeButton.Style = Find("GhostButton");

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT ACTUALLY HAPPENED", Style = Find("Heading") });

        var removed = outcomes.Sum(o => o.Removed.Count);
        var bytes = outcomes.Sum(o => o.BytesRemoved);
        var skipped = outcomes.Sum(o => o.Skipped.Count);

        panel.Children.Add(Hint(
            $"{removed:N0} files, {FolderSize.Describe(bytes)}, are in the Recycle Bin. " +
            "They are still taking up space until it is emptied, and they can be put back " +
            "until then."));

        if (skipped > 0)
        {
            panel.Children.Add(Hint(
                $"{skipped:N0} files were left where they are. Every one is listed below with " +
                "the reason; none of them was deleted another way."));
        }

        foreach (var outcome in outcomes)
        {
            panel.Children.Add(Small(
                outcome.Blocked
                    ? $"{outcome.Folder.Label} — nothing done. {outcome.BlockedReason}"
                    : $"{outcome.Folder.Label} — {outcome.Removed.Count:N0} moved " +
                      $"({FolderSize.Describe(outcome.BytesRemoved)}), {outcome.Skipped.Count:N0} left."));

            foreach (var group in outcome.Skipped.GroupBy(s => s.Reason).OrderByDescending(g => g.Count()))
            {
                panel.Children.Add(Small($"    {group.Count():N0} — {Retention.Describe(group.Key)}."));
            }
        }

        _results.Children.Add(new Border { Style = Find("Card"), Child = panel });

        _plans.Clear();
        _previewCard.Visibility = Visibility.Collapsed;
    }

    // ---- odds and ends ----

    private static string Files(int count) =>
        count == 1 ? "1 file" : string.Create(CultureInfo.CurrentCulture, $"{count:N0} files");

    private static string FileNameOf(string path)
    {
        try { return Path.GetFileName(path); }
        catch (ArgumentException) { return path; }
    }

    private static string Days(DateTime stamp)
    {
        var days = (DateTime.Now - stamp).TotalDays;

        if (days < 0) return "dated in the future";
        if (days < 1) return "today";
        if (days < 2) return "yesterday";
        if (days < 60) return string.Create(CultureInfo.CurrentCulture, $"{(int)days} days old");

        return string.Create(CultureInfo.CurrentCulture, $"{(int)(days / 30)} months old");
    }

    private static string Capitalise(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static TextBlock Small(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 0),
    };

    private static System.Windows.Style? Find(string key) =>
        Application.Current?.TryFindResource(key) as System.Windows.Style;
}
