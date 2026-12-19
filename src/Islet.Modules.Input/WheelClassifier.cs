// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Input;

/// <summary>Why the classifier reached the answer it did.</summary>
internal enum WheelVerdictReason
{
    /// <summary>Nothing to go on at all.</summary>
    NoEvidence = 0,

    /// <summary>A raw-input event with the same delta, close enough in time to be the same scroll.</summary>
    DeviceMatched = 1,

    /// <summary>
    /// No exact match, but a device was producing wheel events moments ago and a
    /// scroll does not change hands mid-stream.
    /// </summary>
    DeviceRecent = 2,

    /// <summary>Raw input said nothing; decided from the shape of the deltas alone.</summary>
    DeltaShape = 3,
}

/// <summary>What the classifier made of one wheel event.</summary>
internal readonly record struct WheelVerdict(PointerKind Kind, WheelVerdictReason Reason)
{
    /// <summary>
    /// True when a device actually claimed this event, rather than its shape being
    /// guessed at. The settings page reports the proportion, because a user is
    /// entitled to know whether the feature is working off evidence or a hunch.
    /// </summary>
    public bool FromDevice => Reason is WheelVerdictReason.DeviceMatched or WheelVerdictReason.DeviceRecent;
}

/// <summary>
/// Decides whether a wheel event came from a mouse or a touchpad.
///
/// Two sources of evidence, in order of how much they are worth.
///
/// <para><b>The device, from raw input.</b> A WM_INPUT carries the handle of the
/// device that produced the event, and <see cref="PointingDevices"/> knows which
/// handles are touchpads. This is the real answer. The catch is that raw input is
/// delivered through a message queue while a low-level hook is a synchronous
/// callback, so the two are not guaranteed to be in step: see the README for what
/// the ordering measured as on real hardware. The classifier therefore matches on
/// delta within a short window, and falls back to "whichever device was scrolling
/// a moment ago", which is right because nobody switches from the wheel to the
/// trackpad between two notches of one scroll.</para>
///
/// <para><b>The shape of the deltas.</b> Only when raw input has said nothing at
/// all — no mouse registered, a Remote Desktop session, a virtual machine. A wheel
/// clicks in whole notches of 120 at human speed; a precision touchpad emits a
/// dense stream, usually of parts of a notch. It is a guess and it is labelled as
/// one.</para>
///
/// Every method here is pure or touches only this object's own fields, so the
/// checks can drive the whole thing against recorded sequences with no hardware.
/// </summary>
internal sealed class WheelClassifier
{
    /// <summary>
    /// How close in time a raw-input event has to be to count as the same scroll.
    /// Generous: the two paths through Windows are not the same length, and a wrong
    /// pairing here costs one inverted notch while too tight a window costs the
    /// device evidence altogether.
    /// </summary>
    internal const int MatchWindowMs = 80;

    /// <summary>
    /// How long one device goes on speaking for events raw input did not pair up.
    /// A second and a half: longer than any gap inside one scroll, far shorter than
    /// the time it takes to let go of a mouse and reach for a trackpad.
    /// </summary>
    internal const int StickyWindowMs = 1500;

    /// <summary>A wheel notch. Everything a mouse sends is a whole number of these.</summary>
    internal const int WheelNotch = 120;

    /// <summary>
    /// How many events in a row the shape test looks at. Four is enough to tell a
    /// touchpad's stream from a wheel and short enough to decide early in a scroll.
    /// </summary>
    internal const int ShapeRun = 4;

    /// <summary>
    /// Gaps below this, kept up over <see cref="ShapeRun"/> events, are faster than
    /// a wheel detent. Measured against the slowest plausible touchpad stream
    /// rather than the fastest wheel, so a fast flick of a wheel is still a wheel.
    /// </summary>
    internal const int ShapeFastGapMs = 25;

    private readonly record struct Observation(PointerKind Kind, int Delta, long StampMs, bool Consumed);

    private readonly Observation[] _recent = new Observation[8];
    private int _next;

    private readonly int[] _deltas = new int[ShapeRun];
    private readonly long[] _stamps = new long[ShapeRun];
    private int _shapeCount;

    private readonly Lock _gate = new();

    /// <summary>How many verdicts came from a real device, and how many in all.</summary>
    internal long FromDeviceCount { get; private set; }

    internal long TotalCount { get; private set; }

    /// <summary>
    /// Records a wheel event raw input reported. Called from the raw-input thread.
    /// </summary>
    internal void Observe(PointerKind kind, int delta, long stampMs)
    {
        lock (_gate)
        {
            _recent[_next] = new Observation(kind, delta, stampMs, false);
            _next = (_next + 1) % _recent.Length;
        }
    }

