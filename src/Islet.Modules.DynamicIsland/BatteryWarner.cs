// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.DynamicIsland;

/// <summary>One attached device that was able to say how much charge it has left.</summary>
internal readonly record struct DeviceBattery(string InstanceId, string Name, int Percent);

/// <summary>
/// Decides which attached devices are worth interrupting someone about, and makes
/// sure each one is worth it only once.
///
/// Separate from <see cref="DeviceBatteries"/>, which does the asking, because the
/// interesting failures here are all about time: warning twice, warning about a
/// mouse that was unplugged half a second ago, warning again every five minutes for
/// the rest of the afternoon. None of those can be checked against a real device —
/// there is no way to make a real mouse run out on demand — and all of them are
/// obvious against a list of numbers.
///
/// Three rules, in the order they matter:
///
///   A device must be seen at two polls in a row before it can be warned about.
///   This is what "never warn for a device that has just been unplugged" comes to in
///   practice: a device that has gone is simply not in the list, and a device that
///   has just arrived gets one quiet poll first. It also means a single wrong
///   reading cannot fire anything, which matters because the value comes from a
///   driver property that a device is free to populate badly.
///
///   A device is warned about once per discharge, not once per poll. The warning
///   latches, and it un-latches only when the device comes back up past the
///   threshold by a margin — ten points — rather than at the threshold itself. The
///   margin is the whole trick: a battery sitting on twenty per cent and wobbling by
///   one point would otherwise re-arm and re-fire on its own noise, which is exactly
///   the interruption pattern that makes people switch a feature off.
///
///   A device that disappears is forgotten, but not immediately. Bluetooth devices
///   drop off the list for a poll and come back; forgetting on the first miss would
///   make every such blip reset the latch and warn again. Two consecutive misses is
///   the device actually being gone, and when it returns it starts from nothing —
///   which is right, because it may well have been charged while it was away.
/// </summary>
internal sealed class BatteryWarner
{
    /// <summary>
    /// How far above the threshold a device must climb before it can warn again.
    ///
    /// Not a setting. It is a property of how batteries report — in whole per cent,
    /// noisily, often in steps of five or ten — rather than a preference, and the
    /// failure it prevents is one nobody would think to tune for until they had been
    /// told about their mouse nine times in an hour.
    /// </summary>
    internal const int ReArmMargin = 10;

    private readonly Dictionary<string, Tracked> _state = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _threshold;

    internal BatteryWarner(int threshold, IEnumerable<string>? alreadyWarned = null)
    {
        _threshold = Math.Clamp(threshold, 1, 99);

        // Carried over from the settings file. Islet restarts whenever the island's
        // settings are applied, and a ledger that lives only in memory would mean a
        // fresh warning about the same mouse every time somebody ticks a box.
        if (alreadyWarned is null) return;

        foreach (var id in alreadyWarned)
            _state[id] = new Tracked(NoReadingYet, Warned: true, Misses: 0);
    }

    /// <summary>
    /// The percentage of a device that is in the ledger but has not been polled yet.
    ///
    /// Negative on purpose: it is what makes "do I have a previous reading for this
    /// device" the same question as "is the number I have a real one", so there is
    /// one fact here rather than two that can disagree. The first version of this
    /// carried a separate flag beside the number, and the two drifted apart the
    /// moment a device went away and came back — the flag said yes and the number
    /// was from before it left.
    /// </summary>
    private const int NoReadingYet = -1;

    /// <summary>The devices currently latched, for writing back to the settings file.</summary>
    internal IReadOnlyList<string> Warned =>
        [.. _state.Where(p => p.Value.Warned).Select(p => p.Key).Order(StringComparer.Ordinal)];

    /// <summary>Whether the ledger changed in the last <see cref="Examine"/>.</summary>
    internal bool LedgerChanged { get; private set; }

    /// <summary>
    /// One poll. Returns the devices to warn about now, which is nearly always none.
    /// </summary>
    internal List<DeviceBattery> Examine(IReadOnlyList<DeviceBattery> present)
    {
        ArgumentNullException.ThrowIfNull(present);

        LedgerChanged = false;
        var warn = new List<DeviceBattery>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var device in present)
        {
            seen.Add(device.InstanceId);

            if (!_state.TryGetValue(device.InstanceId, out var tracked))
            {
                // First sight. Recorded, never warned: see rule one.
                _state[device.InstanceId] = new Tracked(device.Percent, Warned: false, Misses: 0);
                continue;
            }

            var warned = tracked.Warned;

            if (warned && device.Percent >= _threshold + ReArmMargin)
            {
                warned = false;
                LedgerChanged = true;
            }
            else if (!warned && tracked.Percent >= 0 &&
                     device.Percent <= _threshold && tracked.Percent <= _threshold)
            {
                warned = true;
                LedgerChanged = true;
                warn.Add(device);
            }

            _state[device.InstanceId] = new Tracked(device.Percent, warned, Misses: 0);
        }

        Expire(seen);
        return warn;
    }

    /// <summary>
    /// Ages out devices that were not in this poll, and forgets them on the second
    /// consecutive miss. One miss is a Bluetooth device blinking; two is unplugged.
    /// </summary>
    private void Expire(HashSet<string> seen)
    {
        foreach (var id in _state.Keys.ToList())
        {
            if (seen.Contains(id)) continue;

            var tracked = _state[id];
            if (tracked.Misses + 1 >= 2)
            {
                if (tracked.Warned) LedgerChanged = true;
                _state.Remove(id);
                continue;
            }

            _state[id] = tracked with { Misses = tracked.Misses + 1 };
        }
    }

    private readonly record struct Tracked(int Percent, bool Warned, int Misses);
}
