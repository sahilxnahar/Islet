// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Planner;

/// <summary>Reads and writes <c>todos.json</c>.</summary>
internal static class TodoFile
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter<Every>(), new JsonStringEnumConverter<Weekdays>() },
    };

    internal static string FilePath => Path.Combine(Log.Directory, "todos.json");

    internal static KeptFile<TodoBook> Open() => new(FilePath, "to-dos", Parse);

    internal static TodoBook Parse(string text)
    {
        // "null" and "[]" are proper JSON and are not a list this wrote.
        var book = JsonSerializer.Deserialize<TodoBook>(text, Json) ?? throw new JsonException("not a list of to-dos");
        book.Tidy();
        return book;
    }

    internal static string ToJson(TodoBook book) => JsonSerializer.Serialize(book, Json);

    internal static bool Save(this KeptFile<TodoBook> file, TodoBook book) => file.Save(book.IsEmpty ? null : ToJson(book));
}
