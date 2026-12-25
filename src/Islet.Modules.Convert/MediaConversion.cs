// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Islet.Modules.Convert;

/// <summary>An audio or video format ffmpeg can be asked for.</summary>
public sealed record MediaFormat(
    string Name,
    string Extension,
    bool IsVideo,
    bool HasQuality);

/// <summary>
/// Audio and video, but only if ffmpeg is already on this machine.
///
/// Islet does not ship ffmpeg and will not fetch it. Bundling it would add tens of
/// megabytes to a suite whose whole argument is that it is small, and downloading a
/// binary at runtime is exactly the behaviour this project promises not to have. So:
/// look for it on PATH, use it if it is there, and say plainly that it is not if it
/// is not. No install button, no offer, no link.
/// </summary>
public static class MediaConversion
{
    private static readonly Lock Gate = new();
    private static string? _path;
    private static bool _searched;

    /// <summary>Full path to ffmpeg.exe, or null when the machine has none.</summary>
    public static string? FfmpegPath
    {
        get
        {
            lock (Gate)
            {
                if (!_searched)
                {
                    _path = Find();
                    _searched = true;
                    Core.Log.Write(_path is null
                        ? "convert: no ffmpeg on PATH; audio and video are off"
                        : $"convert: using ffmpeg at {_path}");
                }

                return _path;
            }
        }
    }

    public static bool IsAvailable => FfmpegPath is not null;

    /// <summary>
    /// The formats offered when ffmpeg is present. Deliberately short: these are the
    /// containers people actually ask for by name, not everything ffmpeg can muster.
    /// </summary>
    public static IReadOnlyList<MediaFormat> Formats { get; } =
    [
        new("MP3", ".mp3", IsVideo: false, HasQuality: true),
        new("M4A", ".m4a", IsVideo: false, HasQuality: true),
        new("WAV", ".wav", IsVideo: false, HasQuality: false),
        new("FLAC", ".flac", IsVideo: false, HasQuality: false),
        new("OGG", ".ogg", IsVideo: false, HasQuality: true),
        new("OPUS", ".opus", IsVideo: false, HasQuality: true),
        new("MP4", ".mp4", IsVideo: true, HasQuality: true),
        new("MKV", ".mkv", IsVideo: true, HasQuality: true),
        new("WEBM", ".webm", IsVideo: true, HasQuality: true),
        new("MOV", ".mov", IsVideo: true, HasQuality: true),
    ];

