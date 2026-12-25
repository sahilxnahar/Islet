// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Islet.Modules.Planner;

/// <summary>One thing to do. It never changes; a change is another one with the same id.</summary>
internal sealed record Todo
{
    internal const int Longest = 300;

    public Guid Id { get; init; } = Guid.NewGuid();

    public string Text { get; init; } = "";

    /// <summary>The day, or for one that repeats the day it is on now. Null for whenever.</summary>
    public DateOnly? Day { get; init; }

    /// <summary>A time on the clock and not a moment: four o'clock is four o'clock wherever the laptop is.</summary>
    public TimeOnly? Time { get; init; }

    public Repeat? Repeat { get; init; }

    /// <summary>It has been said that this is due. On disk before it is on the screen, so that once is once.</summary>
    public bool Said { get; init; }

    /// <summary>To be said again then, because somebody asked for that.</summary>
    public DateTime? AgainUtc { get; init; }

    /// <summary>How many times one that repeats came round before this without being ticked off.</summary>
    public int Missed { get; init; }

    /// <summary>When it was ticked off, or null.</summary>
    public DateTime? DoneUtc { get; init; }

    [JsonIgnore]
    internal bool IsDone => DoneUtc is not null;
}

/// <summary>The whole list, in the order somebody put it. The file is <c>todos.json</c>.</summary>
internal sealed class TodoBook
{
    /// <summary>How many that are done are kept. More than anybody looks back through.</summary>
    internal const int MostDone = 300;

    public List<Todo> Items { get; set; } = [];

    [JsonIgnore]
    internal bool IsEmpty => Items.Count == 0;

    internal Todo? Find(Guid id) => Items.Find(t => t.Id == id);

    /// <summary>Drops what a hand-edited file could contain and this could not live with.</summary>
    internal void Tidy()
    {
        var ids = new HashSet<Guid>();
        Items =
        [
            .. (Items ?? []).Where(t => t is not null).Select(t => t with
            {
                // Two with one id could never be told apart by a button.
                Id = ids.Add(t.Id) ? t.Id : Guid.NewGuid(),
                Text = t.Text ?? "",
                Repeat = t.Repeat is { IsSound: true } && t.Day is not null ? t.Repeat : null,
                Time = t.Day is null ? null : t.Time,
                Missed = Math.Max(0, t.Missed),
                AgainUtc = AsUtc(t.AgainUtc),
                DoneUtc = AsUtc(t.DoneUtc),
            }),
        ];
    }

    private static DateTime? AsUtc(DateTime? value) => value is not { } time ? null : time.Kind switch
    {
        DateTimeKind.Utc => time,
        DateTimeKind.Local => time.ToUniversalTime(),
        _ => DateTime.SpecifyKind(time, DateTimeKind.Utc),
    };
}
