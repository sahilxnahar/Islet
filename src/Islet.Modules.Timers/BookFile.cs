// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Timers;

/// <summary>
/// Reads and writes <c>reminders.json</c>. What somebody asked to be reminded of is never
/// written to the log, only whether the file could be read.
/// </summary>
internal static class BookFile
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal static string FilePath => Path.Combine(Log.Directory, "reminders.json");

    /// <summary>The version before this one, which AtomicFile leaves beside it.</summary>
    private static string Previous => FilePath + ".bak";

    /// <param name="lost">True when there was something to read and none of it could be.</param>
    internal static Book Load(out bool lost)
    {
        lost = false;

        // Most of the time there is nothing, and then nothing here loads the JSON reader.
        if (!File.Exists(FilePath)) return new Book();

        if (Read(FilePath) is { } book) return book;

        // One change out of date is far better than every reminder gone.
        if (File.Exists(Previous) && Read(Previous) is { } older)
        {
            Log.Write("timers: used the previous copy of the reminders");
            return older;
        }

        lost = true;
        SetAside();
        return new Book();
    }

    private static Book? Read(string path)
    {
        try
        {
            var book = Parse(File.ReadAllText(path));
            return book;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"timers: the reminders could not be read ({ex.GetType().Name})");
            return null;
        }
    }

    internal static Book Parse(string text)
    {
        var book = JsonSerializer.Deserialize<Book>(text, Json) ?? new Book();
        book.Tidy();
        return book;
    }

    internal static string ToJson(Book book) => JsonSerializer.Serialize(book, Json);

    /// <summary>The next save would write over it, and somebody may be able to mend it by hand.</summary>
    private static void SetAside()
    {
        try
        {
            File.Move(FilePath, FilePath + ".unreadable", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"timers: the reminders could not be set aside ({ex.GetType().Name})");
        }
    }

    internal static bool Save(Book book)
    {
        try
        {
            if (book.IsEmpty)
            {
                // No file means nothing to read at the next start, and no trace of old ones.
                File.Delete(FilePath);
                File.Delete(Previous);
            }
            else
            {
                AtomicFile.WriteAllText(FilePath, ToJson(book));
            }

            return true;
        }
        catch (DirectoryNotFoundException) when (book.IsEmpty)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"timers: the reminders could not be saved ({ex.GetType().Name})");
            return false;
        }
    }
}
