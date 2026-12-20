// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Turns a stream of peak levels into a small row of bars that reads as music.
///
/// <para>
/// <b>These are not frequency bands.</b> The meter behind them gives one number for
/// the whole output and nothing else, so there is no spectrum to show and drawing
/// one would be a picture of data that was never measured. What the bars are is a
/// second of the level, left to right: the rightmost bar is now, each one to its
/// left is 150 ms earlier, and the whole row scrolls. That is a real quantity,
/// drawn honestly, and it happens to move the way an equaliser does because music
/// is loud and quiet in a pattern.
/// </para>
///
/// <para>
/// Four things stand between the raw peak and the screen, and the bars look like
/// noise without any one of them:
/// </para>
/// <list type="number">
///   <item>
///     <b>Decibels.</b> The peak is a linear amplitude, and hearing is not linear.
///     A track at a comfortable volume spends most of its life under 0.2 on a
///     linear scale, so linear bars sit flat along the bottom and spike. Mapped
///     through 20·log₁₀ against a 60 dB floor, the same track uses the whole height.
///   </item>
///   <item>
///     <b>Automatic gain.</b> Tracks differ in loudness by more than 20 dB, and the
///     system volume slider moves the meter too — measured on this machine, the
///     peak from one tone fell from 0.29 to 0.05 between full volume and 5%. A
///     slowly decaying ceiling keeps a quiet track using the same height as a loud
///     one. The ceiling has a floor of its own, or silence would be amplified into
///     a light show.
///   </item>
///   <item>
///     <b>Attack and decay.</b> Rising quickly and falling slowly is what makes a
///     meter look like a meter rather than a flicker. Symmetric smoothing either
///     misses the beat or smears it.
///   </item>
///   <item>
///     <b>Time across the row.</b> Seven bars all showing the same instant is one
///     bar drawn seven times. Spreading a second of history across them is what
///     makes the row look alive.
///   </item>
/// </list>
///
/// <para>
/// All of it is arithmetic over a sequence of numbers, with no clock and no COM, so
/// every one of those four can be checked against a made-up signal rather than
/// against whatever happens to be playing.
/// </para>
/// </summary>
internal sealed class LevelBars
{
    /// <summary>How many bars. Seven is wide enough to show a beat travelling.</summary>
    internal const int Count = 7;

    /// <summary>Quieter than this is silence. 60 dB below full scale.</summary>
    private const double FloorDb = -60;

    /// <summary>The ceiling never drops below this, so silence stays silent.</summary>
    private const double LowestCeiling = 0.22;

    /// <summary>
    /// The rate the four numbers below were tuned at. Everything is rescaled from
    /// it, so a row running at ten a second behaves the same as one at twenty —
    /// rises and falls over the same number of <i>seconds</i>, not the same number
    /// of ticks. Without that the frame rate silently becomes a second tuning knob,
    /// and halving it to save CPU makes the bars sluggish for a reason nobody
    /// looking at the code would connect to the frame rate.
    /// </summary>
    private const double ReferenceHertz = 20;

    private const double ReferenceAttack = 0.55;
    private const double ReferenceDecay = 0.16;
    private const double ReferenceCeilingDecay = 0.004;

    private readonly double[] _history;
    private readonly double[] _heights = new double[Count];

    private readonly int _stride;
    private readonly double _attack;
    private readonly double _decay;
    private readonly double _ceilingDecay;

    private int _next;
    private double _smoothed;
    private double _ceiling = LowestCeiling;

