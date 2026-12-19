// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Input;

/// <summary>
/// The mark this module puts in <c>dwExtraInfo</c> on everything it injects, and
/// the first thing every one of its hooks checks.
///
/// <para>Three features here swallow an event and send a replacement: the scroll
/// inverter, the scroll shaper and the super key. Every one of them is a loop
/// waiting to happen — the replacement goes straight back into the same hook that
/// produced it — and recognising injected input in general is not good enough,
/// because a macro recorder's events must be left alone while ours must not be.
/// So ours carry a value of their own.</para>
///
/// <para>Arbitrary, but it must not be zero, because ordinary hardware events
/// carry zero and a guard keyed on zero would pass everything. 0x151E7001 is
/// "ISLET 01" squinted at.</para>
/// </summary>
internal static class InjectionMark
{
    internal static readonly IntPtr Value = new(0x151E7001);
}
