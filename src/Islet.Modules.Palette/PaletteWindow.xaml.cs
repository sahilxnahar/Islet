// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Palette.Answers;
using Islet.Modules.Palette.Plugins;
using Islet.Modules.Palette.Search;

namespace Islet.Modules.Palette;

/// <summary>
/// The palette itself: a search box and a list, over whatever you were doing.
///
/// Built once and then shown and hidden rather than created each time. Creating a
/// WPF window costs tens of milliseconds, which is exactly the delay that makes a
/// launcher feel slow, and it would also mean a new window handle every time —
/// so the shortcut's target would keep moving.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "A window is given back by closing it, and Closed is where these are.")]
public partial class PaletteWindow : Window
{
    /// <summary>
    /// Rows kept free for files while they are being looked for, so that a screenful of
    /// near misses among the commands does not leave them nowhere to go.
    /// </summary>
    private const int RoomForFiles = 4;

    private const string NothingFound = "Nothing matches that.";

    /// <summary>
    /// Longer than for files, because a program is started each time. Longer than the gap
    /// between two letters, shorter than a person takes to look up.
    /// </summary>
    private static readonly TimeSpan UsualPluginPause = TimeSpan.FromMilliseconds(250);

    private readonly PaletteSettings _settings;
    private readonly DispatcherTimer _closeAfterMessage;
    private readonly Func<PaletteHost?> _host;
    private readonly PortReadings _ports = new();

    private readonly AppList? _apps;
    private readonly AppIcons _icons = new();
    private readonly FileFinder? _files;
    private readonly ClipPictures _pictures = new();
    private readonly PluginSet? _plugins;
    private readonly TimeSpan _pluginPause;
    private LatestWorker? _pluginWorker;

    private List<PaletteCommand> _catalogue = [];

    /// <summary>
    /// What is on show. Only ever added to at the end until the next key, whatever turns
    /// up in the meantime, so that no row moves while somebody is about to choose it.
    /// </summary>
    private ObservableCollection<PaletteCommand> _rows = [];

    /// <summary>What the person was working in, which is where a clip goes back to.</summary>
    private IntPtr _windowInFront;

    /// <summary>Counts openings, for something slow that ends after the one it began in.</summary>
    private int _openings;

    /// <summary>Set while a command is waiting for its confirmation.</summary>
    private PaletteCommand? _awaitingConfirmation;

    /// <summary>When the question went up, so that a double click does not answer it.</summary>
    private long _askedAt;

    /// <summary>Set while what is on show is what somebody copied, and nothing else.</summary>
    private bool _showingClips;

    /// <summary>The plug-in that is being asked, or whose answer is on show, and nothing else.</summary>
    private AskedPlugin? _asked;

    /// <summary>
    /// Set until it has answered. What it said last stays on show, faded, and Enter does
    /// nothing: it would be about something that is no longer what was typed.
    /// </summary>
    private bool _asking;

    /// <summary>Counts what was asked, for an answer to something that has been typed over.</summary>
    private int _askings;

    /// <summary>What a command that stays open is at, until it is done or nobody waits for it.</summary>
    private object? _working;

    /// <summary>What to say when there are no rows.</summary>
    private string _nothing = NothingFound;

    /// <summary>Set while files are being looked for.</summary>
    private bool _looking;

    /// <summary>
    /// Set between Show() and the window really having focus, so the Deactivated
    /// that sometimes arrives during that handover does not close it again.
    /// </summary>
    private bool _opening;

    private bool _showingMessage;

    /// <summary>Set while a command that opens a window is on its way to doing so.</summary>
    private bool _handingOver;

    /// <summary>
    /// A closed WPF window can never be shown again, and one of the commands here
    /// switches the palette itself off.
    /// </summary>
    private bool _closed;

    public PaletteWindow(PaletteSettings settings, Func<PaletteHost?>? host = null)
        : this(settings, host, null, null)
    {
    }

