// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Dictation.Worker;

/// <summary>
/// Where to cut long speech. The engine's memory grows with the length of what it is given,
/// to 1.6 GB for four minutes, so it gets pieces, cut where the speaker paused.
/// </summary>
internal static class Pieces
{
    internal const int Shortest = 20 * Frames.SampleRate;
    internal const int Longest = 40 * Frames.SampleRate;

    /// <summary>A fifth of a second: longer than the gaps inside a word, shorter than those between sentences.</summary>
    private const int Pause = Frames.SampleRate / 5;

    private const int Step = Frames.SampleRate / 50;

    /// <summary>
    /// How much to take from the front: the middle of the quietest moment between twenty and
    /// forty seconds in, or all of it when there is no more than one piece.
    /// </summary>
    internal static int Next(ReadOnlySpan<short> sound)
    {
        if (sound.Length <= Longest) return sound.Length;

        var (best, quietest) = (Longest, long.MaxValue);
        for (var at = Shortest; at + Pause <= Longest; at += Step)
        {
            var loud = 0L;
            foreach (var sample in sound.Slice(at, Pause)) loud += Math.Abs((int)sample);
            if (loud > quietest) continue;
            (best, quietest) = (at + (Pause / 2), loud);
        }

        return best;
    }
}
