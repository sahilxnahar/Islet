// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Planner;

/// <summary>A note on the desktop. A seam: the checks have pretend ones.</summary>
internal interface INoteWindow
{
    /// <summary>What it says, how it looks.</summary>
    void Show(Note note);

    void MoveTo(ScreenRect where);

    /// <summary>Brings it to the front with the keyboard in it. Only when somebody asked for this note.</summary>
    void Enter();

    void Close();
}

/// <summary>
/// The notes: which there are, which are on the desktop and where, and when they are saved.
///
/// A note is saved a second after the last key, and every ten seconds while somebody goes on
/// typing. Its place is written down only when a person moves it, never when Windows does:
/// unplugging a monitor moves every window on it, and that is not a decision anybody made.
/// </summary>
internal sealed class NotesKeeper : IDisposable
{
    private const int MostUndo = 20;

    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan AtMost = TimeSpan.FromSeconds(10);

    private readonly Func<NoteBook, bool> _save;
    private readonly Func<NotesKeeper, Note, INoteWindow> _open;
    private readonly Func<IReadOnlyList<ScreenInfo>> _screens;
    private readonly Dictionary<Guid, INoteWindow> _windows = [];
    private readonly List<(Note Note, int At)> _deleted = [];
    private DispatcherTimer? _soon;
    private long _firstChange;
    private bool _disposed;

    internal NotesKeeper(NoteBook book, bool shown, Func<NoteBook, bool> save, Func<NotesKeeper, Note, INoteWindow> open, Func<IReadOnlyList<ScreenInfo>> screens)
    {
        (Book, Shown, _save, _open, _screens) = (book, shown, save, open, screens);
        Draw();
    }

    internal NoteBook Book { get; }

    /// <summary>False when all of them have been put out of sight.</summary>
    internal bool Shown { get; private set; }

    internal bool SaveFailed { get; private set; }

    /// <summary>True while something typed is not on the disk yet.</summary>
    internal bool IsUnsaved => _soon is not null;

    /// <summary>How many are on the desktop. With none, nothing is listened to.</summary>
    internal int OnDesktop => _windows.Count;

    internal bool CanUndo => _deleted.Count > 0;

    internal bool IsFull => Book.Notes.Count >= NoteBook.Most;

    /// <summary>The list on the page would be different.</summary>
    internal event Action? Changed;

    internal Note? Find(Guid id) => Book.Notes.Find(n => n.Id == id);

    /// <summary>A new one, with the keyboard in it. Null when there are too many.</summary>
    internal Note? New(NoteColour colour = NoteColour.Yellow)
    {
        if (IsFull) return null;
        var note = new Note { Colour = colour };
        Book.Notes.Add(note);
        Shown = true;
        Draw();
        Save();
        _windows[note.Id].Enter();
        return note;
    }

    /// <summary>As it is typed. The page is not told: its list is of no interest at every key.</summary>
    internal void Write(Guid id, string text)
    {
        if (Find(id) is not { } note || note.Text == text) return;
        Put(note with { Text = text });
        SaveSoon();
    }

    internal void Paint(Guid id, NoteColour colour) => Change(id, n => n with { Colour = colour });

    internal void SetOnTop(Guid id, bool on) => Change(id, n => n with { OnTop = on });

    /// <summary>Off the desktop and still on the page. One with nothing in it is not worth a place there.</summary>
    internal void PutAway(Guid id)
    {
        if (Find(id) is not { } note) return;
        if (string.IsNullOrWhiteSpace(note.Text))
        {
            Book.Notes.Remove(note);
            Draw();
            Save();
            return;
        }

        Change(id, n => n with { Away = true });
    }

    /// <summary>To the front, from wherever it is.</summary>
    internal void GoTo(Guid id)
    {
        if (Find(id) is null) return;
        Shown = true;
        Change(id, n => n with { Away = false });
        if (_windows.TryGetValue(id, out var window)) window.Enter();
    }

