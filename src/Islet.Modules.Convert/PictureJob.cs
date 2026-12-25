// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;

namespace Islet.Modules.Convert;

/// <summary>One picture, from the file it is in to the new one.</summary>
internal static class PictureJob
{
    internal static ConvertOutcome Run(string source, string folder, string stem, ConvertTarget target, ConvertOptions options, CancellationToken stop)
    {
        var began = Stopwatch.GetTimestamp();
        using var picture = Picture.Open(source);
        var result = Save(picture, source, folder, stem, target, options, stop);
        return result with { Elapsed = Stopwatch.GetElapsedTime(began) };
    }

    internal static ConvertOutcome Save(Picture picture, string source, string folder, string stem, ConvertTarget target, ConvertOptions options, CancellationToken stop)
    {
        var steps = options.Steps;
        var plan = PictureMaker.PlanFor(picture, steps);

        if (target.KeepsFormat && AsItIs(picture, plan, source, folder, stem, steps, stop) is { } copied) return copied;

        var alpha = Colours.HasAlpha(picture.Dots);
        var format = target.Image ?? Formats.ForKeeping(picture.Container, alpha);
        var notes = new List<string>();
        if (target.KeepsFormat && picture.Container != Guid.Empty && format.ContainerFormat != picture.Container)
            notes.Add(Tr($"saved as {format.Name}, because Windows cannot write this kind well"));
        if (picture.FrameCount > 1) notes.Add(Tr($"first frame of {picture.FrameCount}"));

        // Windows fills what is missing with grey and says nothing about it.
        if (!picture.Details.IsWhole) notes.Add(Tr("the file breaks off, so part of the picture may be missing"));

        using var finished = PictureMaker.Make(picture, steps, plan, onWhite: format.ContainerFormat == Formats.Jpeg,
            Formats.KeepsProfile(format.ContainerFormat), isOften: steps.MostBytes > 0, stop);

        var kept = KeptNotes.For(picture, format, plan.Width, plan.Height, withoutDetails: steps.RemoveDetails);
        var (width, height) = (plan.Width, plan.Height);
        string saved;

        if (steps.MostBytes > 0)
        {
            using var trial = new MemoryStream();
            var fit = SizeSearch.Find(finished.Dots, format, steps.MostBytes, options.Quality, steps.MayShrink, (dots, quality) =>
            {
                trial.SetLength(0);
                PictureMaker.Write(trial, dots, finished.Profile, format, quality, kept);
                return trial.ToArray();
            }, stop);

            (width, height) = (fit.Width, fit.Height);
            saved = OutputFile.Save(folder, stem, format.Extension, to => { to.Write(fit.Bytes); Check(to, steps); }, stop);
            notes.Insert(0, format.HasQuality ? Tr($"{FileSize.Of(fit.Bytes.Length)}, quality {fit.Quality}") : FileSize.Of(fit.Bytes.Length));
        }
        else
        {
            saved = OutputFile.Save(folder, stem, format.Extension, to =>
            {
                PictureMaker.Write(to, finished.Dots, finished.Profile, format, options.Quality, kept);
                Check(to, steps);
            }, stop);
        }

        if (steps.RemoveDetails) notes.Add(Wording.Removed(picture.Details));
        return ConvertOutcome.Success(source, saved, width, height, string.Join("; ", notes));
    }

    /// <summary>
    /// When nothing about the picture itself changes, the best quality is no saving at all: the
    /// file is copied, without the private parts if they are not wanted. Null when that will not do.
    /// </summary>
    private static ConvertOutcome? AsItIs(
        Picture picture, PicturePlan plan, string source, string folder, string stem, PictureSteps steps, CancellationToken stop)
    {
        if (picture.Parts is not { } parts || plan.Crops || plan.Resizes || steps.Turn != Turn.None || steps.Mark is not null) return null;
        if (!parts.IsWhole || (steps.RemoveDetails && !DetailRemover.Can(parts))) return null;

        if (steps.MostBytes > 0 && !steps.RemoveDetails && picture.File.Length > steps.MostBytes) return null;

        // Only the head has been read so far. A picture that breaks off or is damaged inside is
        // found by decoding it, a few rows at a time, into something the size of a stamp.
        DecodesOrThrows(picture);

        var length = 0L;
        try
        {
            var saved = OutputFile.Save(folder, stem, Path.GetExtension(source).ToLowerInvariant(), to =>
            {
                if (steps.RemoveDetails) DetailRemover.Copy(picture.File, to, parts, picture.Details);
                else
                {
                    picture.File.Position = 0;
                    picture.File.CopyTo(to);
                }

                length = to.Length;
                if (steps.MostBytes > 0 && length > steps.MostBytes) throw new StillTooBigException();
                Check(to, steps);
            }, stop);

            var notes = new List<string>();
            if (steps.MostBytes > 0) notes.Add(FileSize.Of(length));
            notes.Add(steps.RemoveDetails ? Wording.Removed(picture.Details) : Tr("copied as it was, because nothing had to change"));
            return ConvertOutcome.Success(source, saved, plan.Width, plan.Height, string.Join("; ", notes));
        }
        catch (StillTooBigException)
        {
            return null;
        }
    }

    internal static void DecodesOrThrows(Picture picture)
    {
        var dots = picture.Dots;
        var scale = Math.Min(1, 32.0 / Math.Max(dots.PixelWidth, dots.PixelHeight));
        Pixels.From(Colours.Resized(Colours.Workable(dots), (int)Math.Max(1, dots.PixelWidth * scale), (int)Math.Max(1, dots.PixelHeight * scale))).Dispose();
    }

    /// <summary>
    /// Somebody is going to put the picture on the internet because this said it was clean. So the
    /// new file is read back, by the same reader that made the list, before it is given its name.
    /// </summary>
    private static void Check(FileStream made, PictureSteps steps)
    {
        if (!steps.RemoveDetails) return;

        made.Flush();
        var left = PictureDetails.Read(made);
        if (left.Found.Count > 0)
            throw new NotDoneException(Tr($"not saved, because these would still have been in it: {Wording.Kinds(left)}"));
    }

    private sealed class StillTooBigException : Exception;
}
