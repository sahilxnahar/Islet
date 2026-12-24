// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <summary>What was read of a file, ready to be drawn. Made away from the thread that draws.</summary>
internal abstract record Content
{
    /// <summary>A few words for under the name: how wide, how many pages, how many lines.</summary>
    public string About { get; init; } = "";

    /// <summary>Something the person should know, such as that this is only the beginning of it.</summary>
    public string Note { get; init; } = "";

    /// <summary>For what is drawn with one: a card and a sound.</summary>
    public BitmapSource? Icon { get; init; }

    /// <summary>
    /// Work that takes longer, done while the rest is on screen. It is given somewhere to put a
    /// new <see cref="About"/> as it goes along.
    /// </summary>
    public Action<Action<string>, CancellationToken>? Later { get; init; }
}

/// <summary>Nothing to show but what kind of thing it is.</summary>
internal sealed record CardContent(IReadOnlyList<(string Label, string Value)> Details) : Content;

internal sealed record PictureContent(BitmapSource Picture) : Content;

internal sealed record TextContent(IReadOnlyList<CodeLine> Lines, bool IsCode) : Content;

internal sealed record MarkdownContent(IReadOnlyList<Block> Blocks) : Content;

/// <param name="Header">The names of the columns.</param>
/// <param name="Widths">In characters, for the longest thing in each.</param>
/// <param name="Numbers">Which columns go to the right.</param>
internal sealed record TableContent(IReadOnlyList<string> Header, IReadOnlyList<string[]> Rows, IReadOnlyList<int> Widths, IReadOnlyList<bool> Numbers) : Content;

internal sealed record PdfContent(PdfPages Pages) : Content;

internal sealed record MediaContent(string Path, bool HasPicture) : Content;

/// <summary>
/// Reads enough of a file to show it.
///
/// Everything here has an end: so many bytes, so many lines, so many names. A film of forty
/// gigabytes and a log of two are no slower than a note.
/// </summary>
internal static class Loader
{
    /// <summary>Nobody reads more than this through a preview.</summary>
    internal const int MostText = 2 * 1024 * 1024;

    internal const int MostLines = 20_000;
    internal const int MostRows = 5_000;

    /// <param name="box">The longest a picture will be drawn, in pixels. There is no use in more.</param>
    internal static Content Load(Facts facts, int box, CancellationToken stop)
    {
        if (facts.OnlineOnly) return Card(facts, Say.Why(new OnlineOnlyException()));

        var kind = Kinds.Of(facts);
        try
        {
            stop.ThrowIfCancellationRequested();
            return kind switch
            {
                Kind.Folder => FolderList.Load(facts, stop),
                _ when facts.Length == 0 => Card(facts, Tr("This file is empty.")),
                Kind.Picture => Pictures.Load(facts, box, stop),
                Kind.Pdf => PdfPages.Load(facts, stop),
                Kind.Zip => ZipList.Load(facts, stop),
                Kind.Sound or Kind.Video => Media.Load(facts, kind == Kind.Video, stop),
                Kind.Other => Card(facts),
                _ => TextFile.Load(facts, kind, stop) ?? Card(facts),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            stop.ThrowIfCancellationRequested();
            if (ex is not NotShownException) Log.Write($"preview: something of the kind {kind} could not be shown ({ex.GetType().Name}, 0x{ex.HResult:X8})");

            // Any file, damaged in any way, read by code that is partly Windows' own. What
            // matters is that the next file still works, so it becomes a card with the reason.
            return Card(facts, ex is NotShownException ? ex.Message
                : ex is IOException or UnauthorizedAccessException && ex is not FileFormatException ? Say.Why(ex)
                : Tr("Windows could not make sense of what is in it. It may be damaged, or not be what its name says."));
        }
    }

    internal static CardContent Card(Facts facts, string note = "")
    {
        var details = new List<(string, string)>();
        if (facts.TypeName.Length > 0) details.Add((Tr("Kind"), facts.TypeName));
        if (!facts.IsFolder) details.Add((Tr("Size"), Say.Size(facts.Length)));
        details.Add((Tr("Changed", "a date, in a list of details"), Say.When(facts.Modified)));
        details.Add((Tr("Made", "a date, in a list of details"), Say.When(facts.Created)));
        if (!facts.OnlineOnly && !facts.IsFolder) details.AddRange(Provenance.Of(facts));
        return new CardContent(details) { Note = note, Icon = Disk.IconOf(facts) };
    }
}

/// <summary>A reason in words, for the card.</summary>
internal sealed class NotShownException(string message) : Exception(message);

/// <summary>Who made a program, and whether the file was downloaded.</summary>
internal static class Provenance
{
    internal static IEnumerable<(string Label, string Value)> Of(Facts facts)
    {
        var found = new List<(string, string)>();
        if (facts.Ending is ".exe" or ".dll" or ".sys" or ".ocx" or ".cpl" or ".scr")
        {
            try
            {
                // Read from the file. Nothing in it is run.
                var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(facts.Path);
                if (!string.IsNullOrWhiteSpace(version.ProductName)) found.Add((Tr("Product"), version.ProductName.Trim()));
                if (!string.IsNullOrWhiteSpace(version.CompanyName)) found.Add((Tr("Says it is by"), version.CompanyName.Trim()));
                if (!string.IsNullOrWhiteSpace(version.FileVersion)) found.Add((Tr("Version"), version.FileVersion.Trim()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Nothing to add, then.
            }
        }

        if (WasDownloaded(facts.Path)) found.Add((Tr("Where from"), Tr("The internet")));
        return found;
    }

    /// <summary>The mark browsers leave. The address in it is private, so it is not shown.</summary>
    private static bool WasDownloaded(string path)
    {
        try
        {
            using var stream = new FileStream(Disk.Exact(path) + ":Zone.Identifier", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var buffer = new char[1024];
            var text = new string(buffer, 0, reader.ReadBlock(buffer));
            return text.Contains("ZoneId=3", StringComparison.OrdinalIgnoreCase) || text.Contains("ZoneId=4", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
