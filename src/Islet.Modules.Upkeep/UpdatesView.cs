// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Upkeep;

/// <summary>
/// A face for <c>winget upgrade</c>.
///
/// winget already knows what is out of date on this machine and will update any of
/// it with one command. What it does not have is a list you can look down and tick,
/// so updating six things means typing six commands and watching six walls of text
/// go past. That is the whole gap this page fills.
///
/// Two things it is careful about:
///
///   * The versions come out of a text table, which is the only place winget 1.30
///     will put them. Each row's id is then confirmed against <c>winget dscv3
///     package --get</c>, which answers in JSON — so a row that the table parser
///     got wrong is shown as unconfirmed rather than acted on.
///   * An upgrade is not finished when it looks finished. Several installers raise
///     their own permission prompt, and while one is up winget is simply waiting.
///     The page says so, and does not call anything done until winget has exited.
/// </summary>
internal sealed class UpdatesView : UserControl, IRetainsWork, IDisposable
{
    private readonly StackPanel _rows = new();
    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WingetUpgrade> _upgrades = [];

    private readonly Button _checkButton;
    private readonly Button _updateButton;
    private readonly TextBlock _status;
    private readonly TextBox _console;
    private readonly Border _consoleCard;
    private readonly DispatcherTimer _consentWatch;

    private CancellationTokenSource? _work;
    private bool _busy;
    private string _runningLabel = string.Empty;

    internal UpdatesView()
    {
        _checkButton = new Button
        {
            Content = "Check for updates",
            Style = Find("PrimaryButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _checkButton.Click += (_, _) => StartCheck();

        _updateButton = new Button
        {
            Content = "Nothing is selected",
            Style = Find("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = false,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _updateButton.Click += (_, _) => StartUpdates();

        _status = new TextBlock { Style = Find("Hint"), Margin = new Thickness(0, 12, 0, 0) };

        _console = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Courier New"),
            FontSize = TypeScale.Caption,
            MinHeight = 150,
            MaxHeight = 300,
            BorderThickness = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent,
        };

        // Colours come from the theme, and they change under the window at runtime,
        // so these are dynamic rather than set once.
        _console.SetResourceReference(ForegroundProperty, "InkSoft");
        _console.SetResourceReference(BackgroundProperty, "Sunken");

        var consolePanel = new StackPanel();
        consolePanel.Children.Add(new TextBlock { Text = "WHAT WINGET IS SAYING", Style = Find("Heading") });
        consolePanel.Children.Add(_console);
        _consoleCard = new Border
        {
            Style = Find("Card"),
            Child = consolePanel,
            Visibility = Visibility.Collapsed,
        };

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(Intro());
        root.Children.Add(CheckCard());
        root.Children.Add(new Border { Style = Find("Card"), Child = Listing() });
        root.Children.Add(_consoleCard);

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        // While an upgrade is running, Windows may be showing a consent prompt on the
        // secure desktop — where this process cannot see anything and the person is
        // looking at a dialog with no explanation of what asked for it.
        _consentWatch = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(600),
        };
        _consentWatch.Tick += (_, _) => NoteConsentPrompt();

        // Deliberately no Unloaded handler: see the note in CleanupView. Switching
        // pages while an upgrade runs must not stop watching it.
    }

    public bool IsHoldingWork => _busy;

    /// <summary>
    /// Stops watching. It does not stop an upgrade that is already running —
    /// killing winget part-way through an install is how a package ends up in
    /// pieces — it only ends our interest in the outcome.
    /// </summary>
    public void Dispose()
    {
        _consentWatch.Stop();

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
        panel.Children.Add(new TextBlock { Text = "APP UPDATES", Style = Find("Heading") });

        if (WingetRunner.IsAvailable)
        {
            panel.Children.Add(Hint(
                "This is Windows' own package manager, winget, with a list in front of it. " +
                "Islet makes no network connections of its own: every check and every " +
                "download below is winget's, from winget's own sources."));
            panel.Children.Add(Hint(
                "Some installers ask for administrator rights of their own. Islet does not " +
                "have them and does not ask for them — that prompt is between you and " +
                "Windows, and nothing here is reported as finished while one is waiting."));
        }
        else
        {
            panel.Children.Add(Hint(
                "winget is not on this machine, so there is nothing for this page to drive. " +
                "It ships with Windows 11 as part of App Installer; installing that from " +
                "the Microsoft Store is all this needs."));
        }

        return new Border { Style = Find("Card"), Child = panel };
    }

    private Border CheckCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "STEP ONE", Style = Find("Heading") });

