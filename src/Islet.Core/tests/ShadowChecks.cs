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
        foreach (var quiet in new[] { "Ctrl+Alt+C", "Ctrl+Alt+W", "Ctrl+Alt+D", "Ctrl+Alt+N", "Ctrl+Alt+5" })
        {
            Check($"{quiet} is left alone",
                ShadowedShortcuts.Describe(Key(quiet)) is null,
                ShadowedShortcuts.Describe(Key(quiet)));
        }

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
    }
}
