// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Input;

/// <summary>One thing a side button or the super key can be pointed at.</summary>
/// <param name="Id">The registration id, as the shortcuts page knows it.</param>
/// <param name="Name">What that page calls it.</param>
/// <param name="Key">The combination it answers to, which is what gets replayed.</param>
internal readonly record struct ShortcutTarget(string Id, string Name, HotKey Key)
{
    /// <summary>True when there is a combination to replay. Without one there is nothing to do.</summary>
    internal bool IsRunnable => !Key.IsEmpty;
}

/// <summary>
/// Points a button at something Islet already does.
///
/// <para><b>Why a replayed chord and not a direct call.</b> The obvious thing
/// would be to ask <see cref="ShortcutRegistry"/> to run an action by name, and it
/// has no such method: an entry's handler is private to the registry, which is
/// right — a registry that let anything in the process fire anything else by
/// string would be a worse design than this. The alternative is to put the
/// combination the action already answers to back into Windows, which costs one
/// trip through <see cref="KeyInjector"/> and has three things going for it.</para>
///
/// <list type="number">
/// <item>It works for every action in the catalogue, not only this module's, and
/// for the command palette, which registers with <see cref="HotKeys"/> directly
/// rather than through the registry.</item>
/// <item>It keeps one source of truth. Rebinding an action on the shortcuts page
/// moves the side button with it, because the button was never bound to the key in
/// the first place — it is bound to the action, and the key is looked up fresh
/// every time it fires.</item>
/// <item>Nothing in <c>Islet.Core</c> had to change for it. This module adds no
/// surface to the shared library, which matters while several people are working
/// in this repository at once.</item>
/// </list>
///
/// <para><b>What it cannot do, and the page says so.</b> An action with no
/// shortcut has no chord to replay, so it cannot be a target until somebody gives
/// it one. That is the honest limit of doing this without touching the shared
/// registry: the shortcuts page speaks in <see cref="HotKey"/>, which is a
/// keyboard combination by construction — it is handed straight to
/// <c>RegisterHotKey</c> — so a mouse button cannot be <em>listed</em> there as a
/// binding without widening that type for every module at once. The actions this
/// module contributes do appear on that page like everyone else's; what appears
/// here, on this module's own page, is which of them a side button points at.
/// </para>
/// </summary>
internal static class ShortcutTargets
{
    /// <summary>Bound to nothing. What every button ships as.</summary>
    internal const string None = "";

    /// <summary>
    /// The command palette. It registers with <see cref="HotKeys"/> rather than the
    /// registry, so it has to be named here to be offered at all.
    /// </summary>
    internal const string PaletteId = "palette.open";

    /// <summary>Everything that can be pointed at right now, in the page's order.</summary>
    internal static IReadOnlyList<ShortcutTarget> All()
    {
        var targets = new List<ShortcutTarget>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var binding in ShortcutRegistry.Shared.Bindings)
        {
            if (!seen.Add(binding.Action.Id)) continue;
            targets.Add(new ShortcutTarget(binding.Action.Id, binding.Action.Name, binding.Current));
        }

        // The palette is not in the registry. Listed last rather than first so the
        // order of the page does not change when it is.
        if (seen.Add(PaletteId))
        {
            targets.Add(new ShortcutTarget(PaletteId, "Open the command palette",
                HotKeys.Shared.KeyFor(PaletteId) ?? default));
        }

        return targets;
    }

    /// <summary>The combination an action answers to now, or empty if it has none.</summary>
    internal static HotKey KeyFor(string? id)
    {
        if (string.IsNullOrEmpty(id)) return default;

        foreach (var binding in ShortcutRegistry.Shared.Bindings)
        {
            if (string.Equals(binding.Action.Id, id, StringComparison.Ordinal)) return binding.Current;
        }

        return HotKeys.Shared.KeyFor(id) ?? default;
    }

    /// <summary>
    /// Puts an action's combination back into Windows. Returns false when there was
    /// nothing to send — no target, or a target nobody has given a shortcut — which
    /// the caller turns into "pass the button through" rather than a silent nothing.
    /// </summary>
    internal static bool Run(KeyInjector injector, string? id)
    {
        ArgumentNullException.ThrowIfNull(injector);

        var key = KeyFor(id);
        if (key.IsEmpty) return false;

        Span<ushort> modifiers = stackalloc ushort[4];
        var count = 0;

        // Control, Alt, Shift, Windows: the order a hand would use and the order
        // RegisterHotKey's own documentation lists them in.
        if (key.Modifiers.HasFlag(HotKeyModifiers.Control)) modifiers[count++] = NativeMethods.VkControl;
        if (key.Modifiers.HasFlag(HotKeyModifiers.Alt)) modifiers[count++] = NativeMethods.VkMenu;
        if (key.Modifiers.HasFlag(HotKeyModifiers.Shift)) modifiers[count++] = NativeMethods.VkShift;
        if (key.Modifiers.HasFlag(HotKeyModifiers.Windows)) modifiers[count++] = NativeMethods.VkLwin;

        return injector.QueueChord(modifiers[..count], (ushort)key.VirtualKey);
    }

    /// <summary>The name to show for an id, or a plain line when it is bound to nothing.</summary>
    internal static string Describe(string? id)
    {
        if (string.IsNullOrEmpty(id)) return "Nothing";

        foreach (var target in All())
        {
            if (!string.Equals(target.Id, id, StringComparison.Ordinal)) continue;
            return target.IsRunnable ? $"{target.Name} ({target.Key})" : $"{target.Name} — no shortcut yet";
        }

        return id;
    }
}
