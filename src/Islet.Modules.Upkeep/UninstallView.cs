// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>
/// The uninstall page.
///
/// It is three steps and they only go forwards, because the order is the safety:
///
///   1. Look at what is installed. Four sources, merged, with where each entry
///      came from on the row.
///   2. Run the publisher's own uninstaller and wait for it to finish. Islet does
///      not remove the program itself and does not pretend it could do it better.
///   3. Only then, look for what was left behind — and show every candidate with
///      its full path, its measured size, and a sentence saying why Islet thinks
///      it belonged to the program. Nothing is ticked. The button that removes
///      says how much and where it goes.
///
/// The sentence on every leftover row is the feature. "Its name matches the
/// application's exactly — but that is a name, not a record" is not padding; it is
/// the difference between a person deciding and a person trusting. The rows that
/// say that are the rows where this module is guessing, and it says so on each one
/// rather than once at the top where nobody reads it.
/// </summary>
internal sealed class UninstallView : UserControl, IRetainsWork, IDisposable
{
    private readonly StackPanel _appRows = new();
    private readonly StackPanel _leftoverRows = new();
    private readonly StackPanel _results = new();
    private readonly StackPanel _detail = new();
    private readonly StackPanel _console = new();

    private readonly Border _listCard;
    private readonly Border _detailCard;
    private readonly Border _consoleCard;
    private readonly Border _leftoverCard;

