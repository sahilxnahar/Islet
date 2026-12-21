// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace Islet.A11y;

/// <summary>
/// A <see cref="Slider"/> that tells a screen reader its real value instead of how
/// far along its track the thumb happens to sit.
///
/// <para><b>Why this exists.</b> A plain WPF <see cref="Slider"/> offers UI Automation
/// only the RangeValue pattern — a number, a minimum and a maximum. NVDA, given that
/// and nothing else, announces <c>(value - min) / (max - min) * 100</c> rounded to a
/// whole number. So the Alerts page, whose processor threshold runs 50 to 100 and was
/// set to 90, said <b>"Processor threshold, percent, slider, 80"</b>. The ring in the
/// Radial menu has eight slots and said <b>fifty-six</b>. Every slider in the suite was
/// announcing a wrong number, and because the names had been carefully given units —
/// percent, degrees Celsius, gigabytes — the wrong number arrived wearing a plausible
/// unit and there was nothing in the announcement to suggest it was not the setting.
/// This is worse than an unnamed control: an unnamed control tells you it knows
/// nothing, and this one lies with a straight face.</para>
///
/// <para><b>What fixes it.</b> NVDA prefers the Value pattern over RangeValue when a
/// control offers both — measured, not assumed, with two sliders side by side carrying
/// the same value: the one with a Value pattern was read correctly and the one without
/// was not. So this peer adds Value on top of the RangeValue the base peer already
/// provides. Nothing about the control changes on screen, and the keyboard behaviour
/// (arrows, Page Up and Down) is the base <see cref="Slider"/>'s.</para>
///
/// <para><b>The unit is not passed in.</b> It is read off the end of the control's own
/// automation name — everything after the final comma, so <c>"Temperature threshold,
/// degrees Celsius"</c> speaks <c>"93 degrees Celsius"</c>. A name with no comma, such
/// as <c>"Number of slots in the ring"</c>, speaks the bare number, which is right for
/// a count. Taking the unit from the name rather than from a second argument is the
/// same reasoning that puts <c>LabeledBy</c> ahead of a copied string elsewhere in this
/// suite: there is one place to change and the two cannot drift apart.</para>
///
/// <para>The unit is deliberately said twice on focus — once from the name, once from
/// the value — giving <c>"Processor threshold, percent, slider, 90 percent"</c>. That
/// is one redundant word when you arrive at the control, and it buys an announcement
/// that stands on its own every time you press an arrow key, which is when somebody
/// setting a threshold is actually listening. Leaving the unit in the name also means
/// no information is lost to a screen reader that reads RangeValue instead.</para>
/// </summary>
public class SpokenValueSlider : Slider
{
    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new SpokenValueSliderPeer(this);

    /// <summary>
    /// The unit this slider speaks: whatever follows the last comma in its automation
    /// name, or an empty string when the name has no comma or no name is set.
    /// </summary>
    internal string SpokenUnit
    {
        get
        {
            var name = AutomationProperties.GetName(this);
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var comma = name.LastIndexOf(',');
            if (comma < 0) return string.Empty;

            var unit = name[(comma + 1)..].Trim();

            // Some names read "Height of the bar, in pixels", which is right where the
            // clause follows the label and wrong where it follows a number: "31 in
            // pixels". The preposition belongs to the name, not to the unit.
            return unit.StartsWith("in ", StringComparison.OrdinalIgnoreCase)
                ? unit[3..].Trim()
                : unit;
        }
    }

    /// <inheritdoc/>
    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);

        // The base peer raises a RangeValue change; a listener reading the Value
        // pattern needs to be told as well, or it announces a stale number.
        if (!AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged)) return;
        if (UIElementAutomationPeer.FromElement(this) is not SpokenValueSliderPeer peer) return;
        peer.RaisePropertyChangedEvent(
            ValuePatternIdentifiers.ValueProperty,
            SpokenValueSliderPeer.Format(oldValue, SpokenUnit),
            SpokenValueSliderPeer.Format(newValue, SpokenUnit));
    }
}

/// <summary>
/// The peer behind <see cref="SpokenValueSlider"/>: everything a slider peer normally
/// does, plus the Value pattern that carries the real number and its unit.
/// </summary>
public class SpokenValueSliderPeer : SliderAutomationPeer, IValueProvider
{
    /// <summary>Creates the peer for <paramref name="owner"/>.</summary>
    public SpokenValueSliderPeer(SpokenValueSlider owner) : base(owner)
    {
    }

    /// <summary>
    /// False. The value really can be changed — through the arrow keys, and through
    /// <see cref="SetValue"/>. Claiming otherwise makes a screen reader announce the
    /// control as read only, which it is not.
    /// </summary>
    public bool IsReadOnly => false;

    /// <summary>The slider's value, with its unit: <c>"90 percent"</c>.</summary>
    public string Value
    {
        get
        {
            var slider = (SpokenValueSlider)Owner;
            return Format(slider.Value, slider.SpokenUnit);
        }
    }

    /// <summary>
    /// Sets the value from text, for a screen reader that offers to type one. Anything
    /// that is not a number, or is outside the slider's range, is ignored rather than
    /// throwing: a stray keystroke should not take the application down.
    /// </summary>
    /// <param name="value">The text to read a number from.</param>
    public void SetValue(string value)
    {
        var slider = (SpokenValueSlider)Owner;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed) &&
            !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
        {
            return;
        }

        if (parsed < slider.Minimum || parsed > slider.Maximum) return;
        slider.Value = parsed;
    }

    /// <inheritdoc/>
    public override object GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

    /// <summary>Formats <paramref name="value"/> for speech, with <paramref name="unit"/> when there is one.</summary>
    /// <param name="value">The slider's value.</param>
    /// <param name="unit">The unit to say after it, or an empty string.</param>
    /// <returns>The text a screen reader announces.</returns>
    internal static string Format(double value, string unit)
    {
        var number = value.ToString("0.##", CultureInfo.CurrentCulture);
        return string.IsNullOrEmpty(unit) ? number : number + " " + unit;
    }
}
