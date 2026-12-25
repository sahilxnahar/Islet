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

namespace Islet.Modules.Upkeep;

/// <summary>One app that could be installed, as the page shows it.</summary>
internal sealed record Offer(string Id, string Name, string Version, bool IsHere)
{
    /// <summary>winget cut the id short to fit its column, so nothing can be done with it.</summary>
    internal bool IdIsTruncated => Id.EndsWith('\u2026');

    internal bool CanInstall => !IsHere && !IdIsTruncated;
}

/// <summary>
/// Getting apps: look one up, tick it, install it. And the same for a whole list,
/// which is what somebody with a new computer actually wants.
///
/// The gap is the same one <see cref="UpdatesView"/> fills. winget can install
/// nearly anything with one command, if you know the command and the exact id.
///
/// Islet downloads nothing here. winget does, from the address the publisher gave
/// it, and checks the file against the hash in its own catalogue before running it.
/// </summary>
internal sealed class InstallView : UserControl, IRetainsWork, IDisposable
{
    private readonly StackPanel _rows = new();
    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Offer> _offers = [];

    private readonly TextBox _words;
    private readonly Button _searchButton;
    private readonly Button _installButton;
    private readonly Button _saveButton;
    private readonly Button _openButton;
    private readonly TextBlock _status;
    private readonly TextBlock _listStatus;
    private readonly TextBox _console;
    private readonly Border _consoleCard;
    private readonly DispatcherTimer _consentWatch;

    /// <summary>What winget says is installed. Asked for once, then again after installing something.</summary>
    private HashSet<string>? _here;

    private CancellationTokenSource? _work;
    private bool _busy;
    private string _runningLabel = string.Empty;

