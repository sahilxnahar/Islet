// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Timers;
using Microsoft.Win32;

namespace Islet.Modules.Planner;

/// <summary>The three parts of the page.</summary>
internal enum PlannerTab
{
    Todo = 0,
    Calendar,
    Notes,
}

/// <summary>
/// A to-do list, sticky notes and a month.
///
/// With nothing on the list and no notes it reads no file and holds no timer. With something
/// due later it holds one Windows timer, for whichever is next. A calendar file is open only
/// while a month is being read from it.
/// </summary>
public sealed partial class PlannerModule : IModule, IWorkspaceModule, IConfigurableModule, IDisposable
{
    /// <summary>What "In ten minutes" is.</summary>
    internal static readonly TimeSpan Snooze = TimeSpan.FromMinutes(10);

    /// <summary>When a file that something else had open is tried again. After that, the page has a button.</summary>
    private static readonly TimeSpan[] Again = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1)];

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly WeakReference<PlannerView> _view = new(null!);
    private PlannerOptions? _options;
    private KeptFile<TodoBook>? _todoFile;
    private KeptFile<NoteBook>? _noteFile;
    private DueNotice? _notice;
    private DispatcherTimer? _retry;
    private DispatcherTimer? _screensSoon;
    private int _tried;
    private bool _running;
    private bool _listening;
    private PlannerTab _wanted;
    private string? _sentence;

    public string Id => "planner";

    public string Name => Tr("Planner");

    public string Description => Tr("A to-do list that understands “tomorrow 4pm”, sticky notes, and a month with your calendar files.");

    public bool EnabledByDefault => false;

    /// <summary>A list with ticks.</summary>
    public string Glyph => "\uE9D5";

    // ---- the outside world, replaced by the checks ----

    internal Func<IClock> OpenClock { get; init; } = static () => new WindowsClock();

    internal Func<IAlarm> OpenAlarm { get; init; } = static () => new ClockAlarm();

    internal IBell Bell { get; init; } = new WindowsBell();

    internal Func<NotesKeeper, Note, INoteWindow> OpenNote { get; init; } = static (keeper, note) => new NoteWindow(keeper, note);

    internal Func<IReadOnlyList<ScreenInfo>> AllScreens { get; init; } = Screens.All;

    /// <summary>Runs something once the app has finished what it is doing.</summary>
    internal Action<Action>? Soon { get; init; }

    /// <summary>False in the checks, which put no window on anybody's screen.</summary>
    internal bool ShowsNotice { get; init; } = true;

    // ---- what the pages read ----

    /// <summary>Null while the module is off, or while the file cannot be opened.</summary>
    internal TodoEngine? Todos { get; private set; }

    /// <summary>Null for the same reasons.</summary>
    internal NotesKeeper? Notes { get; private set; }

    internal bool IsRunning => _running;

    internal PlannerOptions Options => _options ??= PlannerOptions.Load();

    /// <summary>The list may be different.</summary>
    internal event Action? Changed;

    internal event Action? NotesChanged;

    internal string? TodoTrouble => Trouble(_todoFile?.Outcome, _todoFile?.SetAsideAs, Todos?.SaveFailed);

    internal string? NotesTrouble => Trouble(_noteFile?.Outcome, _noteFile?.SetAsideAs, Notes?.SaveFailed);

    private static string? Trouble(Loaded? outcome, string? aside, bool? unsaved) => outcome switch
    {
        Loaded.Locked => Tr("Something else has the file open, so Islet cannot read it. Nothing in it is changed, and nothing can be added until it can be read."),
        _ when unsaved == true => Tr("Islet could not save this. What you see lasts until Islet is closed."),
        Loaded.Older => Tr($"The file was damaged, so this is the copy from before the last change. The damaged one is kept as {aside}."),
        Loaded.Damaged => Tr($"The file was damaged and could not be read. It is kept as {aside}, beside the new one."),
        _ => null,
    };

    internal bool IsLocked => _todoFile?.Outcome == Loaded.Locked || _noteFile?.Outcome == Loaded.Locked;

    // ---- the app ----

    public void Start()
    {
        if (_running) return;
        _running = true;
        _tried = 0;
        AddShortcuts();
        Open();
    }

    /// <summary>Opens what is not open yet, and is asked again when a file was in use.</summary>
    internal void Open()
    {
        if (!_running) return;
        _retry?.Stop();
        _retry = null;

        if (Todos is null)
        {
            _todoFile ??= TodoFile.Open();
            var book = _todoFile.Load();
            if (_todoFile.Outcome != Loaded.Locked)
            {
                var file = _todoFile;
                Todos = new TodoEngine(OpenClock(), OpenAlarm(), book ?? new TodoBook(), file.Save, () => Options.Morning);
                Todos.Changed += OnTodos;
                Todos.Rang += OnRang;

                // After the rest of Islet has started. What was missed can wait that long.
                if (!Todos.Book.IsEmpty) Later(Todos.Look);
            }
        }

        if (Notes is null)
        {
            _noteFile ??= NotesFile.Open();
            var book = _noteFile.Load();
            if (_noteFile.Outcome == Loaded.Nothing) MakeNotes(new NoteBook());
            else if (_noteFile.Outcome != Loaded.Locked) Later(() => MakeNotes(book ?? new NoteBook()));
        }

        if (IsLocked && _tried < Again.Length)
            _retry = new DispatcherTimer(Again[_tried++], DispatcherPriority.Background, (_, _) => Open(), _dispatcher);

        Changed?.Invoke();
        NotesChanged?.Invoke();

        void MakeNotes(NoteBook book)
        {
            if (!_running || Notes is not null || _noteFile is not { } file) return;
            Notes = new NotesKeeper(book, Options.NotesShown, file.Save, OpenNote, AllScreens);
            Notes.Changed += OnNotes;
            OnNotes();
        }
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        RemoveShortcuts();
        _retry?.Stop();
        _retry = null;
        _screensSoon?.Stop();
        _screensSoon = null;
        _notice?.Close();
        _notice = null;
        Bell.Stop();

        if (Todos is { } todos)
        {
            todos.Changed -= OnTodos;
            todos.Rang -= OnRang;
            todos.Dispose();
            Todos = null;
        }

        // Saves what was typed a moment ago, and closes the windows.
        if (Notes is { } notes)
        {
            notes.Changed -= OnNotes;
            notes.Dispose();
            Notes = null;
        }

        ListenToScreens(false);
        (_todoFile, _noteFile) = (null, null);
        Changed?.Invoke();
        NotesChanged?.Invoke();
    }

    public void Dispose() => Stop();

    public object CreateWorkspaceView()
    {
        var view = new PlannerView(this, _wanted);
        _view.SetTarget(view);
        if (_sentence is { } sentence) view.Type(sentence);
        _sentence = null;
        return view;
    }

    public object CreateSettingsView() => new PlannerSettingsView(this);

    private void Later(Action action)
    {
        if (Soon is { } soon) soon(action);
        else _dispatcher.BeginInvoke(DispatcherPriority.Background, action);
    }

    internal bool Change(Action<PlannerOptions> change)
    {
        change(Options);
        var saved = Options.Save();
        Todos?.Look();
        return saved;
    }

    /// <summary>Opens the page at one of its parts, whether or not it has been built yet.</summary>
    private void OpenPage(ModuleCommandContext context, PlannerTab tab, string? sentence = null)
    {
        (_wanted, _sentence) = (tab, sentence);
        context.OpenPage?.Invoke(Name);
        if (!_view.TryGetTarget(out var view)) return;
        view.Go(tab);
        if (sentence is not null) view.Type(sentence);
        _sentence = null;
    }

    // ---- something is due ----

    private void OnTodos()
    {
        var due = Todos?.Due ?? [];
        if (due.Count == 0)
        {
            _notice?.Close();
            _notice = null;
        }
        else
        {
            _notice?.Refresh(due);
        }

        Changed?.Invoke();
    }

    private void OnRang()
    {
        // Counts only, never what it says.
        Log.Write($"planner: {Todos!.Due.Count} due{(Todos.Due.Any(d => d.IsLate) ? ", said late" : "")}");
        if (Options.Sound && !Bell.IsQuiet) Bell.Ring(again: false);

        if (!ShowsNotice || _notice is not null) return;
        _notice = new DueNotice(this);
        _notice.Refresh(Todos.Due);
        _notice.Show();
    }

    internal string DueLine(DueTodo due) => Wording.Due(due, Todos!.Today);

    // ---- the notes ----

    private void OnNotes()
    {
        if (Notes is { } notes)
        {
            if (Options.NotesShown != notes.Shown)
            {
                Options.NotesShown = notes.Shown;
                Options.Save();
            }

            ListenToScreens(notes.OnDesktop > 0);
        }

        NotesChanged?.Invoke();
    }

    private void ListenToScreens(bool on)
    {
        if (on == _listening) return;
        _listening = on;

        // A static event: a forgotten handler would keep all of this alive for good.
        if (on) SystemEvents.DisplaySettingsChanged += OnScreens;
        else SystemEvents.DisplaySettingsChanged -= OnScreens;
    }

    /// <summary>
    /// Windows says this several times for one cable, and moves windows about in between. A
    /// second after the last of them the monitors are what they are going to be.
    /// </summary>
    private void OnScreens(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        if (!_running) return;
        _screensSoon?.Stop();
        _screensSoon = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            _screensSoon?.Stop();
            _screensSoon = null;
            Notes?.PlaceAll();
        }, _dispatcher);
    });
}