    /// <param name="hertz">
    /// How often <see cref="Push"/> will be called, per second. It is not a
    /// decoration on the constructor: everything with a time constant in it is
    /// derived from it.
    /// </param>
    internal LevelBars(int hertz = (int)ReferenceHertz)
    {
        hertz = Math.Clamp(hertz, 4, 60);

        // How many reference ticks one real tick is worth. A smoothing coefficient
        // compounds, so it is rescaled through a power rather than multiplied:
        // applying 0.55 once over a double-length tick is not the same as applying
        // it twice.
        var span = ReferenceHertz / hertz;

        _attack = 1 - Math.Pow(1 - ReferenceAttack, span);
        _decay = 1 - Math.Pow(1 - ReferenceDecay, span);

        // The ceiling falls linearly rather than compounding, so this one scales.
        _ceilingDecay = ReferenceCeilingDecay * span;

        // Seven bars across about a second of history, whatever the rate. Six gaps
        // between seven bars, so the divisor is Count - 1 and not Count.
        _stride = Math.Max(1, (int)Math.Round(hertz / (double)(Count - 1)));
        _history = new double[Count * _stride];
    }

    /// <summary>
    /// How long the row covers, left edge to right. Roughly a second at any rate,
    /// and a whole tick coarser or finer at some of them.
    /// </summary>
    internal TimeSpan Span(int hertz) => TimeSpan.FromSeconds((Count - 1) * _stride / (double)hertz);

    /// <summary>
    /// How many readings in a row have been exactly zero. The window uses it to
    /// notice a meter that has stopped following the default output device, which
    /// does not fail — it goes on answering zero from a device nobody is listening
    /// to, and that is indistinguishable from silence except by how long it lasts.
    /// </summary>
    internal int SilentTicks { get; private set; }

    /// <summary>
    /// Starts the silence count again without touching the bars, for after the
    /// caller has acted on it. <see cref="Reset"/> would clear the row as well,
    /// which would make a reopened meter look like a glitch.
    /// </summary>
    internal void ClearSilence() => SilentTicks = 0;

    /// <summary>The bar heights, 0 to 1, oldest first. The same array every call.</summary>
    internal IReadOnlyList<double> Heights => _heights;

    /// <summary>
    /// Feeds in one reading and moves the bars on by one tick.
    /// </summary>
    /// <param name="peak">
    /// The peak from the meter, 0 to 1, or null when there is no meter. Null fades
    /// the bars out rather than dropping them to nothing, so a meter that comes and
    /// goes does not make the row flash.
    /// </param>
    internal void Push(float? peak)
    {
        if (peak is null)
        {
            SilentTicks = 0;
            Advance(0);
            return;
        }

        SilentTicks = peak.Value == 0f ? SilentTicks + 1 : 0;

        Advance(Loudness(peak.Value));
    }

    /// <summary>Back to silence, for when the bars are put away and brought back.</summary>
    internal void Reset()
    {
        Array.Clear(_history);
        Array.Clear(_heights);
        _next = 0;
        _smoothed = 0;
        _ceiling = LowestCeiling;
        SilentTicks = 0;
    }

    /// <summary>
    /// A linear peak on a scale the ear would recognise: 0 at 60 dB down, 1 at full
    /// scale.
    /// </summary>
    internal static double Loudness(double peak)
    {
        if (peak <= 0) return 0;

        var db = 20 * Math.Log10(peak);
        if (db <= FloorDb) return 0;
        return db >= 0 ? 1 : 1 - (db / FloorDb);
    }

    private void Advance(double loudness)
    {
        // The ceiling follows the loudest thing heard lately and gives ground
        // slowly. Rising to meet a new peak at once rather than easing up matters:
        // easing up means the first second of a louder track clips flat.
        _ceiling = Math.Max(LowestCeiling, Math.Max(loudness, _ceiling - _ceilingDecay));

        var gained = Math.Clamp(loudness / _ceiling, 0, 1);

        _smoothed += (gained - _smoothed) * (gained > _smoothed ? _attack : _decay);

        _history[_next] = _smoothed;
        _next = (_next + 1) % _history.Length;

        // Oldest on the left, newest on the right, so the row scrolls the way
        // written text does.
        for (var bar = 0; bar < Count; bar++)
        {
            var age = (Count - 1 - bar) * _stride;
            var index = (_next - 1 - age + (_history.Length * 2)) % _history.Length;
            _heights[bar] = _history[index];
        }
    }
}
