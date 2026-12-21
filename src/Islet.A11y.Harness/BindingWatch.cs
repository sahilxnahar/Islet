// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Windows.Diagnostics;

namespace Islet.A11y.Harness;

/// <summary>
/// Collects WPF's own complaints about bindings that did not resolve.
///
/// <para>This is here because of a bug the accessibility walk turned up and
/// nothing else had. <c>WindowEntry.Subtitle</c> in the window switcher was an
/// <c>internal</c> property, and a WPF binding cannot see an internal property.
/// It does not throw and it does not show: the binding resolves to nothing and
/// the TextBlock comes up empty, so the second line of every row in the switcher
/// had been blank for as long as the switcher had existed, and a blank second
/// line looks exactly like a design choice.</para>
///
/// <para>WPF knew the whole time. It writes "BindingExpression path error" to a
/// trace source that nothing was listening to. So now something is: every window
/// the harness opens is watched, and whatever WPF says is handed back with the
/// window's handles. A binding error is a defect whether or not anybody has
/// noticed the hole it leaves, and the ones that leave a hole in a label are
/// accessibility defects exactly.</para>
/// </summary>
internal sealed class BindingWatch : TraceListener
{
    private readonly List<string> _lines = [];
    private readonly Lock _gate = new();

    private BindingWatch()
    {
    }

    /// <summary>Starts listening. Call once, before any window is built.</summary>
    internal static BindingWatch Start()
    {
        var watch = new BindingWatch();

        // Refresh first: the switch's level is read once and cached, and without
        // this it keeps whatever it had when the source was created — which is
        // Off, so nothing would ever arrive.
        PresentationTraceSources.Refresh();

        var source = PresentationTraceSources.DataBindingSource;
        source.Listeners.Add(watch);
        source.Switch.Level = SourceLevels.Error | SourceLevels.Warning;

        return watch;
    }

    /// <summary>What WPF said, one line each, deduplicated and trimmed.</summary>
    internal IReadOnlyList<string> Complaints
    {
        get
        {
            lock (_gate) { return [.. _lines.Distinct(StringComparer.Ordinal)]; }
        }
    }

    public override void Write(string? message) => Keep(message);

    public override void WriteLine(string? message) => Keep(message);

    public override void TraceEvent(
        TraceEventCache? eventCache, string source, TraceEventType eventType, int id,
        string? format, params object?[]? args)
    {
        if (eventType is not (TraceEventType.Error or TraceEventType.Warning)) return;

        Keep(format is null || args is null
            ? format
            : string.Format(CultureInfo.InvariantCulture, format, args));
    }

    public override void TraceEvent(
        TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
    {
        if (eventType is not (TraceEventType.Error or TraceEventType.Warning)) return;
        Keep(message);
    }

    private void Keep(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        var line = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (line.Length == 0) return;

        // A binding error names the property and the type, which is what makes it
        // actionable, and WPF then appends the DataItem's ToString — which on the
        // replacements list is the user's own bank details. Cut at the first
        // mention of the item, and never let the tail through.
        var cut = line.IndexOf("DataItem=", StringComparison.Ordinal);
        if (cut > 0) line = line[..cut].TrimEnd() + " [data item withheld]";

        if (line.Length > 300) line = line[..297] + "...";

        lock (_gate) { _lines.Add(line); }
    }
}
