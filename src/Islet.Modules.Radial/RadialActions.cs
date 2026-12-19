// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.Palette;

namespace Islet.Modules.Radial;

/// <summary>One thing a slot can be set to, as the settings page lists them.</summary>
/// <param name="Id">The palette command's id, which is what gets saved.</param>
/// <param name="Title">Its wording as the palette has it right now.</param>
/// <param name="Glyph">Its Segoe Fluent Icons glyph.</param>
internal sealed record RadialAction(string Id, string Title, string Glyph);

/// <summary>
/// The bridge to the command palette, and the only place this module knows the
/// palette exists.
///
/// The brief for this module was that the two must never drift apart, and the way
/// to get that is to have no second list: a slot stores a palette command's id and
/// nothing else that matters. Add a command to the palette and it is offered here
/// the next time the settings page is opened. Remove one and the slot that pointed
/// at it says so instead of running something else.
///
/// What a slot does cache is a label and a glyph, and that is a real trade rather
/// than an oversight — see <see cref="RadialSlot.Label"/> for why, and what it
/// costs.
/// </summary>
internal static class RadialActions
{
    /// <summary>
    /// Everything the palette can do, as the ring can offer it.
    ///
    /// Not cheap — the palette reads the Recycle Bin's size and the TCP table while
    /// it builds this — so it is called when the settings page is opened and when
    /// something is about to be run, and never while the ring is on screen.
    /// </summary>
    internal static IReadOnlyList<RadialAction> All()
    {
        var found = new List<RadialAction>();

        foreach (var command in Commands.Build())
        {
            // Two of the palette's entries are not actions at all: they put a query
            // in its search box. There is nothing for a ring to do with those, so
            // they are left out rather than offered and then found to do nothing.
            if (RunsNothing(command.Id)) continue;

            found.Add(new RadialAction(command.Id, command.Title, command.Glyph));
        }

        return found;
    }

    /// <summary>
    /// Runs a command by id, and says what happened.
    ///
    /// Returns null when the id is no longer in the palette, which is a real case:
    /// a settings file outlives the version that wrote it.
    /// </summary>
    internal static string? Run(string? commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId)) return null;

        PaletteCommand? found = null;
        foreach (var command in Commands.Build())
        {
            if (!string.Equals(command.Id, commandId, StringComparison.Ordinal)) continue;
            found = command;
            break;
        }

        if (found is null)
        {
            Core.Log.Write($"radial: no palette command called '{commandId}' any more");
            return null;
        }

        // Confirmation is deliberately not honoured here, and the defaults are
        // chosen so that it does not need to be: nothing in the shipped ring sleeps
        // the machine or empties the Recycle Bin. A dialog in the middle of a flick
        // would undo the only thing this interaction has over a list, so anyone who
        // puts a destructive command on a slot is choosing that, and the settings
        // page says which ones those are.
        var outcome = found.Run();
        return outcome.Message;
    }

    /// <summary>
    /// True for the palette entries that only refill its own search box. They make
    /// no sense outside a window with a search box in it.
    /// </summary>
    private static bool RunsNothing(string id) =>
        string.Equals(id, "ports", StringComparison.Ordinal) ||
        string.Equals(id, "ports-all", StringComparison.Ordinal);
}
