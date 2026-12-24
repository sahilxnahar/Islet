// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Palette.Search;

/// <summary>What was found among the files, or why it was not, as lines in the palette.</summary>
internal static class FileRows
{
    private const string SettingsPage = "ms-settings:cortana-windowssearch";

    public static PaletteCommand For(FoundFile file, string? question) => new()
    {
        // The same for every file, because this goes in the log if one goes wrong.
        Id = "file",
        Title = file.Shown,
        Subtitle = file.Where,
        Glyph = file.IsFolder ? "\uE8B7" : "\uE8A5",
        File = file,
        MustAsk = question,
        KeptOutOfRecent = true,
        TakesItsTime = true,
        Run = () => Opening.File(file),
        Second = new SecondAction("show in its folder", () => Opening.Folder(file)),
    };

    /// <summary>Null when Windows has looked everywhere it could be expected to.</summary>
    public static PaletteCommand? Notice(FileAnswer answer)
    {
        const string Settings = "Enter opens Windows' search settings";

        var (title, about) = answer switch
        {
            { Trouble: Trouble.SwitchedOff } => ("Files were not searched: Windows Search is switched off", Settings),
            { Trouble: Trouble.StillIndexing } => ("Windows has not finished listing your files", $"It may be there all the same. {Settings}"),
            { Trouble: Trouble.Paused } => ("Windows has stopped listing new files for now", $"Often to save the battery, so a new one can be missing. {Settings}"),
            { Trouble: Trouble.NoAnswer } => ("Files were not searched: Windows Search did not answer", Settings),
            { NotCovered.Count: > 0 } => ("No file by that name where Windows looks", $"It does not index {Listed(answer.NotCovered)}. {Settings}"),
            _ => (null, string.Empty),
        };

        if (title is null) return null;

        return new PaletteCommand
        {
            Id = "files-notice",
            Title = title,
            Subtitle = about,
            Glyph = "\uE946",
            KeptOutOfRecent = true,
            OpensWindow = true,
            Run = () =>
            {
                QuickActions.OpenSettingsPage(SettingsPage);
                return CommandOutcome.Done;
            },
        };
    }

    private static string Listed(IReadOnlyList<string> places) =>
        places.Count == 1 ? places[0] : string.Join(", ", places.Take(places.Count - 1)) + " or " + places[^1];
}
