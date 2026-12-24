// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// Puts sound where it belongs in time.
///
/// A sound device has a clock of its own, and it is not the computer's: a few parts in a
/// hundred thousand, which is a fifth of a second in an hour. Laid end to end, its samples
/// slowly leave the picture behind. Every packet comes with the time it was taken, so the
/// difference is known, and it is made up by stretching or squeezing the sound by a few
/// parts in ten thousand, which cannot be heard. A real gap is filled with silence instead:
/// the speakers send nothing at all while nothing is playing.
/// </summary>
internal sealed class SoundTimeline
{
    /// <summary>Further out than this is a gap, or a device that has been replaced, and not a slow clock.</summary>
    internal const int Jump = Mp4Writer.SoundRate * 6 / 100;

    /// <summary>The most the speed is changed by.</summary>
    internal const double MostStretch = 0.003;

    /// <summary>Left and right in turn. The first is at <see cref="_start"/>.</summary>
    private float[] _data = new float[Mp4Writer.SoundRate * 2];
    private long _start;
    private int _frames;
    private bool _any;
    private double _late;
    private float[] _stretched = [];

    /// <summary>How far, in samples, the sound was last found from where it should be.</summary>
    internal double Late => _late;

    private long End => _start + _frames;

    /// <summary>Adds a packet that was taken at a moment, counted in samples from the beginning.</summary>
    internal void Add(double at, ReadOnlySpan<float> sound)
    {
        var frames = sound.Length / 2;
        if (frames == 0) return;

        var error = at - End;
        if (!_any || Math.Abs(error) > Jump)
        {
            _any = true;
            _late = 0;
            var gap = (long)Math.Round(error);
            if (gap >= 0)
            {
                Append((int)Math.Min(gap, int.MaxValue / 8), default);
            }
            else
            {
                // It overlaps what is there already, or was asked for before it came.
                var skip = (int)Math.Min(-gap, frames);
                sound = sound[(skip * 2)..];
                frames -= skip;
            }

            Append(frames, sound);
            return;
        }

        // Packets are stamped a little unevenly. The average is the clock.
        _late += (error - _late) * 0.05;
        var wanted = frames + Math.Clamp(_late * 0.02, -frames * MostStretch, frames * MostStretch);
        _owed += wanted - frames;
        var whole = (int)Math.Truncate(_owed);
        _owed -= whole;

        Append(frames + whole, whole == 0 ? sound : Stretch(sound, frames, frames + whole));
    }

    private double _owed;

    private ReadOnlySpan<float> Stretch(ReadOnlySpan<float> sound, int from, int to)
    {
        if (_stretched.Length < to * 2) _stretched = new float[to * 2];
        var step = to > 1 ? (from - 1.0) / (to - 1) : 0;

        for (var i = 0; i < to; i++)
        {
            var place = i * step;
            var left = Math.Min((int)place, from - 1);
            var right = Math.Min(left + 1, from - 1);
            var part = (float)(place - left);
            _stretched[i * 2] = sound[left * 2] + ((sound[right * 2] - sound[left * 2]) * part);
            _stretched[(i * 2) + 1] = sound[(left * 2) + 1] + ((sound[(right * 2) + 1] - sound[(left * 2) + 1]) * part);
        }

        return _stretched.AsSpan(0, to * 2);
    }

    private void Append(int frames, ReadOnlySpan<float> sound)
    {
        var need = (_frames + frames) * 2;
        if (need > _data.Length) Array.Resize(ref _data, Math.Max(need, _data.Length * 2));

        var room = _data.AsSpan(_frames * 2, frames * 2);
        if (sound.IsEmpty) room.Clear();
        else sound[..(frames * 2)].CopyTo(room);
        _frames += frames;
    }

    /// <summary>Adds what there is from a moment on to a mix, and forgets everything up to its end.</summary>
    internal void MixInto(long from, Span<float> mix)
    {
        var frames = mix.Length / 2;

        for (var i = 0; i < frames; i++)
        {
            var at = from + i - _start;
            if (at < 0) continue;
            if (at >= _frames) break;
            mix[i * 2] += _data[at * 2];
            mix[(i * 2) + 1] += _data[(at * 2) + 1];
        }

        var gone = (int)Math.Clamp(from + frames - _start, 0, _frames);
        if (gone > 0)
        {
            Array.Copy(_data, gone * 2, _data, 0, (_frames - gone) * 2);
            _frames -= gone;
            _start += gone;
        }

        // Nothing has come, so what comes next is later than this.
        if (_frames == 0 && _start < from + frames) _start = from + frames;
    }

    /// <summary>Two together can be louder than there is room for.</summary>
    internal static void ToSixteenBit(ReadOnlySpan<float> mix, Span<short> into)
    {
        for (var i = 0; i < mix.Length; i++) into[i] = (short)Math.Clamp(MathF.Round(mix[i] * 32767f), -32768f, 32767f);
    }
}