    public static ConvertOutcome Run(
        string source, MediaFormat target, ConvertOptions options, string folder, string stem, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var ffmpeg = FfmpegPath ?? throw new NotDoneException(Tr("ffmpeg is not on this computer"));
        var started = DateTime.UtcNow;

        var preferred = Path.Combine(folder, stem + target.Extension);

        // Reserve the name by creating the file here rather than letting ffmpeg pick
        // it: that is what guarantees an existing file is never overwritten. ffmpeg
        // then writes over the empty placeholder we just made, which is ours.
        string destination;
        using (var _ = ImageConversion.CreateNew(preferred, out destination))
        {
            // Closed immediately; we only wanted the name.
        }

        var info = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in Arguments(source, destination, target, options))
        {
            info.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = info };
        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null) errors.AppendLine(e.Data);
        };

        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        try
        {
            // WaitForExitAsync is the only overload that honours a token; blocking on
            // it is right here because this already runs on a worker thread.
            process.WaitForExitAsync(cancellation).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // Kill the whole tree: ffmpeg does not spawn children, but a wrapper
            // script on PATH might, and a stranded encoder pins a CPU core.
            try { process.Kill(entireProcessTree: true); } catch (Exception) { }
            TryDelete(destination);
            throw;
        }

        if (process.ExitCode != 0)
        {
            TryDelete(destination);
            throw new NotDoneException(LastMeaningfulLine(errors.ToString()));
        }

        return ConvertOutcome.Success(source, destination, 0, 0, target.Name) with { Elapsed = DateTime.UtcNow - started };
    }

    /// <summary>
    /// Map the single quality number the window offers onto whatever each encoder
    /// actually understands — a VBR level for MP3, a bitrate for AAC, a CRF for
    /// video. One slider is worth more to a person than six correct but unexplained
    /// ones.
    /// </summary>
    private static IEnumerable<string> Arguments(
        string source, string destination, MediaFormat target, ConvertOptions options)
    {
        var quality = Math.Clamp(options.Quality, 1, 100);

        yield return "-hide_banner";
        yield return "-loglevel";
        yield return "error";

        // ffmpeg reads the console for a confirmation it will never get here.
        yield return "-nostdin";
        yield return "-y";

        yield return "-i";
        yield return source;

        switch (target.Extension)
        {
            case ".mp3":
                yield return "-c:a";
                yield return "libmp3lame";
                yield return "-q:a";
                // libmp3lame counts the other way round: 0 is best, 9 is worst.
                yield return Number(9 - (quality * 9 / 100));
                break;

            case ".m4a":
                yield return "-c:a";
                yield return "aac";
                yield return "-b:a";
                yield return Number(64 + (quality * 192 / 100)) + "k";
                break;

            case ".wav":
                yield return "-c:a";
                yield return "pcm_s16le";
                break;

            case ".flac":
                yield return "-c:a";
                yield return "flac";
                break;

            case ".ogg":
                yield return "-c:a";
                yield return "libvorbis";
                yield return "-q:a";
                yield return Number(quality * 10 / 100);
                break;

            case ".opus":
                yield return "-c:a";
                yield return "libopus";
                yield return "-b:a";
                yield return Number(32 + (quality * 160 / 100)) + "k";
                break;

            case ".webm":
                yield return "-c:v";
                yield return "libvpx-vp9";
                yield return "-crf";
                yield return Number(Crf(quality));
                yield return "-b:v";
                yield return "0";
                yield return "-c:a";
                yield return "libopus";
                break;

            default:
                // MP4, MKV and MOV all take H.264 and AAC happily.
                yield return "-c:v";
                yield return "libx264";
                yield return "-crf";
                yield return Number(Crf(quality));
                yield return "-preset";
                yield return "medium";
                yield return "-c:a";
                yield return "aac";
                yield return "-b:a";
                yield return "160k";
                break;
        }

        if (target.IsVideo && (options.MaxWidth > 0 || options.MaxHeight > 0))
        {
            // "decrease" fits the picture inside both limits and keeps its shape: without it a film
            // limited both ways was squashed into the box. min() stops it enlarging a small clip,
            // and every H.264 and VP9 encoder insists on an even number.
            var width = options.MaxWidth > 0
                ? string.Create(CultureInfo.InvariantCulture, $"min(iw\\,{options.MaxWidth})")
                : "iw";
            var height = options.MaxHeight > 0
                ? string.Create(CultureInfo.InvariantCulture, $"min(ih\\,{options.MaxHeight})")
                : "ih";

            yield return "-vf";
            yield return string.Create(CultureInfo.InvariantCulture, $"scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2");
        }

        yield return destination;
    }

    /// <summary>Quality 1-100 onto an x264/VP9 CRF, where lower means better.</summary>
    private static int Crf(int quality) => 34 - (quality * 16 / 100);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string LastMeaningfulLine(string stderr)
    {
        var line = stderr
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault();

        return string.IsNullOrEmpty(line) ? Tr("ffmpeg refused the file") : line;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
            // Leaving a stray empty file behind is not worth failing over.
        }
    }

    /// <summary>
    /// Look for ffmpeg.exe the way the shell would. Only PATH: guessing at install
    /// folders would mean running a binary the user never put where we looked.
    /// </summary>
    private static string? Find()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim().Trim('"'), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry. Skip it rather than give up on the rest.
            }
        }

        return null;
    }
}