    internal InstallView()
    {
        var available = WingetRunner.IsAvailable;

        _words = new TextBox { MinWidth = 260, IsEnabled = available, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 4, 8, 4) };
        AutomationProperties.SetName(_words, "Name of an app to look for");
        _words.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            StartSearch();
        };

        _searchButton = Button("Search", "PrimaryButton", StartSearch);
        _searchButton.Margin = new Thickness(10, 0, 0, 0);
        _searchButton.IsEnabled = available;

        _installButton = Button("Nothing is selected", "GhostButton", StartInstalls);
        _installButton.IsEnabled = false;
        _installButton.Margin = new Thickness(0, 12, 0, 0);

        _saveButton = Button("Save a list of my apps\u2026", null, SaveList);
        _saveButton.IsEnabled = available;

        _openButton = Button("Open a list\u2026", null, OpenList);
        _openButton.IsEnabled = available;
        _openButton.Margin = new Thickness(10, 0, 0, 0);

        _status = Said();
        _listStatus = Said();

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
        };
        AutomationProperties.SetName(_console, "What winget is saying");
        _console.SetResourceReference(ForegroundProperty, "InkSoft");
        _console.SetResourceReference(BackgroundProperty, "Sunken");

        _consoleCard = Card("WHAT WINGET IS SAYING", _console);
        _consoleCard.Visibility = Visibility.Collapsed;

        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        root.Children.Add(SearchCard(available));
        root.Children.Add(Card("WHAT WAS FOUND", _rows, _installButton,
            Hint("Installing an app accepts its publisher's licence. Some installers ask Windows for " +
                 "permission first.")));
        root.Children.Add(_consoleCard);
        root.Children.Add(ListCard());

        _rows.Children.Add(Hint("Nothing has been looked for yet."));

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = root,
        };

        // As in UpdatesView: an installer's own permission prompt is on the secure
        // desktop, and winget simply waits for it.
        _consentWatch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
        _consentWatch.Tick += (_, _) => NoteConsentPrompt();
    }

    public bool IsHoldingWork => _busy;

    /// <summary>Stops watching. An install that has begun is left to finish; see <see cref="UpdatesView"/>.</summary>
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

    private Border SearchCard(bool available)
    {
        if (!available)
        {
            return Card("GET APPS", Hint(
                "winget is not on this machine, so there is nothing for this page to drive. " +
                "It ships with Windows 11 as part of App Installer; installing that from " +
                "the Microsoft Store is all this needs."));
        }

        var line = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_searchButton, Dock.Right);
        line.Children.Add(_searchButton);
        line.Children.Add(_words);

        return Card("GET APPS",
            Hint("Look for an app by name and install it from the publisher, without visiting a " +
                 "website. Windows' own package manager, winget, does the looking, the " +
                 "downloading and the checking; Islet makes no connection of its own."),
            line,
            _status);
    }

    private Border ListCard()
    {
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(_saveButton);
        buttons.Children.Add(_openButton);

        return Card("MOVING TO ANOTHER PC",
            Hint("Save a list of the apps on this PC, open it on the new one, and tick the ones you " +
                 "want there. The list holds names of apps and nothing else: no settings, no " +
                 "files, no passwords. Apps that winget does not know are not in it."),
            buttons,
            _listStatus);
    }

    // ---- looking ----

    private void StartSearch()
    {
        var words = _words.Text.Trim();
        if (_busy) return;

        if (words.Length == 0)
        {
            _status.Text = "Type the name of an app first.";
            return;
        }

        Begin("Asking winget. The first search takes a few seconds.");

        Work(token =>
        {
            var (found, unreadable) = WingetRunner.Search(words, token);
            var here = Here(token);
            here.UnionWith(WingetRunner.InstalledLike(words, token));
            var offers = Offers(found, here);
            var unsure = _here is null;

            return () =>
            {
                Show(offers);

                _status.Text = Counted(offers.Count, words) + (unreadable > 0
                    ? $" {Many(unreadable, "line")} of winget's answer could not be read, and nothing is offered from there."
                    : string.Empty) + (unsure ? NotKnown : string.Empty);
            };
        });
    }

    /// <summary>What winget found, marked with what is already on this PC. Pure, for the checks.</summary>
    internal static List<Offer> Offers(IEnumerable<WingetInstalled> found, IReadOnlySet<string> here) =>
        [.. found.DistinctBy(f => f.Id, StringComparer.OrdinalIgnoreCase)
                 .Select(f => new Offer(f.Id, f.Name, f.Version, here.Contains(f.Id)))];

    internal static string Counted(int count, string words) => count switch
    {
        0 => $"winget knows no app called \u201C{words}\u201D. Try one word of its name.",
        >= WingetRunner.SearchLimit => $"The first {count} answers. Another word would narrow it down.",
        _ => $"{Many(count, "app")} found.",
    };

    private static string Many(int count, string what) =>
        count.ToString(CultureInfo.CurrentCulture) + " " + what + (count == 1 ? "" : "s");

    /// <summary>What is on this PC. Not remembered when winget could not say, so that it is asked again.</summary>
    private HashSet<string> Here(CancellationToken token)
    {
        _here ??= WingetRunner.InstalledPackages(token);
        return _here ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private const string NotKnown = " winget could not say which of them are on this PC already.";

    private void Show(List<Offer> offers)
    {
        _rows.Children.Clear();
        _boxes.Clear();
        _offers.Clear();
        _offers.AddRange(offers);

        if (offers.Count == 0) _rows.Children.Add(Hint("Nothing to show."));
        foreach (var offer in offers) _rows.Children.Add(RowFor(offer));

        UpdateButton();
    }

    private StackPanel RowFor(Offer offer)
    {
        var name = new TextBlock { Text = offer.Name, TextWrapping = TextWrapping.Wrap };

        var box = new CheckBox { Content = name, IsEnabled = offer.CanInstall };
        AutomationProperties.SetName(box, offer.IsHere ? $"{offer.Name}, already on this PC" : offer.Name);
        box.Checked += (_, _) => UpdateButton();
        box.Unchecked += (_, _) => UpdateButton();

        var notes = new List<string> { offer.Id };
        if (offer.Version.Length > 0) notes.Add(offer.Version);
        if (offer.IsHere) notes.Add("already on this PC");
        if (offer.IdIsTruncated) notes.Add("winget cut this id short, so it cannot be installed from here");

        var detail = Hint(string.Join("  \u00B7  ", notes));
        detail.Margin = new Thickness(28, 2, 0, 0);

        var row = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
        row.Children.Add(box);
        row.Children.Add(detail);

        if (offer.CanInstall) _boxes[offer.Id] = box;
        return row;
    }

    private List<Offer> Selected() =>
        [.. _offers.Where(o => _boxes.TryGetValue(o.Id, out var box) && box.IsChecked == true)];

    private void UpdateButton()
    {
        var chosen = Selected();

        _installButton.IsEnabled = chosen.Count > 0 && !_busy;
        _installButton.Style = Find(chosen.Count > 0 ? "PrimaryButton" : "GhostButton");
        _installButton.Content = chosen.Count switch
        {
            0 => "Nothing is selected",
            1 => $"Install {chosen[0].Name}",
            _ => $"Install {chosen.Count} apps",
        };
    }

    // ---- installing ----

    private void StartInstalls()
    {
        var chosen = Selected();
        if (_busy || chosen.Count == 0) return;

        Begin("Starting.");
        _installButton.Content = "Working\u2026";
        _console.Clear();
        _consoleCard.Visibility = Visibility.Visible;
        _consentWatch.Start();

        Work(token =>
        {
            var done = 0;
            var already = 0;
            var failed = new List<string>();
            var arrived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var offer in chosen)
            {
                if (token.IsCancellationRequested) break;

                // An opened list can name an app that is here and that winget only
                // recognises when it is asked. Installing over it would be an upgrade
                // nobody asked for.
                if (WingetRunner.IsInstalled(offer.Id, token))
                {
                    already++;
                    arrived.Add(offer.Id);
                    continue;
                }

                _runningLabel = offer.Name;
                Dispatcher.BeginInvoke(() =>
                {
                    _status.Text = $"Installing {offer.Name}. If Windows asks for permission, it is waiting for you.";
                    Append($"$ winget install --id {offer.Id} --exact");
                });

                var run = WingetRunner.Install(offer.Id, line => Dispatcher.BeginInvoke(() => Append(line)), token);

                if (run.Succeeded) { done++; arrived.Add(offer.Id); }
                else failed.Add(offer.Name);

                Dispatcher.BeginInvoke(() => Append(run.Succeeded
                    ? $"\u2014 {offer.Name}: done."
                    : $"\u2014 {offer.Name}: winget exited {run.ExitCode}."));
            }

            // What is installed has changed, so it is asked again and the rows that
            // are finished stop offering themselves.
            _here = null;
            var here = Here(token);
            here.UnionWith(arrived);

            return () =>
            {
                Show([.. _offers.Select(o => o with { IsHere = o.IsHere || here.Contains(o.Id) })]);
                _status.Text = Finished(done, already, failed);
            };
        });
    }

    internal static string Finished(int done, int already, List<string> failed) =>
        $"{Many(done, "app")} installed." +
        (already > 0 ? $" {Many(already, "app")} {(already == 1 ? "was" : "were")} on this PC already." : string.Empty) +
        (failed.Count > 0 ? $" Not installed: {string.Join(", ", failed)}. winget's own words are below." : string.Empty);

    private void NoteConsentPrompt()
    {
        if (!_busy || !WingetRunner.IsConsentPromptShowing()) return;

        _status.Text = $"Windows is asking you for permission to install {_runningLabel}. " +
                       "It is on the secure desktop, in front of everything.";
    }

    // ---- a list for another PC ----

    private void SaveList()
    {
        if (_busy) return;

        var dialog = new SaveFileDialog
        {
            Title = "Save a list of my apps",
            FileName = "My apps.json",
            Filter = "A list of apps|*.json",
            AddExtension = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        var path = dialog.FileName;
        Begin(null);
        _listStatus.Text = "Asking winget what is installed\u2026";

        Work(token =>
        {
            string said;

            try
            {
                var json = WingetRunner.WholeList((done, of) => Dispatcher.BeginInvoke(() =>
                {
                    if (_busy) _listStatus.Text = $"Looking up the apps winget did not recognise: {done} of {of}\u2026";
                }), token);

                if (AppList.Read(json) is { Ids.Count: > 0 } list)
                {
                    // Beside it first, so that a list somebody had is not half replaced.
                    var draft = path + ".new";
                    File.WriteAllText(draft, json);
                    File.Move(draft, path, overwrite: true);
                    said = $"{Many(list.Ids.Count, "app")} saved in {Path.GetFileName(path)}.";
                }
                else
                {
                    said = "winget could not make the list. Nothing was saved.";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"upkeep: the list of apps was not saved ({ex.GetType().Name})");
                said = "The list could not be saved there.";
            }

            return () => _listStatus.Text = said;
        });
    }

    private void OpenList()
    {
        if (_busy) return;

        var dialog = new OpenFileDialog { Title = "Open a list of apps", Filter = "A list of apps|*.json|Every file|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        var path = dialog.FileName;
        Begin(null);
        _listStatus.Text = "Comparing the list with this PC\u2026";

        Work(token =>
        {
            AppListFile? list = null;
            try
            {
                // Sixty apps are eight kilobytes. A megabyte is some other file.
                if (new FileInfo(path).Length < 1024 * 1024) list = AppList.Read(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"upkeep: a list of apps could not be opened ({ex.GetType().Name})");
            }

            if (list is null) return () => _listStatus.Text = "That file is not a list of apps.";

            var here = WingetRunner.InstalledOf(
                list.Ids,
                Here(token),
                id => WingetRunner.IsInstalled(id, token),
                (at, of) => Dispatcher.BeginInvoke(() => { if (_busy) _listStatus.Text = $"Looking for the apps on this PC: {at} of {of}\u2026"; }),
                token);
            var offers = list.Ids.Select(id => new Offer(id, id, "", here.Contains(id))).OrderBy(o => o.IsHere).ToList();

            return () =>
            {
                Show(offers);

                var missing = offers.Count(o => !o.IsHere);
                _listStatus.Text = (missing == 0
                    ? $"All {offers.Count} apps in the list are already on this PC."
                    : $"{Many(missing, "app")} in the list {(missing == 1 ? "is" : "are")} not on this PC. " +
                      "They are above, and none is ticked for you.") +
                    (list.Refused > 0 ? $" {Many(list.Refused, "line")} of it could not be used." : "");
                _status.Text = "Showing the list you opened.";
            };
        });
    }

    // ---- one thing at a time ----

    private void Begin(string? status)
    {
        _busy = true;
        if (status is not null) _status.Text = status;

        _searchButton.IsEnabled = _installButton.IsEnabled = _saveButton.IsEnabled = _openButton.IsEnabled = false;
    }

    /// <summary>
    /// Runs something in the background and then what it returned on this thread.
    /// Whatever happens, the buttons come back.
    /// </summary>
    private void Work(Func<CancellationToken, Action> work)
    {
        _work?.Dispose();
        _work = new CancellationTokenSource();
        var token = _work.Token;

        Task.Run(() =>
        {
            Action finish;
            try
            {
                finish = work(token);
            }
#pragma warning disable CA1031 // A module may not take the host down with it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Log.Write($"upkeep: getting apps failed: {ex.Message}");
                finish = () => _status.Text = "Something went wrong. The log has the detail.";
            }

            Dispatcher.BeginInvoke(() =>
            {
                _busy = false;
                _consentWatch.Stop();
                _searchButton.IsEnabled = _saveButton.IsEnabled = _openButton.IsEnabled = true;
                finish();
                UpdateButton();
            });
        }, CancellationToken.None);
    }

    private void Append(string line)
    {
        _console.AppendText(line);
        _console.AppendText(Environment.NewLine);
        _console.ScrollToEnd();
    }

    // ---- small builders ----

    private static Button Button(string text, string? style, Action click)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left };
        if (style is not null) button.Style = Find(style);
        button.Click += (_, _) => click();
        return button;
    }

    private static Border Card(string heading, params UIElement[] children)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, Style = Find("Heading") });
        foreach (var child in children) panel.Children.Add(child);
        return new Border { Style = Find("Card"), Child = panel };
    }

    /// <summary>A line that changes, and that a screen reader reads out when it does.</summary>
    private static TextBlock Said()
    {
        var text = Hint("");
        text.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        return text;
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Find("Hint"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static Style? Find(string key) => Application.Current?.TryFindResource(key) as Style;
}