    /// <summary>
    /// Decides what produced a wheel event the hook has just been handed. Called on
    /// the hook thread, so it does no I/O and allocates nothing.
    /// </summary>
    internal WheelVerdict Classify(int delta, long stampMs)
    {
        lock (_gate)
        {
            PushShape(delta, stampMs);
            TotalCount++;

            // 1. A raw-input event with the same delta, close enough in time. Each
            //    observation is spent once: two notches of equal size in one scroll
            //    must pair with two different raw events, not twice with the same.
            var bestIndex = -1;
            var bestGap = long.MaxValue;

            for (var i = 0; i < _recent.Length; i++)
            {
                ref var candidate = ref _recent[i];
                if (candidate.StampMs == 0 || candidate.Consumed) continue;
                if (candidate.Delta != delta) continue;

                var gap = Math.Abs(stampMs - candidate.StampMs);
                if (gap > MatchWindowMs || gap >= bestGap) continue;

                bestGap = gap;
                bestIndex = i;
            }

            if (bestIndex >= 0)
            {
                var matched = _recent[bestIndex];
                _recent[bestIndex] = matched with { Consumed = true };
                FromDeviceCount++;
                return new WheelVerdict(matched.Kind, WheelVerdictReason.DeviceMatched);
            }

            // 2. Whoever was scrolling a moment ago, spent or not.
            var recentIndex = -1;
            var recentStamp = long.MinValue;

            for (var i = 0; i < _recent.Length; i++)
            {
                var candidate = _recent[i];
                if (candidate.StampMs == 0) continue;
                if (stampMs - candidate.StampMs > StickyWindowMs) continue;
                if (candidate.StampMs <= recentStamp) continue;

                recentStamp = candidate.StampMs;
                recentIndex = i;
            }

            if (recentIndex >= 0)
            {
                FromDeviceCount++;
                return new WheelVerdict(_recent[recentIndex].Kind, WheelVerdictReason.DeviceRecent);
            }

            // 3. Nothing from raw input at all. Guess, and say that it is a guess.
            var shape = ShapeVerdict();
            return shape == PointerKind.Unknown
                ? new WheelVerdict(PointerKind.Unknown, WheelVerdictReason.NoEvidence)
                : new WheelVerdict(shape, WheelVerdictReason.DeltaShape);
        }
    }

    /// <summary>Forgets everything. Used when the module stops and by the checks.</summary>
    internal void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_recent);
            Array.Clear(_deltas);
            Array.Clear(_stamps);
            _next = 0;
            _shapeCount = 0;
            FromDeviceCount = 0;
            TotalCount = 0;
        }
    }

    private void PushShape(int delta, long stampMs)
    {
        if (_shapeCount == ShapeRun)
        {
            Array.Copy(_deltas, 1, _deltas, 0, ShapeRun - 1);
            Array.Copy(_stamps, 1, _stamps, 0, ShapeRun - 1);
            _shapeCount--;
        }

        _deltas[_shapeCount] = delta;
        _stamps[_shapeCount] = stampMs;
        _shapeCount++;
    }

    /// <summary>
    /// The fallback. Two signals, either of which is enough:
    ///
    /// <list type="number">
    /// <item>A delta that is not a whole number of notches. A mouse wheel cannot
    /// produce one; a precision touchpad does it constantly.</item>
    /// <item>A sustained run of events closer together than a wheel detent. Needs
    /// the whole run, so one fast flick of a wheel does not trip it.</item>
    /// </list>
    ///
    /// Anything else is called a wheel, which is the safe way round: a touchpad
    /// wrongly inverted is obvious and switching the module off fixes it, whereas a
    /// wheel wrongly left alone looks like the feature is broken.
    /// </summary>
    internal PointerKind ShapeVerdict()
    {
        if (_shapeCount == 0) return PointerKind.Unknown;

        for (var i = 0; i < _shapeCount; i++)
        {
            if (_deltas[i] != 0 && Math.Abs(_deltas[i]) % WheelNotch != 0) return PointerKind.Touchpad;
        }

        if (_shapeCount < ShapeRun) return PointerKind.Unknown;

        for (var i = 1; i < _shapeCount; i++)
        {
            if (_stamps[i] - _stamps[i - 1] > ShapeFastGapMs) return PointerKind.Wheel;
        }

        return PointerKind.Touchpad;
    }
}
