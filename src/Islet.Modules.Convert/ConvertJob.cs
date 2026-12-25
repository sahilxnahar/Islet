// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Islet.Modules.Convert;

/// <summary>What the user chose in the window, as the converters need it.</summary>
/// <param name="Quality">1 to 100. Ignored by formats that have no such knob.</param>
/// <param name="OutputDirectory">Null means "next to the file it came from".</param>
/// <param name="MaxWidth">For film. 0 means no limit.</param>
/// <param name="MaxHeight">For film. 0 means no limit.</param>
public sealed record ConvertOptions(
    int Quality = 90,
    string? OutputDirectory = null,
    int MaxWidth = 0,
    int MaxHeight = 0)
{
    /// <summary>What to do to pictures on the way.</summary>
    internal PictureSteps Steps { get; init; } = PictureSteps.Nothing;

    /// <summary>What the new files are called. See <see cref="NamePattern"/>.</summary>
    internal string Names { get; init; } = NamePattern.Name;

    internal PdfOptions Pdf { get; init; } = new();
}

/// <param name="Margin">In points, 72 to an inch.</param>
/// <param name="FileName">Of a joined PDF, without its ending.</param>
/// <param name="DotsPerInch">How finely the pages of a PDF are drawn when they become pictures.</param>
internal sealed record PdfOptions(PaperSize Paper = PaperSize.A4, double Margin = 0, string FileName = "", int DotsPerInch = 150);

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
    MediaFormat? Media = null)
{
    /// <summary>Each picture stays what it is.</summary>
    internal bool KeepsFormat { get; init; }

    /// <summary>All pictures become the pages of one PDF.</summary>
    internal bool Joins { get; init; }
}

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

    public static ConvertOutcome Success(string source, string? output, int width, int height, string note)
    {
        var size = width > 0 && height > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{width} x {height}")
            : string.Empty;

        var parts = new[] { size, note }.Where(p => !string.IsNullOrEmpty(p));

        return new ConvertOutcome(source, output, true, string.Join(" — ", parts))
        {
            Width = width,
            Height = height,
        };
    }

    public static ConvertOutcome Failure(string source, string message) =>
        new(source, null, false, message);
}

/// <summary>Runs a batch, one file at a time, off the UI thread.</summary>
public static class ConvertJob
{
    /// <summary>
    /// The same on a thread of its own, which goes when the batch does.
    ///
    /// Not one from the pool: drawing text with WPF leaves a hidden window and a message queue
    /// behind on every thread that did it. And quieter than ordinary work, because somebody is
    /// using the computer while two hundred photos go through.
    /// </summary>
    /// <returns>The joined PDF, if that is what was asked for.</returns>
    internal static Task<string?> RunAsync(
        IReadOnlyList<string> files, ConvertTarget target, ConvertOptions options, IProgress<ConvertOutcome> progress, CancellationToken cancellation) =>
        Aside(() => Run(files, target, options, progress, cancellation));