    /// <param name="apps">The installed apps. Null finds none.</param>
    /// <param name="index">Opens the index of files, on the thread that will ask it. Null finds none.</param>
    /// <param name="plugins">Commands other people made. Null for none.</param>
    /// <param name="pause">How long typing has to stop before files are looked for, or a plug-in is asked.</param>
    internal PaletteWindow(
        PaletteSettings settings, Func<PaletteHost?>? host, AppList? apps, Func<IFileIndex>? index,
        PluginSet? plugins = null, TimeSpan? pause = null)
    {
        _plugins = plugins;
        _pluginPause = pause ?? UsualPluginPause;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _host = host ?? (() => null);
        _apps = apps;
        _files = index is null ? null : new FileFinder(index, pause);

        InitializeComponent();

        _closeAfterMessage = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _closeAfterMessage.Tick += (_, _) => HidePalette();

        Query.TextChanged += (_, _) => OnQueryChanged();
        Results.PreviewMouseLeftButtonUp += OnResultClicked;
        Deactivated += (_, _) =>
        {
            if (!_opening) HidePalette();
        };
        Results.SelectionChanged += (_, _) =>
        {
            // A question is about the row it was asked for, and leaving that is a no.
            if (_awaitingConfirmation is not null && !ReferenceEquals(Results.SelectedItem, _awaitingConfirmation)) _awaitingConfirmation = null;
            if (_awaitingConfirmation is null && !_showingMessage) ResetFooter();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _files?.Dispose();
            _icons.Dispose();
            _pictures.Dispose();
            _pluginWorker?.Dispose();
        };
    }

    public bool IsOpen => IsVisible;

    public void Toggle()
    {
        // Out of sight and waiting for something to open is not open, to whoever is looking.
        if (IsVisible && Opacity > 0) HidePalette();
        else ShowPalette();
    }

    public void ShowPalette()
    {
        _opening = true;

        // Asked before anything here is shown, because afterwards it is this window.
        Load(GetForegroundWindow());

        // Shown invisibly first so that the layout pass has run and the height is
        // known before it is placed — otherwise it appears in one spot and jumps.
        Opacity = 0;
        Show();
        UpdateLayout();
        PlaceOnTheScreenInUse();
        LeaveOutOfPictures(false);
        Opacity = 1;

        Activate();
        TakeForeground();
        Query.Focus();
        Keyboard.Focus(Query);

        // Clear the guard once this message has been dealt with, by which point
        // the activation handover is over.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _opening = false);
    }

    /// <summary>Everything about opening that does not need a screen.</summary>
    internal void Load(IntPtr windowInFront)
    {
        _showingMessage = false;
        _handingOver = false;
        _awaitingConfirmation = null;
        _closeAfterMessage.Stop();
        _openings++;
        _windowInFront = windowInFront;

        // Rebuilt every time: half of these commands are toggles whose wording
        // depends on how the machine is set right now, and what the modules offer
        // depends on what they are in the middle of.
        Answering.Refresh();
        _catalogue = Commands.Build();
        if (_host() is { } host) _catalogue.AddRange(host.Commands(windowInFront));
        if (_plugins is not null) _catalogue.AddRange(PluginRows.WaysIn(_plugins));

        Query.Text = string.Empty;
        ResetFooter();
        Filter();

        if (_settings.SearchApps) _apps?.Refresh(() => Dispatcher.BeginInvoke(DispatcherPriority.Background, OnAppsRead));
    }

    public void HidePalette()
    {
        _closeAfterMessage.Stop();
        _awaitingConfirmation = null;
        _showingMessage = false;
        if (IsVisible) Hide();

        ForgetWhatWasTyped();

        // Nothing kept for a window nobody can see. The next opening asks again.
        _catalogue = [];
        Results.ItemsSource = _rows = [];
        _ports.Forget();
        _files?.Dispose();
        _icons.Rest();
        _pictures.Dispose();

        // A question ends here, and the program with it. Something it was told to do does not.
        _pluginWorker?.Dispose();
        _pluginWorker = null;
        _working = null;
        NotAsking();
    }

    /// <summary>
    /// Out of the box, and out of what Ctrl+Z would bring back at the next opening. Part
    /// of something that was copied is as private as the whole of it.
    /// </summary>
    private void ForgetWhatWasTyped()
    {
        _forgetting = true;
        Query.Text = string.Empty;
        Query.IsUndoEnabled = false;
        Query.IsUndoEnabled = true;
        _forgetting = false;
    }

    /// <summary>Set while the box is being emptied for nobody to see, which needs no new list.</summary>
    private bool _forgetting;

    // ---- searching ----

    private void OnQueryChanged()
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Typing is an answer to the confirmation question, and the answer is no.
        if (_awaitingConfirmation is not null)
        {
            _awaitingConfirmation = null;
            ResetFooter();
        }

