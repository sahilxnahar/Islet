// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Planner;

internal enum NoteColour
{
    Yellow = 0,
    Green,
    Blue,
    Pink,
    Purple,
    Grey,
}

/// <summary>
/// Where a note is: on which monitor, how far from its corner, and how large. In units that
/// are the same size whatever the monitor is scaled to, so a note stays as large as it looked.
/// </summary>
internal sealed record NotePlace(string Screen, double X, double Y, double Width, double Height);

/// <summary>One sticky note. It never changes; a change is another one with the same id.</summary>
internal sealed record Note
{
    /// <summary>About five pages. Anything longer wants a document.</summary>
    internal const int Longest = 20_000;

    public Guid Id { get; init; } = Guid.NewGuid();

    public string Text { get; init; } = "";

    public NoteColour Colour { get; init; }

    public bool OnTop { get; init; }

    /// <summary>Put away: not on the desktop, but on the page.</summary>
    public bool Away { get; init; }

    /// <summary>Where somebody put it. Null for one that has not been moved.</summary>
    public NotePlace? Place { get; init; }

    /// <summary>The first line with anything in it, cut short, to tell one from another in a list.</summary>
    internal string Heading()
    {
        const int most = 60;
        var line = Text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        if (line.Length <= most) return line;

        // Not through the middle of an emoji.
        var end = char.IsHighSurrogate(line[most - 1]) ? most - 1 : most;
        return line[..end].TrimEnd() + "…";
    }
}

internal sealed class NoteBook
{
    /// <summary>Each is a window. Many more than this is another program's work.</summary>
    internal const int Most = 40;

    public List<Note> Notes { get; set; } = [];

    internal void Tidy()
    {
        var ids = new HashSet<Guid>();
        Notes =
        [
            .. (Notes ?? []).Where(n => n is not null).Select(n => n with
            {
                Id = ids.Add(n.Id) ? n.Id : Guid.NewGuid(),
                Text = n.Text ?? "",
                Colour = Enum.IsDefined(n.Colour) ? n.Colour : NoteColour.Yellow,
                Place = n.Place is { Screen: not null } place && IsSize(place.Width) && IsSize(place.Height) && IsFar(place.X) && IsFar(place.Y) ? place : null,
            }),
        ];

        static bool IsSize(double value) => value is > 0 and < 20_000;
        static bool IsFar(double value) => value is > -20_000 and < 20_000;
    }
}

/// <summary>Reads and writes <c>notes.json</c>.</summary>
internal static class NotesFile
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter<NoteColour>() },
    };

    internal static string FilePath => Path.Combine(Log.Directory, "notes.json");

    internal static KeptFile<NoteBook> Open() => new(FilePath, "notes", Parse);

    internal static NoteBook Parse(string text)
    {
        var book = JsonSerializer.Deserialize<NoteBook>(text, Json) ?? throw new JsonException("not a book of notes");
        book.Tidy();
        return book;
    }

    internal static string ToJson(NoteBook book) => JsonSerializer.Serialize(book, Json);

    internal static bool Save(this KeptFile<NoteBook> file, NoteBook book) => file.Save(book.Notes.Count == 0 ? null : ToJson(book));
}
