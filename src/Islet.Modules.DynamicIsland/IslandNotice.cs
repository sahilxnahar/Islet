// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// Something the island noticed and wants to say, briefly.
///
/// Deliberately not <see cref="IslandSurface"/>. That is one slot, it is the island's
/// one public extension point, the Watch module is already in it, and its occupant
/// stays for as long as the module wants. A notice is the opposite shape: it belongs
/// to the island itself rather than to another module, it is transient, and it is
/// the collapsed pill that shows it rather than the expanded panel. Putting these
/// through the slot would have meant evicting whatever a module had put there in
/// order to say that a download finished, and giving it back afterwards — which is
/// a worse island and a worse slot.
///
/// So the island has three visual states rather than two, and the slot is untouched.
/// </summary>
internal sealed record IslandNotice(string Glyph, string Title, string Detail)
{
    /// <summary>
    /// The file this notice is about, if it is about one. What makes a notice
    /// clickable: with a path, the island offers to show it in Explorer or open it;
    /// without one, it is a readout that goes away on its own.
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>
    /// A moment to count down to. The notice stays up until then rather than for the
    /// usual few seconds, and the line under the title is the time left.
    /// </summary>
    public DateTimeOffset? CountsDownTo { get; init; }
}