        // Nor does anybody who types on wait for what the last one is doing.
        if (_working is not null)
        {
            _working = null;
            _showingMessage = false;
            ResetFooter();
        }

        if (!_forgetting) Filter();
    }

    private void Filter()
    {
        var query = Query.Text.Trim();

        // Whatever was being looked for is for something nobody is typing any more.
        _files?.Drop();

        _nothing = NothingFound;
        _showingClips = false;
        if (Clips.IsAskedFor(query, out var clip) && _host() is { History: { } history } host)
        {
            NotAsking();
            ShowClips(host, history, clip);
            return;
        }

        if (_plugins?.IsAskedFor(query) is { } asked)
        {
            AskPlugin(asked);
            return;
        }

        NotAsking();

        var live = Commands.ForQuery(query, _settings.ConfirmRiskyCommands, _ports.Read);
        if (live.Count == 0 && _host() is { } answering) live = answering.Answers(query, _windowInFront);

        // "timer 5" is answered by what is also in the list, and it is not to be there twice.
        var others = live.Count == 0 ? _catalogue : [.. _catalogue.Where(command => live.TrueForAll(answer => answer.Id != command.Id))];
        var results = Ranking.Rank(live, others, query, _settings.RecencyOf, _settings.MaxResults, AppsFor(query));

        var wanted = _files is not null && _settings.SearchFiles && !Commands.IsAnswered(query, live) ? FileQuery.From(query) : null;
        var atOnce = wanted is null ? results.Count : Math.Min(results.Count, Math.Max(1, _settings.MaxResults - RoomForFiles));

        // The files on show that still fit stay where they are, rather than going and
        // coming back a tenth of a second later.
        var now = DateTime.UtcNow;
        var kept = _rows.Where(row => row.File is { } file && wanted?.Score(file, now) is not null).ToList();

        _rows = [.. results.Take(atOnce)];
        foreach (var row in kept) AddRow(row);

        Results.ItemsSource = _rows;
        Results.SelectedIndex = _rows.Count > 0 ? 0 : -1;
        Divider.Visibility = Visibility.Visible;
        _icons.Fetch(IconsShown());

        _looking = wanted is not null;
        ShowWhetherAnything();
        if (wanted is null) return;

        var rest = results.Skip(atOnce).ToList();
        _files!.Ask(wanted, _settings.MaxResults, answer => OnFilesFound(answer, rest, query));
    }

    /// <summary>What was copied, and only that: no command, app, file or sum among it.</summary>
    private void ShowClips(PaletteHost host, IPrivateHistory history, string wanted)
    {
        _showingClips = true;
        _looking = false;

        var on = host.IsOn(history);
        if (on) _nothing = history.Kept == 0 ? "Nothing copied yet." : "Nothing you copied matches that.";

        _rows = [.. on ? Clips.Rows(history, wanted, _settings.MaxResults, _windowInFront, _pictures.For) : [Clips.Off(host, history)]];
        Results.ItemsSource = _rows;
        Results.SelectedIndex = _rows.Count > 0 ? 0 : -1;
        Divider.Visibility = Visibility.Visible;
        _pictures.Fetch(_rows.Select(row => row.Picture).OfType<RowIcon>().ToList());

        ShowWhetherAnything();
    }

    /// <summary>What a plug-in has to say, and only that. It is told what comes after its keyword.</summary>
    private void AskPlugin(AskedPlugin asked)
    {
        _looking = false;
        if (_asked is null || _asked.Plugin != asked.Plugin || _asked.Keyword != asked.Keyword) Results.ItemsSource = _rows = [];

        (_asked, _asking) = (asked, true);
        _nothing = $"Asking the plug-in \"{asked.Plugin.Name}\"…";
        Results.Opacity = 0.5;
        Divider.Visibility = Visibility.Visible;
        ShowWhetherAnything();
        ResetFooter();

        var asking = ++_askings;
        _pluginWorker ??= new LatestWorker("Palette: plug-ins");
        _pluginWorker.Do(stale =>
        {
            var reply = _plugins!.Ask(asked, stale);
            if (!reply.Stopped) Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => OnPluginAnswered(asked, reply, asking));
        }, _pluginPause);
    }

    private void OnPluginAnswered(AskedPlugin asked, PluginReply reply, int asking)
    {
        if (_closed || asking != _askings || !_asking) return;

        _asking = false;
        Results.Opacity = 1;
        _nothing = $"The plug-in \"{asked.Plugin.Name}\" has nothing for that.";
        _rows = [.. PluginRows.For(_plugins!, asked, reply, () => _host()?.OpenPage(PaletteModule.PageTitle)).Take(_settings.MaxResults)];
        Results.ItemsSource = _rows;
        Results.SelectedIndex = _rows.Count > 0 ? 0 : -1;
        ShowWhetherAnything();
        if (!_showingMessage) ResetFooter();
    }

    /// <summary>Back to everything else. A program that is still being asked is ended.</summary>
    private void NotAsking()
    {
        if (_asked is null) return;

        (_asked, _asking) = (null, false);
        _askings++;
        _pluginWorker?.Drop();
        Results.Opacity = 1;
        if (!_showingMessage) ResetFooter();
    }

    private IEnumerable<(PaletteCommand Command, int Score)> AppsFor(string query) =>
        _settings.SearchApps && _apps is not null ? _apps.For(query, _settings.RecencyOf, _icons.For) : [];

    private List<RowIcon> IconsShown() => _rows.Select(row => row.Icon).OfType<RowIcon>().ToList();

    /// <summary>At the end, or not at all if there is no room or it is there already.</summary>
    private bool AddRow(PaletteCommand row)
    {
        if (_rows.Count >= _settings.MaxResults) return false;

        var known = row.File is { } file
            ? _rows.Any(other => string.Equals(other.File?.Path, file.Path, StringComparison.OrdinalIgnoreCase))
            : _rows.Any(other => other.Id == row.Id);
        if (known) return false;

        _rows.Add(row);
        return true;
    }

    private void OnFilesFound(FileAnswer answer, List<PaletteCommand> rest, string query)
    {
        if (_handingOver || _showingMessage) return;

        foreach (var (file, question) in answer.Files) AddRow(FileRows.For(file, question));

        if (answer.IsLast)
        {
            // The room that was kept for files and not needed.
            foreach (var row in rest) AddRow(row);

            // That files were not searched at all is always worth saying. That one could
            // be missing is said only to somebody who has not found it: not under the
            // mixer because a drive is not indexed.
            var looksFound = _rows.Any(row => row.File is not null || row.Title.Contains(query, StringComparison.OrdinalIgnoreCase));
            var notSearched = answer.Trouble is Trouble.SwitchedOff or Trouble.NoAnswer;
            if ((notSearched || !looksFound) && FileRows.Notice(answer) is { } notice)
            {
                // The one row worth taking the place of a near miss, which is the last of them.
                if (!looksFound && _rows.Count >= _settings.MaxResults && Results.SelectedIndex < _rows.Count - 1) _rows.RemoveAt(_rows.Count - 1);
                AddRow(notice);
            }
        }

        _looking = !answer.IsLast;
        Settle();
    }

    /// <summary>
    /// The list of apps has changed, or been read for the first time. What fits goes at the
    /// end for now, and takes its proper place at the next key.
    /// </summary>
    private void OnAppsRead()
    {
        if (_closed || _handingOver || _showingMessage || _showingClips || _asked is not null || Query.Text.Trim() is not { Length: > 0 } query) return;

        foreach (var (row, _) in AppsFor(query).OrderByDescending(entry => entry.Score)) AddRow(row);

        _icons.Fetch(IconsShown());
        Settle();
    }

    private void Settle()
    {
        if (Results.SelectedIndex < 0 && _rows.Count > 0) Results.SelectedIndex = 0;
        ShowWhetherAnything();
    }

    private void ShowWhetherAnything()
    {
        var any = _rows.Count > 0;
        Results.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        Empty.Text = _looking ? "Looking among your files…" : _nothing;
    }

    // ---- keys ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);

        switch (e.Key)
        {
            case Key.Escape:
                if (_awaitingConfirmation is not null)
                {
                    _awaitingConfirmation = null;
                    ResetFooter();
                }
                else
                {
                    HidePalette();
                }

                e.Handled = true;
                return;

            case Key.Down:
                Move(1);
                e.Handled = true;
                return;

            case Key.Up:
                Move(-1);
                e.Handled = true;
                return;

            case Key.PageDown:
                Move(5);
                e.Handled = true;
                return;

            case Key.PageUp:
                Move(-5);
                e.Handled = true;
                return;

            case Key.Enter:
                // Held down, it would answer the question it had only just asked.
                if (!e.IsRepeat) Accept(second: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
                e.Handled = true;
                return;

            default:
                return;
        }
    }

    private void Move(int by)
    {
        if (Results.Items.Count == 0) return;

        // Deliberately clamped rather than wrapped: wrapping from the last result
        // back to the first means holding Down never tells you that you have run out.
        var next = Math.Clamp(Results.SelectedIndex + by, 0, Results.Items.Count - 1);
        Results.SelectedIndex = next;
        Results.ScrollIntoView(Results.Items[next]);
    }

    private void OnResultClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (Results.ContainerFromElement(source) is not ListBoxItem container) return;

        e.Handled = true;
        Results.SelectedItem = container.DataContext;

        if (_awaitingConfirmation is not null && Environment.TickCount64 - _askedAt < GetDoubleClickTime()) return;
        Accept(second: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
    }

    /// <summary>What Enter does.</summary>
    /// <param name="second">With Ctrl held: the other thing that can be done with the row.</param>
    internal void Accept(bool second = false)
    {
        if (_showingMessage || _handingOver || _asking) return;

        if (second)
        {
            // Nothing at all where there is no other thing. Not the first one instead.
            if (Results.SelectedItem is not PaletteCommand { Second: { } other } row) return;

            _awaitingConfirmation = null;
            Execute(row, other.Run);
            return;
        }

        if (_awaitingConfirmation is { } pending)
        {
            _awaitingConfirmation = null;
            Execute(pending, pending.Run);
            return;
        }

        if (Results.SelectedItem is not PaletteCommand command) return;

        if ((command.MustAsk ?? (_settings.ConfirmRiskyCommands ? command.Confirm : null)) is { } question)
        {
            _awaitingConfirmation = command;
            _askedAt = Environment.TickCount64;
            Footer.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            Footer.Text = question + "    Enter to confirm · Esc to back out";
            return;
        }

        Execute(command, command.Run);
    }

    private void Execute(PaletteCommand command, Func<CommandOutcome> run)
    {
        if (!command.KeptOutOfRecent)
        {
            _settings.Remember(command.Id);
            _settings.Save();
        }

        if (command.TakesItsTime)
        {
            OpenAside(command, run);
            return;
        }

        if (command.Working is { } working)
        {
            WorkAside(command, run, working);
            return;
        }

        if (!command.OpensWindow)
        {
            Finish(RunSafely(command, run));
            return;
        }

        // Invisible rather than hidden until the other window is up. Windows lets a
        // program bring a window to the front only while it is itself in front, so
        // hiding first would leave the mixer opening behind the browser.
        //
        // And after this key press has been dealt with, not during it: two of these
        // commands do not come back until somebody has finished with a dialog.
        _handingOver = true;
        OutOfSight();
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            var outcome = RunSafely(command, run);
            _handingOver = false;
            HidePalette();

            // Only when it went wrong, or there was nothing to open after all.
            if (outcome.Message is not null && !_closed)
            {
                ShowPalette();
                Finish(outcome);
            }
        });
    }

    /// <summary>
    /// Not to be seen, and still in front. Windows draws that in its own time, and one of the
    /// commands copies the screen: the palette was in the picture, over what somebody wanted
    /// a colour from. So it is left out of pictures as well, which does not wait for a drawing.
    /// </summary>
    private void OutOfSight()
    {
        Opacity = 0;
        LeaveOutOfPictures(true);
    }

    /// <summary>For this moment only. Somebody may want a picture of the palette itself.</summary>
    private void LeaveOutOfPictures(bool leaveOut) =>
        _ = SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, leaveOut ? LeftOutOfPictures : 0);

    private const uint LeftOutOfPictures = 0x11;

    /// <summary>
    /// Opens something of somebody else's, on a thread of its own and out of sight. Out of
    /// sight rather than hidden, for the same reason as above.
    /// </summary>
    private void OpenAside(PaletteCommand command, Func<CommandOutcome> run)
    {
        _handingOver = true;
        OutOfSight();
        var opening = _openings;

        var thread = new Thread(() =>
        {
            var outcome = RunSafely(command, run);
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                // Opened again in the meantime: this is about something already forgotten.
                if (_closed || opening != _openings) return;

                _handingOver = false;
                HidePalette();
                if (outcome.Message is null) return;

                ShowPalette();
                Finish(outcome);
            });
        }) { IsBackground = true, Name = "Palette: opening" };

        // The shell wants a single-threaded one.
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Runs something on a thread of its own, with the palette open to say how it went.</summary>
    private void WorkAside(PaletteCommand command, Func<CommandOutcome> run, string working)
    {
        var token = _working = new object();
        _showingMessage = true;
        Footer.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        Footer.Text = working;

        new Thread(() =>
        {
            var outcome = RunSafely(command, run);
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                // Closed or typed over: nobody is waiting to hear.
                if (_closed || !ReferenceEquals(_working, token)) return;

                _working = null;
                _showingMessage = false;
                Finish(outcome);
            });
        }) { IsBackground = true, Name = "Palette: working" }.Start();
    }

    private static CommandOutcome RunSafely(PaletteCommand command, Func<CommandOutcome> run)
    {
        try
        {
            return run();
        }
        catch (Exception ex)
        {
            // A command that throws should say so in the palette rather than take
            // the whole tray process down with it.
            // What sort of thing and no more, for one that may have a name in its message.
            Log.Write($"Palette: '{command.Id}' threw — {(command.KeptOutOfRecent || command.TakesItsTime ? ex.GetType().Name : ex)}");
            return CommandOutcome.Say("That did not work: " + ex.Message);
        }
    }

    private void Finish(CommandOutcome outcome)
    {
        if (_closed) return;

        // Whatever it did may have changed what is listening.
        _ports.Forget();

        if (outcome.FillQuery is { } fill)
        {
            Query.Text = fill;
            Query.CaretIndex = fill.Length;
            Query.Focus();
            return;
        }

        if (outcome.Message is { } message)
        {
            _showingMessage = true;
            Footer.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            Footer.Text = message;
            _closeAfterMessage.Start();
            return;
        }

        HidePalette();
    }

    private void ResetFooter()
    {
        Footer.SetResourceReference(TextBlock.ForegroundProperty, "Faint");

        if (_asking)
        {
            Footer.Text = $"Asking the plug-in \"{_asked?.Plugin.Name}\"…    Esc to close";
            return;
        }

        var chosen = Results.SelectedItem as PaletteCommand;
        var second = chosen?.Second is { } other ? $"    Ctrl+Enter to {other.Name}" : string.Empty;
        Footer.Text = $"↑ ↓ to move    Enter to {chosen?.Verb ?? (chosen?.TakesItsTime == true ? "open" : "run")}{second}    Esc to close";
    }

    // ---- where it appears ----

    /// <summary>
    /// Centres on whichever screen the pointer is on, not on the primary one. On a
    /// laptop with an external monitor the primary screen is often the one you are
    /// not looking at, and a launcher that opens behind you is useless.
    /// </summary>
    private void PlaceOnTheScreenInUse()
    {
        var work = WorkAreaUnderCursor();
        var scale = VisualTreeHelper.GetDpi(this);

        var left = work.Left / scale.DpiScaleX;
        var top = work.Top / scale.DpiScaleY;
        var width = (work.Right - work.Left) / scale.DpiScaleX;
        var height = (work.Bottom - work.Top) / scale.DpiScaleY;

        // Vertically centred on a nominal height rather than the real one, so that
        // the window does not creep up the screen as results are typed away.
        const double NominalHeight = 430;

        Left = left + ((width - Width) / 2);
        Top = top + ((height - NominalHeight) / 2);
    }

    private static NativeRect WorkAreaUnderCursor()
    {
        const uint MonitorDefaultToNearest = 2;

        if (GetCursorPos(out var cursor))
        {
            var monitor = MonitorFromPoint(cursor, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(monitor, ref info)) return info.rcWork;
            }
        }

        // No cursor position means no monitor to pick; the primary screen's work
        // area is the only sensible fallback and WPF already knows it.
        var fallback = SystemParameters.WorkArea;
        return new NativeRect
        {
            Left = (int)fallback.Left,
            Top = (int)fallback.Top,
            Right = (int)fallback.Right,
            Bottom = (int)fallback.Bottom,
        };
    }

    /// <summary>
    /// WPF's Activate() is a request, and Windows refuses it when the foreground
    /// window belongs to another process. It allows this one because the user just
    /// pressed a hot key that this process owns.
    /// </summary>
    private void TakeForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetForegroundWindow(handle);
    }

    // ---- interop ----

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
}