    private readonly TextBox _filter;
    private readonly Button _scanButton;
    private readonly Button _uninstallButton;
    private readonly Button _removeButton;
    private readonly TextBlock _status;
    private readonly TextBlock _leftoverStatus;

    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.Ordinal);
    private readonly LeftoverHunt _hunt = new();
    private readonly Allowlist _gate = Allowlist.OfLeftoverContainers();

    private IReadOnlyList<InstalledApp> _apps = [];
    private IReadOnlyList<Leftover> _leftovers = [];
    private InstalledApp? _selected;
    private string? _backupFolder;

    private CancellationTokenSource? _work;
    private bool _busy;

    internal UninstallView()
    {
        _scanButton = new Button
        {
            Content = "Look at what is installed",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _scanButton.Click += (_, _) => StartInventory();

        _filter = new TextBox
        {
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(8, 4, 8, 4),
            Visibility = Visibility.Collapsed,
        };
        _filter.TextChanged += (_, _) => ShowApps();

        _status = new TextBlock { Style = Find("Hint"), Margin = new Thickness(0, 12, 0, 0) };
        _leftoverStatus = new TextBlock { Style = Find("Hint"), Margin = new Thickness(0, 4, 0, 0) };

        _uninstallButton = new Button
        {
            Content = "Run its uninstaller",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _uninstallButton.Click += (_, _) => StartUninstall();

        _removeButton = new Button
        {
            Content = "Nothing is ticked",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = false,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _removeButton.Click += (_, _) => StartRemoval();

        _listCard = Card("WHAT IS INSTALLED", Scroller(_appRows, 420));
        _listCard.Visibility = Visibility.Collapsed;

        _detailCard = Card("STEP TWO \u2014 THE PUBLISHER'S OWN UNINSTALLER", _detail);
        _detailCard.Visibility = Visibility.Collapsed;

        _consoleCard = Card("WHAT IT IS DOING", Scroller(_console, 240));
        _consoleCard.Visibility = Visibility.Collapsed;

        _leftoverCard = Card("STEP THREE \u2014 WHAT WAS LEFT BEHIND", LeftoverPanel());
        _leftoverCard.Visibility = Visibility.Collapsed;

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(ScanCard());
        root.Children.Add(_listCard);
        root.Children.Add(_detailCard);
        root.Children.Add(_consoleCard);
        root.Children.Add(_leftoverCard);
        root.Children.Add(_results);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };
    }

    /// <summary>True while anything is running, so the window does not drop the page mid-uninstall.</summary>
    public bool IsHoldingWork => _busy;

    public void Dispose()
    {
        var work = _work;
        _work = null;

        if (work is null) return;

        try { work.Cancel(); }
        catch (ObjectDisposedException) { }

        work.Dispose();
    }

    // ---- the page ----

    private static Border Intro()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT THIS DOES, AND WHAT IT REFUSES TO DO", Style = Find("Heading") });
        panel.Children.Add(Hint(
            "Windows removes the program and leaves the rest: a folder of settings, a key in the " +
            "registry, a shortcut that starts something that is not there, a scheduled task that " +
            "fails every morning. This finds those and offers to remove them."));
        panel.Children.Add(Hint(
            "The program itself is always removed by the publisher's own uninstaller, never by " +
            "Islet. An uninstaller knows which files are its, which are shared, and what has to " +
            "be unregistered first. Nothing outside it knows any of that."));
        panel.Children.Add(Hint(
            "A leftover is a guess. A folder named after an app is evidence, not proof \u2014 it may " +
            "be the only copy of something you wrote. So nothing is ticked for you, every row " +
            "shows its full path, its real size and why Islet thinks it belonged to the program, " +
            "files go to the Recycle Bin rather than being deleted, and every registry key is " +
            "exported to a .reg file before it goes."));
        panel.Children.Add(Hint(
            "Nothing here asks for administrator rights. A program installed for every user, or a " +
            "service, is shown with the command to remove it and left for you to run."));

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Border ScanCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP ONE", Style = Find("Heading") });
        panel.Children.Add(_scanButton);
        panel.Children.Add(_filter);
        panel.Children.Add(_status);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private StackPanel LeftoverPanel()
    {
        var panel = new StackPanel();
        panel.Children.Add(_leftoverStatus);
        panel.Children.Add(_leftoverRows);
        panel.Children.Add(_removeButton);
        return panel;
    }

    private static Border Card(string heading, UIElement body)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, Style = Find("Heading") });
        panel.Children.Add(body);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private static ScrollViewer Scroller(UIElement content, double maxHeight) => new()
    {
        Focusable = false,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        MaxHeight = maxHeight,
        Content = content,
    };

    // ---- step one: the inventory ----

    private void StartInventory()
    {
        if (_busy) return;

        Begin();

        _scanButton.Content = "Reading\u2026";
        _status.Text = "Reading both registry hives in both views, the Store packages, and winget. " +
                       "The winget part is a process and takes a few seconds.";

        _appRows.Children.Clear();
        _detailCard.Visibility = Visibility.Collapsed;
        _leftoverCard.Visibility = Visibility.Collapsed;
        _consoleCard.Visibility = Visibility.Collapsed;
        _results.Children.Clear();
        _selected = null;

        var token = _work!.Token;

        Task.Run(() =>
        {
            try
            {
                var apps = InstalledApps.List(token);

                Dispatcher.BeginInvoke(() =>
                {
                    _apps = apps;
                    End();
                    _scanButton.Content = "Look again";
                    _filter.Visibility = Visibility.Visible;
                    _listCard.Visibility = Visibility.Visible;
                    _status.Text = string.Create(CultureInfo.CurrentCulture,
                        $"{apps.Count} applications. Pick one; nothing happens until you press the button on its card.");
                    ShowApps();
                });
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(() => { End(); _scanButton.Content = "Look again"; });
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: reading the installed list failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    End();
                    _scanButton.Content = "Look again";
                    _status.Text = "Something went wrong while reading the list. The log has the detail.";
                });
            }
        }, token);
    }

    private void ShowApps()
    {
        _appRows.Children.Clear();

        var needle = _filter.Text?.Trim() ?? string.Empty;

        foreach (var app in _apps)
        {
            if (needle.Length > 0
                && app.Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) < 0
                && (app.Publisher ?? string.Empty).IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) < 0)
            {
                continue;
            }

            _appRows.Children.Add(AppRow(app));
        }

        if (_appRows.Children.Count == 0) _appRows.Children.Add(Hint("Nothing matches that."));
    }

    private StackPanel AppRow(InstalledApp app)
    {
        var choose = new RadioButton
        {
            GroupName = "installed-app",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        choose.Checked += (_, _) => Select(app);

        var name = new TextBlock
        {
            Text = app.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var size = new TextBlock
        {
            Text = app.SizeBytes > 0 ? FolderSize.Describe(app.SizeBytes) : "\u2014",
            Style = Find("Hint"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 86,
            TextAlignment = TextAlignment.Right,
        };

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(choose, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(size, 2);
        top.Children.Add(choose);
        top.Children.Add(name);
        top.Children.Add(size);

        var bits = new List<string>();
        if (!string.IsNullOrWhiteSpace(app.Publisher)) bits.Add(app.Publisher!);
        if (!string.IsNullOrWhiteSpace(app.Version)) bits.Add("v" + app.Version);
        if (app.InstalledOn is not null) bits.Add("installed " + AppName.Describe(app.InstalledOn));
        bits.Add(app.OriginSummary);
        if (app.NeedsElevation) bits.Add("needs administrator");

        var detail = Hint(string.Join("  \u00b7  ", bits));
        detail.Margin = new Thickness(24, 2, 0, 0);

        var row = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
        row.Children.Add(top);
        row.Children.Add(detail);

        return row;
    }

    // ---- step two: the uninstaller ----

    private void Select(InstalledApp app)
    {
        _selected = app;
        _detail.Children.Clear();
        _leftoverCard.Visibility = Visibility.Collapsed;
        _consoleCard.Visibility = Visibility.Collapsed;
        _results.Children.Clear();

        _detail.Children.Add(new TextBlock
        {
            Text = app.Name,
            Style = Find("SubHeading"),
            TextWrapping = TextWrapping.Wrap,
        });

        var facts = new List<string>
        {
            $"Publisher: {app.Publisher ?? "not recorded"}",
            $"Version: {app.Version ?? "not recorded"}",
            $"Installed: {AppName.Describe(app.InstalledOn)}",
            app.SizeBytes > 0
                ? $"Size: {FolderSize.Describe(app.SizeBytes)} (the installer's estimate, not a measurement)"
                : "Size: not recorded",
            $"Where it was found: {app.OriginSummary}",
            $"Install folder: {app.InstallLocation ?? "not recorded"}",
        };

        _detail.Children.Add(Hint(string.Join('\n', facts)));

        _detail.Children.Add(Hint("What Islet would run:"));
        _detail.Children.Add(new TextBox
        {
            Text = UninstallRunner.ManualCommandFor(app),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Padding = new Thickness(8, 4, 8, 4),
        });

        if (app.NeedsElevation)
        {
            _detail.Children.Add(Hint(
                (app.ElevationReason ?? "This needs administrator rights.") +
                " Copy the line above into a console you started as administrator, run it, " +
                "then come back and look again \u2014 Islet will still find the leftovers."));

            _uninstallButton.IsEnabled = false;
            _uninstallButton.Content = "Islet will not elevate";
            _uninstallButton.Style = Find("GhostButton");
        }
        else if (!app.CanUninstall)
        {
            _detail.Children.Add(Hint(
                "Nothing on this machine records a way to remove this one. Islet will not invent one."));

            _uninstallButton.IsEnabled = false;
            _uninstallButton.Content = "Nothing to run";
            _uninstallButton.Style = Find("GhostButton");
        }
        else
        {
            _uninstallButton.IsEnabled = !_busy;
            _uninstallButton.Content = $"Run {app.Name}'s own uninstaller";
            _uninstallButton.Style = Find("PrimaryButton");
        }

        _detail.Children.Add(_uninstallButton);
        _detailCard.Visibility = Visibility.Visible;
    }

    private void StartUninstall()
    {
        if (_busy || _selected is null) return;

        var app = _selected;

        Begin();

        _console.Children.Clear();
        _consoleCard.Visibility = Visibility.Visible;
        _leftoverCard.Visibility = Visibility.Collapsed;
        _results.Children.Clear();

        _uninstallButton.IsEnabled = false;
        _uninstallButton.Content = "Waiting for the uninstaller\u2026";

        Say("Islet is not removing anything. The publisher's uninstaller is.");

        var token = _work!.Token;

        Task.Run(() =>
        {
            try
            {
                var outcome = UninstallRunner.Run(app, line => Dispatcher.BeginInvoke(() => Say(line)), token);
                UninstallRunner.Record(app, outcome);

                Dispatcher.BeginInvoke(() => Say(Describe(outcome)));

                if (!outcome.Finished)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        End();
                        _uninstallButton.IsEnabled = true;
                        _uninstallButton.Content = $"Run {app.Name}'s own uninstaller";
                        Say("Nothing was looked for: the uninstaller has not finished, and what it leaves " +
                            "behind is not known until it has.");
                    });
                    return;
                }

                Dispatcher.BeginInvoke(() => Say("Reading the installed list again to see whether it actually went\u2026"));

                var fresh = InstalledApps.List(token);
                var stillThere = UninstallRunner.StillInstalled(app, fresh);

                Dispatcher.BeginInvoke(() => Say(stillThere
                    ? "It is still in the installed list. Either the uninstaller handed off to another " +
                      "process that is still working, or it did not finish. Leftovers are not looked for " +
                      "while the program is still registered."
                    : "It is gone from the installed list. Looking for what it left\u2026"));

                if (stillThere)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        End();
                        _uninstallButton.IsEnabled = true;
                        _uninstallButton.Content = "Run it again";
                    });
                    return;
                }

                var leftovers = _hunt.Find(app, fresh, token);

                Dispatcher.BeginInvoke(() =>
                {
                    _apps = fresh;
                    _leftovers = leftovers;
                    End();
                    _uninstallButton.IsEnabled = false;
                    _uninstallButton.Content = "Removed";
                    ShowLeftovers(app);
                    ShowApps();
                });
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(End);
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: uninstall failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    End();
                    _uninstallButton.IsEnabled = true;
                    Say("Something went wrong. The log has the detail.");
                });
            }
        }, token);
    }

    private static string Describe(UninstallOutcome outcome)
    {
        if (!outcome.Started) return outcome.Message ?? "The uninstaller did not start.";
        if (!outcome.Finished) return outcome.Message ?? "Islet stopped waiting; the uninstaller is still running.";

        var code = outcome.ExitCode switch
        {
            0 => "finished",
            1602 => "was cancelled",
            1605 => "said the product was not installed",
            3010 => "finished and wants a restart",
            _ => string.Create(CultureInfo.CurrentCulture, $"exited with code {outcome.ExitCode}"),
        };

        return $"The {outcome.Route} {code}."
               + (outcome.Message is { Length: > 0 } ? " " + outcome.Message : string.Empty);
    }

    // ---- step three: the leftovers ----

    private void ShowLeftovers(InstalledApp app)
    {
        _leftoverRows.Children.Clear();
        _boxes.Clear();
        _leftoverCard.Visibility = Visibility.Visible;

        if (_leftovers.Count == 0)
        {
            _leftoverStatus.Text =
                "Nothing was found. Either the uninstaller cleaned up after itself, or what it left " +
                "is somewhere Islet will not go looking.";
            UpdatePlan();
            return;
        }

        var removable = _leftovers.Count(l => l.CanRemove);

        _leftoverStatus.Text = string.Create(CultureInfo.CurrentCulture,
                $"{_leftovers.Count} thing(s) look like they belonged to {app.Name}; Islet will remove {removable} of them. ")
            + "Nothing is ticked. Read the reason on each row before you tick it \u2014 some of them are "
            + "nothing more than a name that matches.";

        foreach (var leftover in _leftovers.OrderBy(l => l.Evidence).ThenByDescending(l => l.SizeBytes))
        {
            _leftoverRows.Children.Add(LeftoverRow(leftover));
        }

        UpdatePlan();
    }

    private StackPanel LeftoverRow(Leftover leftover)
    {
        var box = new CheckBox
        {
            // Not ticked. There is no code path in this file that ticks one.
            IsChecked = false,
            IsEnabled = leftover.CanRemove,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 12, 0),
        };
        box.Checked += (_, _) => UpdatePlan();
        box.Unchecked += (_, _) => UpdatePlan();

        _boxes[leftover.Key] = box;

        var title = new TextBlock
        {
            Text = Headline(leftover),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var size = new TextBlock
        {
            Text = leftover.SizeBytes >= 0 ? FolderSize.Describe(leftover.SizeBytes) : "\u2014",
            Style = Find("Hint"),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 86,
            TextAlignment = TextAlignment.Right,
        };

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(box, 0);
        Grid.SetColumn(title, 1);
        Grid.SetColumn(size, 2);
        top.Children.Add(box);
        top.Children.Add(title);
        top.Children.Add(size);

        var row = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
        row.Children.Add(top);

        // The full path, never shortened, selectable so it can be copied into a
        // console or a file manager and checked before anything is ticked.
        row.Children.Add(new TextBox
        {
            Text = leftover.Target,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent,
            Margin = new Thickness(24, 2, 0, 0),
            Padding = new Thickness(0),
            TextWrapping = TextWrapping.Wrap,
        });

        var why = Hint($"{EvidenceLabel(leftover.Evidence)} \u2014 {leftover.Why}"
                       + (leftover.Contents is { Length: > 0 } ? $" ({leftover.Contents})" : string.Empty));
        why.Margin = new Thickness(24, 2, 0, 0);
        row.Children.Add(why);

        if (leftover.RefusedReason is { Length: > 0 })
        {
            var refusal = Hint("Islet will not remove this: " + leftover.RefusedReason);
            refusal.Margin = new Thickness(24, 2, 0, 0);
            row.Children.Add(refusal);
        }

        if (leftover.NeedsElevation && leftover.ManualCommand is { Length: > 0 })
        {
            var manual = Hint("Needs administrator rights, which Islet does not take. Run this yourself: "
                              + leftover.ManualCommand);
            manual.Margin = new Thickness(24, 2, 0, 0);
            row.Children.Add(manual);
        }

        return row;
    }

    private static string Headline(Leftover leftover) => leftover.Kind switch
    {
        LeftoverKind.Folder => "Folder",
        LeftoverKind.RegistryKey => "Registry key",
        LeftoverKind.RegistryValue => "Startup entry in the registry",
        LeftoverKind.StartupShortcut => "Shortcut in your Startup folder",
        LeftoverKind.ScheduledTask => "Scheduled task",
        LeftoverKind.Service => "Windows service",
        _ => "Something",
    };

    private static string EvidenceLabel(LeftoverEvidence evidence) => evidence switch
    {
        LeftoverEvidence.RecordedPath => "Recorded path",
        LeftoverEvidence.PublisherAndName => "Publisher and name",
        LeftoverEvidence.NameOnly => "Name only \u2014 a guess",
        _ => "Unknown",
    };

    private List<Leftover> Ticked() =>
        [.. _leftovers.Where(l => _boxes.TryGetValue(l.Key, out var box) && box.IsChecked == true)];

    private void UpdatePlan()
    {
        var chosen = Ticked();

        if (chosen.Count == 0)
        {
            _removeButton.IsEnabled = false;
            _removeButton.Content = "Nothing is ticked";
            _removeButton.Style = Find("GhostButton");
            return;
        }

        var bytes = chosen.Where(c => c.SizeBytes > 0).Sum(c => c.SizeBytes);
        var files = chosen.Count(c => c.Kind is LeftoverKind.Folder or LeftoverKind.StartupShortcut);
        var rest = chosen.Count - files;

        var face = new System.Text.StringBuilder("Remove ");
        face.Append(CultureInfo.CurrentCulture, $"{chosen.Count} thing(s)");
        if (bytes > 0) face.Append(CultureInfo.CurrentCulture, $" \u2014 {FolderSize.Describe(bytes)}");
        if (files > 0) face.Append(" to the Recycle Bin");
        if (rest > 0) face.Append(files > 0 ? ", the rest exported first" : ", exported first");

        _removeButton.IsEnabled = !_busy;
        _removeButton.Style = Find("PrimaryButton");
        _removeButton.Content = face.ToString();
    }

    private void StartRemoval()
    {
        if (_busy) return;

        var chosen = Ticked();
        if (chosen.Count == 0) return;

        Begin();

        _removeButton.IsEnabled = false;
        _removeButton.Content = "Working\u2026";

        _backupFolder = LeftoverRemover.BackupFolderFor(_selected?.Name ?? "app", DateTime.Now);
        var folder = _backupFolder;
        var token = _work!.Token;

        Task.Run(() =>
        {
            try
            {
                var outcomes = LeftoverRemover.Remove(chosen, _gate, folder, token);
                Dispatcher.BeginInvoke(() => ShowResults(outcomes));
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(End);
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: removing leftovers failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    End();
                    Say("Something went wrong while removing. The log has the detail.");
                });
            }
        }, token);
    }

    private void ShowResults(IReadOnlyList<RemovalOutcome> outcomes)
    {
        End();

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT WAS ACTUALLY REMOVED", Style = Find("Heading") });

        long recycled = 0;
        var removed = 0;
        var left = 0;
        var exported = false;

        foreach (var outcome in outcomes)
        {
            if (outcome.Removed)
            {
                removed++;
                if (outcome.Item.SizeBytes > 0) recycled += outcome.Item.SizeBytes;
            }
            else
            {
                left++;
            }

            if (outcome.BackupPath is { Length: > 0 } backup && backup != "the Recycle Bin") exported = true;

            panel.Children.Add(new TextBlock
            {
                Text = outcome.Removed
                    ? $"\u2713  {outcome.Item.Target}"
                    : $"\u2014  {outcome.Item.Target} \u2014 {outcome.Problem ?? "not removed"}",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        var summary = new System.Text.StringBuilder();
        summary.Append(CultureInfo.CurrentCulture, $"{removed} removed, {left} left alone.");

        if (recycled > 0)
        {
            // The same sentence the cleanup page insists on. Bytes in the Recycle
            // Bin are still bytes on the disk — and are also the way back if any
            // of this was a mistake.
            summary.Append(CultureInfo.CurrentCulture,
                $" {FolderSize.Describe(recycled)} went to the Recycle Bin, which is still on the disk until you empty it, and is where to look if any of this was wrong.");
        }

        panel.Children.Add(Hint(summary.ToString()));

        if (exported && _backupFolder is { Length: > 0 })
        {
            panel.Children.Add(Hint("Registry keys and task definitions were written out before they went. They are in:"));
            panel.Children.Add(new TextBox
            {
                Text = _backupFolder,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                Padding = new Thickness(8, 4, 8, 4),
            });
            panel.Children.Add(Hint(
                "Double-click a .reg file to put the key back. A task goes back with " +
                "schtasks /create /tn <name> /xml <file>."));
        }

        _results.Children.Add(new Border { Style = Find("Card"), Child = panel });

        // The rows are stale the moment something has gone from them, so every
        // tick is cleared. Leaving a ticked box against something already removed
        // invites a second removal of nothing.
        foreach (var box in _boxes.Values) box.IsChecked = false;
        UpdatePlan();

        _leftoverStatus.Text =
            "Those rows are from before. Look at what is installed again for a current list.";
    }

    // ---- plumbing ----

    private void Begin()
    {
        _busy = true;
        _work?.Cancel();
        _work?.Dispose();
        _work = new CancellationTokenSource();
        _scanButton.IsEnabled = false;
    }

    private void End()
    {
        _busy = false;
        _scanButton.IsEnabled = true;
    }

    private void Say(string line)
    {
        _console.Children.Add(new TextBlock
        {
            Text = line,
            Style = Find("Hint"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        });
    }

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
