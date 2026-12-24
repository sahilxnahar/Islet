// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Globalization;
using System.IO;

namespace Islet.Modules.Files;

/// <summary>
/// A line of the results: the heading of a set, or one copy in it. The properties are
/// public because a binding cannot see any others.
/// </summary>
internal sealed class DuplicateRow : INotifyPropertyChanged
{
    private readonly DuplicateSet _set;
    private bool _ticked;

    internal DuplicateRow(DuplicateSet set, DuplicateCopy? copy)
    {
        _set = set;
        Copy = copy;
    }

    internal DuplicateCopy? Copy { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsHeading => Copy is null;

    public string Title => Copy is null
        ? $"{_set.Group.Copies.Count} copies of {FileWording.Size(_set.Group.Length)} each. Up to {FileWording.Size(_set.Group.CouldFree)} could come back."
        : Path.GetFileName(Copy.Path);

    public string Detail => Copy is null ? string.Empty
        : string.Create(CultureInfo.CurrentCulture, $"{Path.GetDirectoryName(Copy.Path)}, changed {Changed:g}")
          + (Copy.HasOtherNames
              ? $". This file has {(Copy.Facts.Links == 2 ? "another name" : $"{Copy.Facts.Links - 1} other names")} on this disk (a hard link), so removing it here would free nothing."
              : string.Empty);

    private DateTime Changed => DateTime.FromFileTime(Copy!.Facts.LastWrite);

    /// <summary>A file with another name stays on the disk when this one goes, so there is no point in offering it.</summary>
    public bool CanTick => Copy is { HasOtherNames: false };

    public string BoxName => Copy is null ? string.Empty : $"Remove {Title} in {Path.GetDirectoryName(Copy.Path)}";

    public string Spoken => Copy is null ? Title : $"{(Ticked ? "Ticked" : CanTick ? "Not ticked" : "Cannot be ticked")}, {Title}, {Detail}";

    /// <summary>
    /// The set decides. A tick that would leave no copy is refused, and saying the property
    /// has changed when it has not is what makes the box show that.
    /// </summary>
    public bool Ticked
    {
        get => _ticked;
        set
        {
            if (value == _ticked) return;
            if (value && !_set.MayTick(this))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Ticked)));
                _set.Refused();
                return;
            }

            _ticked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Ticked)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Spoken)));
            _set.Changed();
        }
    }
}

/// <summary>One set of identical files on the page, and the rule that one of them stays.</summary>
internal sealed class DuplicateSet
{
    internal DuplicateSet(DuplicateGroup group, Action changed, Action refused)
    {
        Group = group;
        Changed = changed;
        Refused = refused;
        Rows = [new DuplicateRow(this, null), .. group.Copies.Select(c => new DuplicateRow(this, c))];
    }

    internal DuplicateGroup Group { get; }
    internal IReadOnlyList<DuplicateRow> Rows { get; }
    internal Action Changed { get; }
    internal Action Refused { get; }

    private IEnumerable<DuplicateRow> Copies => Rows.Where(r => !r.IsHeading);

    internal bool MayTick(DuplicateRow row) => row.CanTick && Copies.Any(r => r != row && !r.Ticked);

    /// <summary>Ticks every copy that can go but one: the oldest or the newest, whichever is to stay.</summary>
    internal void KeepOne(bool oldest)
    {
        foreach (var row in Copies) row.Ticked = false;

        var ordered = Copies.OrderBy(r => r.Copy!.Facts.LastWrite).ThenBy(r => r.Copy!.Path.Length).ToList();
        var stays = oldest ? ordered[0] : ordered[^1];
        foreach (var row in ordered.Where(r => r != stays && r.CanTick)) row.Ticked = true;
    }

    internal void Clear()
    {
        foreach (var row in Copies) row.Ticked = false;
    }
}