    internal void Delete(Guid id)
    {
        if (Find(id) is not { } note) return;
        if (!string.IsNullOrWhiteSpace(note.Text))
        {
            _deleted.Add((note, Book.Notes.IndexOf(note)));
            if (_deleted.Count > MostUndo) _deleted.RemoveAt(0);
        }

        Book.Notes.Remove(note);
        Draw();
        Save();
    }

    /// <summary>The last one that was deleted, where it was. Until Islet is closed.</summary>
    internal void Undo()
    {
        if (_deleted.Count == 0) return;
        var (note, at) = _deleted[^1];
        _deleted.RemoveAt(_deleted.Count - 1);
        Book.Notes.Insert(Math.Min(at, Book.Notes.Count), note);
        Draw();
        Save();
    }

    /// <summary>All of them, out of sight and back.</summary>
    internal void Show(bool on)
    {
        if (Shown == on) return;
        Shown = on;
        Draw();
        Changed?.Invoke();
    }

    /// <summary>Somebody has moved or resized it, and let go.</summary>
    internal void Moved(Guid id, ScreenRect window, ScreenInfo? screen)
    {
        if (screen is null || Find(id) is not { } note) return;
        var place = NotePlaces.Of(window, screen);
        if (note.Place == place) return;
        Put(note with { Place = place });
        Save();
    }

    /// <summary>A monitor came or went, or its size or scale is another one.</summary>
    internal void PlaceAll()
    {
        var screens = _screens();
        foreach (var (id, window) in _windows)
        {
            if (NotePlaces.Where(Find(id)!.Place, screens, Nth(id, screens)) is { } where) window.MoveTo(where);
        }
    }

    // ---- behind it ----

    private void Change(Guid id, Func<Note, Note> change)
    {
        if (Find(id) is not { } note) return;
        Put(change(note));
        Draw();
        Save();
    }

    private void Put(Note note)
    {
        var at = Book.Notes.FindIndex(n => n.Id == note.Id);
        if (at >= 0) Book.Notes[at] = note;
    }

    /// <summary>How many before this one are standing in the same row of notes without a place.</summary>
    private int Nth(Guid id, IReadOnlyList<ScreenInfo> screens) => Book.Notes.TakeWhile(n => n.Id != id)
        .Count(n => _windows.ContainsKey(n.Id) && (n.Place is null || !screens.Any(s => s.Id == n.Place.Screen)));

    /// <summary>A window for each note that should have one, and none for any other.</summary>
    private void Draw()
    {
        var wanted = Shown && !_disposed ? Book.Notes.Where(n => !n.Away).ToDictionary(n => n.Id) : [];
        foreach (var id in _windows.Keys.Where(id => !wanted.ContainsKey(id)).ToArray())
        {
            _windows.Remove(id, out var window);
            window!.Close();
        }

        IReadOnlyList<ScreenInfo>? screens = null;
        foreach (var note in Book.Notes.Where(n => wanted.ContainsKey(n.Id)).ToArray())
        {
            if (_windows.TryGetValue(note.Id, out var window))
            {
                window.Show(note);
                continue;
            }

            screens ??= _screens();
            window = _open(this, note);
            _windows[note.Id] = window;
            if (NotePlaces.Where(note.Place, screens, Nth(note.Id, screens)) is { } where) window.MoveTo(where);
            window.Show(note);
        }
    }

    // ---- saving ----

    private void SaveSoon()
    {
        var now = Environment.TickCount64;
        if (_soon is null)
        {
            _firstChange = now;
            _soon = new DispatcherTimer(Pause, DispatcherPriority.Background, (_, _) => Flush(), Dispatcher.CurrentDispatcher);
            return;
        }

        // Somebody who never stops typing is saved as well.
        if (now - _firstChange >= AtMost.TotalMilliseconds)
        {
            Flush();
            return;
        }

        _soon.Stop();
        _soon.Start();
    }

    /// <summary>What was typed, now: the note was left, or Islet is closing.</summary>
    internal void Flush()
    {
        if (_soon is not null) Save();
    }

    private void Save()
    {
        _soon?.Stop();
        _soon = null;
        SaveFailed = !_save(Book);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Flush();
        _disposed = true;
        Draw();
    }
}
