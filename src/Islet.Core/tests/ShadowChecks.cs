// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using static Islet.Core.Tests.Checks;

namespace Islet.Core.Tests;

/// <summary>
/// <see cref="ShadowedShortcuts"/>: the advice Islet gives about a hot key that
/// will be taken away from another program.
///
/// <para>Most of what this table asserts is a judgement about other people's
/// software, which no test can settle. What a test can do is make sure the lookup
/// answers at all, answers only for the combinations in the list, and does not
/// start matching on modifiers alone — the failure that would turn useful advice
/// into a warning under every shortcut, which users learn to ignore within a
/// day.</para>
/// </summary>
internal static class ShadowChecks
{
    private static HotKey Key(string text) =>
        HotKey.TryParse(text, out var parsed) ? parsed : throw new ArgumentException(text);

    internal static void Run()
    {
        Section("Shadowed shortcuts");

        // The four Islet itself ships on, which is why this exists at all.
        Check("Ctrl+Space is reported",
            ShadowedShortcuts.Describe(Key("Ctrl+Space")) is not null);
        Check("Ctrl+Shift+V is reported",
            ShadowedShortcuts.Describe(Key("Ctrl+Shift+V")) is not null);
        Check("Ctrl+Shift+Space is reported",
            ShadowedShortcuts.Describe(Key("Ctrl+Shift+Space")) is not null);
        Check("Ctrl+Alt+Left is reported",
            ShadowedShortcuts.Describe(Key("Ctrl+Alt+Left")) is not null);

        // Ctrl+Space carries the input-mode switch as well as completion, and
        // that is the half somebody typing Chinese would miss first.
        var space = ShadowedShortcuts.Describe(Key("Ctrl+Space")) ?? "";
        Check("Ctrl+Space mentions more than code completion",
            space.Contains("Chinese", StringComparison.OrdinalIgnoreCase),
            space);

        // The combinations Islet uses that ought to stay silent. A table that
        // warned about these would be telling the user their own app is wrong.
        foreach (var quiet in new[] { "Ctrl+Alt+C", "Ctrl+Alt+W", "Ctrl+Alt+D", "Ctrl+Alt+5" })
        {
            Check($"{quiet} is left alone",
                ShadowedShortcuts.Describe(Key(quiet)) is null,
                ShadowedShortcuts.Describe(Key(quiet)));
        }

        // Ctrl+Alt+N used to sit in that list, on the belief that Islet's scratchpad
        // held it. It never did: the shelf and the scratchpad ship with no key at all.
        // What does hold it is NVDA, and losing it costs more than an inconvenience,
        // so the table must warn rather than stay quiet.
        var nvda = ShadowedShortcuts.Describe(Key("Ctrl+Alt+N")) ?? "";
        Check("Ctrl+Alt+N is flagged", nvda.Length > 0, "the table says nothing about it");
        Check("and says it is a screen reader",
            nvda.Contains("NVDA", StringComparison.Ordinal), nvda);

        // Modifiers alone must not match. If the lookup ever compared only the
        // modifier flags, every Ctrl+Shift+<anything> would be flagged and the
        // advice would become noise.
        Check("an unused key with the same modifiers says nothing",
            ShadowedShortcuts.Describe(Key("Ctrl+Shift+F9")) is null);
        Check("the key alone with the wrong modifiers says nothing",
            ShadowedShortcuts.Describe(Key("Alt+Space")) is null);

        // An empty binding is not a shadow of anything.
        Check("an empty shortcut says nothing",
            ShadowedShortcuts.Describe(default) is null);

        // Every entry has to round-trip: a typo in the table would otherwise
        // leave an entry that can never be matched by a key the user records.
        var unreachable = 0;
        foreach (var known in ShadowedShortcuts.Known)
        {
            if (ShadowedShortcuts.Describe(known) is null) unreachable++;
        }

        Check("every entry in the table can be found",
            unreachable == 0,
            $"{unreachable} of {ShadowedShortcuts.Known.Count} unreachable");

        // No duplicates: two rows for one combination means the second is dead
        // and whoever wrote it believed otherwise.
        var distinct = new HashSet<HotKey>(ShadowedShortcuts.Known);
        Check("no combination appears twice",
            distinct.Count == ShadowedShortcuts.Known.Count,
            $"{ShadowedShortcuts.Known.Count} rows, {distinct.Count} distinct");

        // The sentence shown to the user has to read as a sentence.
        var warning = ShadowedShortcuts.Warning(Key("Ctrl+Shift+V")) ?? "";
        Check("the warning ends in a full stop", warning.EndsWith('.'), warning);
        Check("the warning names what uses it",
            warning.Contains("plain text", StringComparison.OrdinalIgnoreCase), warning);
        Check("no warning for a free combination",
            ShadowedShortcuts.Warning(Key("Ctrl+Alt+C")) is null);

        // The guard this whole exercise exists for. Four of Islet's own defaults
        // sat on keys other programs use, and nothing caught it, because every
        // check asked "does it register" and Windows always said yes.
        //
        // Costs three project references for the Core checks to see these. Worth
        // it: a default is chosen once, by somebody reasoning about what is free,
        // and reasoning is exactly what got it wrong last time.
        Section("Nothing Islet ships shadows another program");

        void NotShadowed(string what, HotKey key)
        {
            var used = ShadowedShortcuts.Describe(key);
            Check($"{what} ({key}) is free", used is null, used);
        }

        NotShadowed("the command palette",
            HotKey.TryParse(new Islet.Modules.Palette.PaletteSettings().Shortcut, out var pal)
                ? pal : default);

        NotShadowed("clipboard history",
            HotKey.TryParse(new Islet.Modules.Clipboard.ClipboardOptions().Hotkey, out var clip)
                ? clip : default);

        NotShadowed("the radial menu", Islet.Modules.Radial.RadialModule.DefaultShortcut);

        // WPF's ModifierKeys and HotKeyModifiers carry the same bit values --
        // both are what RegisterHotKey wants -- so the cast is exact rather than
        // a convenient coincidence.
        foreach (var (position, shortcut) in Islet.Modules.Snap.SnapOptions.Defaults)
        {
            if (!shortcut.IsBound) continue;
            NotShadowed($"snap {position}", new HotKey(
                (HotKeyModifiers)(int)shortcut.Modifiers,
                (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(shortcut.Key)));
        }

        // Added after the fact, and that is the point worth recording: the first
        // version of this guard checked four modules because four were the ones
        // noticed by hand, and tray-tidy -- sitting on Ctrl+Shift+H, which is
        // replace-across-files in VS Code -- sailed through green. A guard only
        // covers what it is pointed at, so the gap was in the reference list, not
        // in the table.
        NotShadowed("tray tidy",
            HotKey.TryParse(new Islet.Modules.TrayTidy.TrayTidyOptions().Hotkey, out var tray)
                ? tray : default);
    }
}