    internal static Task<T> Aside<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (OperationCanceledException)
            {
                done.SetCanceled();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
            finally
            {
                Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
            }
        })
        {
            IsBackground = true,
            Name = "Islet convert", // Not translated: for whoever looks with a debugger.
            Priority = ThreadPriority.BelowNormal,
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return done.Task;
    }

    /// <summary>
    /// Convert every file and report each result as it lands.
    ///
    /// One file at a time on purpose. Converting in parallel would finish a large
    /// batch sooner, but a 48-megapixel photo decoded eight times over is a gigabyte
    /// of bitmaps — and this suite exists to be the utility that does not do that to
    /// an 8 GB laptop.
    /// </summary>
    /// <returns>The joined PDF, if that is what was asked for and any picture could be used.</returns>
    internal static string? Run(
        IReadOnlyList<string> files,
        ConvertTarget target,
        ConvertOptions options,
        IProgress<ConvertOutcome> progress,
        CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(progress);

        var tidy = new Tidying();
        if (target.Joins) return Join(files, options, progress, tidy, cancellation);

        for (var i = 0; i < files.Count; i++)
        {
            var place = i;
            One(files[i], progress, tidy, () => Convert(files[place], place + 1, files.Count, target, options, cancellation), cancellation);
        }

        return null;
    }

    private static string? Join(
        IReadOnlyList<string> files, ConvertOptions options, IProgress<ConvertOutcome> progress, Tidying tidy, CancellationToken stop)
    {
        if (files.Count == 0) return null;

        var folder = options.OutputDirectory ?? FolderOf(files[0]);
        var name = NamePattern.Allowed(options.Pdf.FileName, Path.GetFileNameWithoutExtension(files[0]));
        try
        {
            return OutputFile.Save(folder, name, ".pdf", to =>
            {
                var pdf = new PdfWriter(to);
                foreach (var file in files)
                {
                    One(file, progress, tidy, () => PdfSource.Is(file)
                        ? ConvertOutcome.Failure(file, Tr("this is a PDF already; only pictures can be joined"))
                        : PdfJoin.Add(pdf, file, options, stop), stop);
                }

                if (pdf.PageCount == 0) throw new NothingToJoinException();
                pdf.Finish();
            }, stop);
        }
        catch (NothingToJoinException)
        {
            // Each picture has said why on its own line.
            return null;
        }
    }

    /// <summary>
    /// The whole point of a batch is that one awkward file does not stop the other forty. The
    /// reason goes on its row, not into a dialog.
    /// </summary>
    private static void One(
        string file, IProgress<ConvertOutcome> progress, Tidying tidy, Func<ConvertOutcome> work, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();

        ConvertOutcome outcome;
        try
        {
            outcome = work();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Without the name of the file, which may say more about somebody than the picture.
            if (ex is not NotDoneException) Core.Log.Write($"convert: a file failed ({ex.GetType().Name}, 0x{ex.HResult:X8})");
            outcome = ConvertOutcome.Failure(file, Explain(ex));
        }

        progress.Report(outcome);
        tidy.After(outcome);
    }

    private static ConvertOutcome Convert(string file, int place, int count, ConvertTarget target, ConvertOptions options, CancellationToken stop)
    {
        var folder = options.OutputDirectory ?? FolderOf(file);
        var date = NamePattern.WantsDate(options.Names) ? DateOf(file) : default;
        var stem = NamePattern.Make(options.Names, Path.GetFileNameWithoutExtension(file), place, count, date);

        if (target.Media is { } media) return MediaConversion.Run(file, media, options, folder, stem, stop);
        return PdfSource.Is(file)
            ? Pages(file, folder, stem, target, options, stop)
            : PictureJob.Run(file, folder, stem, target, options, stop);
    }

    /// <summary>Every page of a PDF becomes a picture and goes through the same steps as a photo.</summary>
    private static ConvertOutcome Pages(string file, string folder, string stem, ConvertTarget target, ConvertOptions options, CancellationToken stop)
    {
        using var pdf = PdfSource.Open(file, stop);
        var digits = pdf.Count.ToString(CultureInfo.InvariantCulture).Length;
        string? first = null;
        for (var i = 0; i < pdf.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            using var page = Picture.FromPage(pdf.Draw(i, options.Pdf.DotsPerInch));
            var name = pdf.Count == 1 ? stem : stem + "-" + (i + 1).ToString("D" + digits, CultureInfo.InvariantCulture);
            var made = PictureJob.Save(page, file, folder, name, target, options with { Steps = options.Steps with { RemoveDetails = false } }, stop).Output;
            first ??= made;
        }

        return ConvertOutcome.Success(file, first, 0, 0, Plural(pdf.Count, $"{pdf.Count} page", $"{pdf.Count} pages"));
    }

    private static string FolderOf(string file) => Path.GetDirectoryName(file) ?? ".";

    /// <summary>When the picture was taken, or else when the file was last changed.</summary>
    internal static DateTime DateOf(string file)
    {
        try
        {
            if (PictureDetails.Read(file).Taken is { } taken) return taken;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            // Not a picture, or one that cannot be read. That is said when its turn comes.
        }

        return File.GetLastWriteTime(file);
    }

    /// <summary>
    /// Turn an exception into something a person can act on. "Exception from HRESULT:
    /// 0x88982F50" is the single most common thing a WIC failure says, and it tells
    /// the user nothing at all.
    /// </summary>
    internal static string Explain(Exception ex) => ex switch
    {
        NotDoneException => ex.Message,
        FileNotFoundException or DirectoryNotFoundException => Tr("the file is no longer there"),
        UnauthorizedAccessException => Tr("no permission to write there"),
        NotSupportedException => Tr("Windows cannot read this, or it is not a picture"),
        OutOfMemoryException => Tr("there is not enough free memory for this picture"),
        FileFormatException or COMException or ArgumentException or OverflowException => Tr("the picture is damaged, or is not what its name says"),
        IOException io => io.Message,
        _ => ex.Message,
    };

    private sealed class NothingToJoinException : Exception;

    /// <summary>
    /// WPF gives a picture's memory back when .NET tidies up, and .NET sees only small objects and
    /// no reason to. So it is asked, once enough has gone by to be worth it.
    /// </summary>
    private sealed class Tidying
    {
        private const long Enough = 10_000_000;

        private long _dots;

        internal void After(ConvertOutcome outcome)
        {
            // At least something for each, or a thousand icons would never add up. A failure may
            // have been a large one.
            _dots += outcome.Ok ? Math.Max(200_000, (long)outcome.Width * outcome.Height * 2) : Enough;
            if (_dots < Enough) return;

            _dots = 0;
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