        _checkButton.IsEnabled = WingetRunner.IsAvailable;
        panel.Children.Add(_checkButton);
        panel.Children.Add(_status);

        return new Border { Style = Find("Card"), Child = panel };
    }

    private StackPanel Listing()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "WHAT IS OUT OF DATE", Style = Find("Heading") });
        panel.Children.Add(_rows);
        panel.Children.Add(_updateButton);
        return panel;
    }

    // ---- checking ----

    private void StartCheck()
    {
        if (_busy) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        _rows.Children.Clear();
        _boxes.Clear();
        _upgrades.Clear();
        _checkButton.IsEnabled = false;
        _checkButton.Content = "Asking winget…";
        _updateButton.IsEnabled = false;
        _updateButton.Content = "Nothing is selected";
        _status.Text = "Running winget upgrade. It talks to its sources, so this takes a few seconds.";

        Task.Run(() =>
        {
            try
            {
                var list = WingetRunner.ListUpgrades(token);

                // Confirm each id against the JSON resource before the row is shown.
                // It is a handful of extra processes, and it is the difference
                // between showing what winget said and showing what we parsed.
                var confirmations = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var upgrade in list.Upgrades)
                {
                    if (token.IsCancellationRequested) break;
                    if (upgrade.IdIsTruncated) continue;

                    var (exists, _) = WingetRunner.Confirm(upgrade.Id, upgrade.Source, token);
                    confirmations[upgrade.Id] = exists;
                }

                Dispatcher.BeginInvoke(() => ShowUpgrades(list, confirmations));
            }
            catch (OperationCanceledException)
            {
                Dispatcher.BeginInvoke(() => { _busy = false; _checkButton.IsEnabled = true; });
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: winget check failed: {ex.Message}");
                Dispatcher.BeginInvoke(() =>
                {
                    _busy = false;
                    _checkButton.IsEnabled = true;
                    _checkButton.Content = "Check again";
                    _status.Text = "winget could not be run. The log has the detail.";
                });
            }
        }, token);
    }

    private void ShowUpgrades(WingetUpgradeList list, Dictionary<string, bool> confirmations)
    {
        _busy = false;
        _checkButton.IsEnabled = true;
        _checkButton.Content = "Check again";

        _upgrades.AddRange(list.Upgrades);

        if (list.Upgrades.Count == 0)
        {
            _rows.Children.Add(Hint("Everything winget knows about is up to date."));
            _status.Text = list.UnreadableRows > 0
                ? $"winget printed {list.UnreadableRows} line(s) this could not read. Nothing is offered from them."
                : "Nothing to do.";
            return;
        }

        foreach (var upgrade in list.Upgrades)
        {
            confirmations.TryGetValue(upgrade.Id, out var confirmed);
            _rows.Children.Add(RowFor(upgrade, confirmed));
        }

        var unconfirmed = list.Upgrades.Count(u => !u.IdIsTruncated && !confirmations.GetValueOrDefault(u.Id));

        _status.Text = $"{list.Upgrades.Count} update(s) available." +
            (list.UnreadableRows > 0
                ? $" {list.UnreadableRows} line(s) of winget's output could not be read and are not shown."
                : string.Empty) +
            (unconfirmed > 0
                ? $" {unconfirmed} could not be confirmed against winget's own package data."
                : string.Empty);

        UpdateButton();
    }

    private StackPanel RowFor(WingetUpgrade upgrade, bool confirmed)
    {
        // An id winget cut short to fit its column cannot be passed to --id: it would
        // match nothing, or something else. The row is shown, because hiding a
        // pending update is worse, and it is not tickable.
        var usable = !upgrade.IdIsTruncated;

        var box = new CheckBox
        {
            IsChecked = false,
            IsEnabled = usable,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        box.Checked += (_, _) => UpdateButton();
        box.Unchecked += (_, _) => UpdateButton();

        var name = new TextBlock
        {
            Text = upgrade.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };

        var versions = new TextBlock
        {
            Text = upgrade.VersionIsUnknown
                ? $"? → {upgrade.AvailableVersion}"
                : $"{upgrade.CurrentVersion} → {upgrade.AvailableVersion}",
            Style = Find("Hint"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            MinWidth = 150,
        };

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(box, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(versions, 2);
        top.Children.Add(box);
        top.Children.Add(name);
        top.Children.Add(versions);

        var notes = new List<string> { upgrade.Id };

        if (upgrade.IdIsTruncated)
        {
            notes.Add("winget cut this id short to fit its column, so it cannot be used to " +
                      "target the package. Run winget upgrade yourself for this one.");
        }
        else if (!confirmed)
        {
            notes.Add("winget's own package data did not confirm this id. It is shown as " +
                      "read and can still be tried.");
        }

        if (upgrade.VersionIsUnknown)
        {
            notes.Add("winget cannot tell what version is installed.");
        }

        if (upgrade.RequiresExplicitTargeting)
        {
            notes.Add("winget lists this as needing to be targeted on its own.");
        }

        var detail = Hint(string.Join("  ·  ", notes));
        detail.Margin = new Thickness(24, 2, 0, 0);

        var row = new StackPanel { Margin = new Thickness(0, 8, 0, 8), Tag = upgrade.Id };
        row.Children.Add(top);
        row.Children.Add(detail);

        if (usable) _boxes[upgrade.Id] = box;

        return row;
    }

    private List<WingetUpgrade> Selected() =>
        [.. _upgrades.Where(u => _boxes.TryGetValue(u.Id, out var box) && box.IsChecked == true)];

    private void UpdateButton()
    {
        var chosen = Selected();

        if (chosen.Count == 0)
        {
            _updateButton.IsEnabled = false;
            _updateButton.Style = Find("GhostButton");
            _updateButton.Content = "Nothing is selected";
            return;
        }

        _updateButton.IsEnabled = !_busy;
        _updateButton.Style = Find("PrimaryButton");
        _updateButton.Content = chosen.Count == 1
            ? $"Update {chosen[0].Name}"
            : $"Update {chosen.Count} apps";
    }

    // ---- updating ----

    private void StartUpdates()
    {
        if (_busy) return;

        var chosen = Selected();
        if (chosen.Count == 0) return;

        _busy = true;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        _updateButton.IsEnabled = false;
        _updateButton.Content = "Working…";
        _checkButton.IsEnabled = false;
        _console.Clear();
        _consoleCard.Visibility = Visibility.Visible;
        _consentWatch.Start();

        Task.Run(() =>
        {
            var done = 0;
            var failed = 0;

            foreach (var upgrade in chosen)
            {
                if (token.IsCancellationRequested) break;

                _runningLabel = upgrade.Name;

                Dispatcher.BeginInvoke(() =>
                {
                    _status.Text = $"Updating {upgrade.Name}. If Windows asks for permission, it is waiting for you.";
                    Append($"$ winget upgrade --id {upgrade.Id} --exact");
                });

                var run = WingetRunner.Upgrade(
                    upgrade.Id,
                    line => Dispatcher.BeginInvoke(() => Append(line)),
                    token);

                // Only now. winget has exited, which means its installer has
                // finished and any permission prompt has been answered one way or
                // the other.
                if (run.Succeeded) done++;
                else failed++;

                Dispatcher.BeginInvoke(() => Append(run.Succeeded
                    ? $"— {upgrade.Name}: done."
                    : $"— {upgrade.Name}: winget exited {run.ExitCode}."));
            }

            Dispatcher.BeginInvoke(() => FinishUpdates(done, failed));
        }, token);
    }

    private void NoteConsentPrompt()
    {
        if (!_busy) return;
        if (!WingetRunner.IsConsentPromptShowing()) return;

        _status.Text = $"Windows is asking you for permission to install {_runningLabel}. " +
                       "It is on the secure desktop, in front of everything.";
    }

    private void FinishUpdates(int done, int failed)
    {
        _busy = false;
        _consentWatch.Stop();
        _checkButton.IsEnabled = true;
        _updateButton.Content = "Nothing is selected";
        _updateButton.IsEnabled = false;
        _updateButton.Style = Find("GhostButton");

        foreach (var box in _boxes.Values) box.IsChecked = false;

        _status.Text = failed == 0
            ? $"{done} app(s) updated. Check again to see what is left."
            : $"{done} updated, {failed} did not. winget's own output is below.";
    }

    private void Append(string line)
    {
        if (line is null) return;

        _console.AppendText(line);
        _console.AppendText(Environment.NewLine);
        _console.ScrollToEnd();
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
