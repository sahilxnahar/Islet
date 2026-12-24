// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Clipboard;

/// <summary>
/// Another part of Islet may have to use the clipboard for a moment and put back what was
/// there, as Text Tools does to read a selection. It says so under a name both know, since
/// neither module may depend on the other: the sequence number before it began, the one after
/// it had finished, and whether it has.
///
/// What passes through is not a copy anybody made. It goes in no history and in no order, and
/// what was there before is still what somebody copied, so auto-clear goes on counting.
/// </summary>
internal static class PassingThrough
{
    internal const string Name = "Islet.Clipboard.PassingThrough";

    internal static bool Has(uint sequence) => AppContext.GetData(Name) is uint[] { Length: 3 } own
        && sequence != own[0]
        && (own[2] == 0 || unchecked(sequence - own[0]) <= unchecked(own[1] - own[0]));

    /// <summary>True when what was on the clipboard at the first number has been put back, and is there again at the second.</summary>
    internal static bool PutBack(uint before, uint now) =>
        AppContext.GetData(Name) is uint[] { Length: 3 } own && own[2] == 1 && own[0] == before && own[1] == now;
}
