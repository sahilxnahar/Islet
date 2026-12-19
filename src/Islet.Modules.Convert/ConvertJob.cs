// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Convert;

/// <summary>What the user chose in the window, as the converters need it.</summary>
/// <param name="Quality">1 to 100. Ignored by formats that have no such knob.</param>
/// <param name="OutputDirectory">Null means "next to the file it came from".</param>
/// <param name="MaxWidth">0 means no limit.</param>
/// <param name="MaxHeight">0 means no limit.</param>
public sealed record ConvertOptions(
    int Quality = 90,
    string? OutputDirectory = null,
    int MaxWidth = 0,
    int MaxHeight = 0);

/// <summary>A format the user can convert <em>to</em>, whoever does the work.</summary>
/// <remarks>
/// Images and media are converted by completely different machinery — WIC in this
/// process, ffmpeg in another — but the window treats a target as a target, so the
/// choice of one is kept in a single shape rather than two parallel ones.
/// </remarks>
public sealed record ConvertTarget(
    string Name,
    string Extension,
    bool HasQuality,
    ImageFormat? Image = null,
    MediaFormat? Media = null);

/// <summary>What happened to one file.</summary>
public sealed record ConvertOutcome(
    string Source,
    string? Output,
    bool Ok,
    string Message)
{
    public int Width { get; init; }

    public int Height { get; init; }

    public TimeSpan Elapsed { get; init; }

    public static ConvertOutcome Success(
        string source, string output, int width, int height, TimeSpan elapsed, string note)
    {
        var size = width > 0 && height > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{width} x {height}")
            : string.Empty;

        var parts = new[] { size, note }.Where(p => !string.IsNullOrEmpty(p));

        return new ConvertOutcome(source, output, true, string.Join(" — ", parts))
        {
            Width = width,
            Height = height,
            Elapsed = elapsed,
        };
    }

    public static ConvertOutcome Failure(string source, string message) =>
        new(source, null, false, message);
}

/// <summary>Runs a batch, one file at a time, off the UI thread.</summary>
public static class ConvertJob
{
    /// <summary>
    /// Convert every file and report each result as it lands.
    ///
    /// One file at a time on purpose. Converting in parallel would finish a large
    /// batch sooner, but a 48-megapixel photo decoded eight times over is a gigabyte
    /// of bitmaps — and this suite exists to be the utility that does not do that to
    /// an 8 GB laptop.
    /// </summary>
    public static void Run(
        IEnumerable<string> files,
        ConvertTarget target,
        ConvertOptions options,
        IProgress<ConvertOutcome> progress,
        CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(progress);

        foreach (var file in files)
        {
            cancellation.ThrowIfCancellationRequested();

            ConvertOutcome outcome;
            try
            {
                outcome = target switch
                {
                    { Image: { } image } => ImageConversion.Run(file, image, options),
                    { Media: { } media } => MediaConversion.Run(file, media, options, cancellation),
                    _ => ConvertOutcome.Failure(file, "no converter for that format"),
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // The whole point of a batch is that one awkward file does not stop
                // the other forty. The reason goes on the row, not into a dialog.
                Core.Log.Write($"convert: {Path.GetFileName(file)} failed: {ex}");
                outcome = ConvertOutcome.Failure(file, Explain(ex));
            }

            progress.Report(outcome);
        }
    }

    /// <summary>
    /// Turn an exception into something a person can act on. "Exception from HRESULT:
    /// 0x88982F50" is the single most common thing a WIC failure says, and it tells
    /// the user nothing at all.
    /// </summary>
    private static string Explain(Exception ex) => ex switch
    {
        FileNotFoundException => "the file is no longer there",
        UnauthorizedAccessException => "no permission to write there",
        NotSupportedException => "Windows has no codec for this file",
        IOException io => io.Message,
        _ when ex.Message.Contains("0x88982F50", StringComparison.OrdinalIgnoreCase) =>
            "Windows could not decode this file",
        _ => ex.Message,
    };
}
