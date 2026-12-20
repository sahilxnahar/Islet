// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using Windows.Media.Control;

namespace Islet.Core;

public enum PlaybackState
{
    Nothing = 0,
    Playing = 1,
    Paused = 2,
}

public readonly record struct Track(
    PlaybackState State,
    string Title,
    string Artist,
    string AppId)
{
    public static Track Nothing { get; } = new(PlaybackState.Nothing, "", "", "");

    public bool HasTrack => State != PlaybackState.Nothing && !string.IsNullOrWhiteSpace(Title);
}

/// <summary>
/// How far through the current track the player says it is.
///
/// Three values rather than one, because a player does not publish a position that
/// ticks: it publishes a position and the moment that position was true, and then
/// says nothing until something happens. Anything wanting a second hand has to carry
/// the clock itself, which is what <see cref="UpdatedAt"/> is for.
///
/// All three are exactly what Windows returned. Nothing here is clamped, corrected
/// or extrapolated — that is a decision, and decisions belong where they can be
/// checked rather than inside a reader.
/// </summary>
public readonly record struct TrackTime(TimeSpan Start, TimeSpan Position, TimeSpan End, DateTimeOffset UpdatedAt)
{
    public static TrackTime Unknown { get; }

    /// <summary>True when the player published a length, which a live stream does not.</summary>
    public bool HasLength => End > Start;
}

/// <summary>
/// Whatever is playing, from whatever is playing it.
///
/// Windows has had a system-wide media session since version 2004 — it is what the
/// volume flyout and the headset buttons talk to — and Spotify, Chrome, Edge,
/// Firefox, VLC, Groove and the rest all register with it. So this needs no per-app
/// integration and no scraping: one API, every player.
///
/// Every public member here is safe to call on any supported Windows. The WinRT
/// calls live in private methods behind <see cref="IsSupported"/>, which carries
/// SupportedOSPlatformGuard so the compiler can see the check and callers never have
/// to think about it. On Windows 10 1809 or 1903 this simply reports nothing playing.
/// </summary>
public static class NowPlaying
{
    [SupportedOSPlatformGuard("windows10.0.19041.0")]
    public static bool IsSupported { get; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    private static GlobalSystemMediaTransportControlsSessionManager? _manager;
    private static bool _tried;

    /// <summary>
    /// Fetching the session manager is asynchronous and takes a moment, so it is
    /// done once and cached. Failure is remembered too: if this machine cannot do it,
    /// there is no point asking again every second.
    /// </summary>
    public static Task<bool> InitialiseAsync()
    {
        if (!IsSupported)
        {
            Log.Write($"Now playing needs Windows 10 2004; this is {WindowsVersion.Describe()}");
            return Task.FromResult(false);
        }

        return InitialiseCoreAsync();
    }

    /// <summary>The current track, or <see cref="Track.Nothing"/>. Never throws.</summary>
    public static Track Read() => IsSupported ? ReadCore() : Track.Nothing;

    /// <summary>
    /// Where the current session says it is in the track, or
    /// <see cref="TrackTime.Unknown"/>. Never throws.
    ///
    /// Separate from <see cref="Read"/> because the two are wanted at different
    /// rates and because the timeline, unlike the title, costs nothing: it is a
    /// synchronous read of three numbers the session already holds, with no
    /// asynchronous properties call behind it.
    /// </summary>
    public static TrackTime ReadTime() => IsSupported ? ReadTimeCore() : TrackTime.Unknown;

    public static void TogglePlayPause()
    {
        if (IsSupported) Command(static s => s.TryTogglePlayPauseAsync());
    }

    public static void Next()
    {
        if (IsSupported) Command(static s => s.TrySkipNextAsync());
    }

    public static void Previous()
    {
        if (IsSupported) Command(static s => s.TrySkipPreviousAsync());
    }

    // ------------------------------------------------------------------

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<bool> InitialiseCoreAsync()
    {
        if (_tried) return _manager is not null;
        _tried = true;

        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            Log.Write(_manager is null ? "No media session manager" : "Now playing ready");
            return _manager is not null;
        }
        catch (Exception ex)
        {
            Log.Write($"Now playing unavailable: {ex.Message}");
            return false;
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    [SuppressMessage("Reliability", "CA2000", Justification = "WinRT session objects are not owned by this caller.")]
    private static Track ReadCore()
    {
        if (_manager is null) return Track.Nothing;

        try
        {
            var session = _manager.GetCurrentSession();
            if (session is null) return Track.Nothing;

            var playback = session.GetPlaybackInfo();
            var state = playback?.PlaybackStatus switch
            {
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => PlaybackState.Playing,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => PlaybackState.Paused,
                _ => PlaybackState.Nothing,
            };

            if (state == PlaybackState.Nothing) return Track.Nothing;

            // The properties call is asynchronous but resolves from a local cache, so
            // waiting costs microseconds rather than a round trip. The timeout is
            // there for the player that has wedged itself.
            var task = session.TryGetMediaPropertiesAsync().AsTask();
            if (!task.Wait(TimeSpan.FromMilliseconds(250))) return Track.Nothing;

            var media = task.Result;
            if (media is null) return Track.Nothing;

            return new Track(
                state,
                media.Title ?? "",
                media.Artist ?? "",
                session.SourceAppUserModelId ?? "");
        }
        catch (Exception ex)
        {
            Log.Write($"Could not read the current track: {ex.Message}");
            return Track.Nothing;
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    [SuppressMessage("Reliability", "CA2000", Justification = "WinRT session objects are not owned by this caller.")]
    private static TrackTime ReadTimeCore()
    {
        if (_manager is null) return TrackTime.Unknown;

        try
        {
            var session = _manager.GetCurrentSession();
            var timeline = session?.GetTimelineProperties();
            if (timeline is null) return TrackTime.Unknown;

            return new TrackTime(
                timeline.StartTime,
                timeline.Position,
                timeline.EndTime,
                timeline.LastUpdatedTime);
        }
        catch (Exception ex)
        {
            Log.Write($"Could not read the track position: {ex.Message}");
            return TrackTime.Unknown;
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static void Command(
        Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> action)
    {
        try
        {
            var session = _manager?.GetCurrentSession();
            if (session is null) return;

            // Fire and forget on purpose: the island must not block its UI thread
            // waiting for Spotify to decide it has skipped a track.
            _ = action(session).AsTask();
        }
        catch (Exception ex)
        {
            Log.Write($"Media command failed: {ex.Message}");
        }
    }
}
