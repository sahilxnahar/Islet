// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Bluetooth;

/// <summary>
/// One device the user has chosen to disconnect on sleep.
/// </summary>
public sealed class DeviceChoice
{
    /// <summary>The hardware address, twelve hex digits. See <see cref="PairedDevice"/>.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// What the device was called when it was ticked. Never matched on — it is here
    /// so the settings page can name a device that is switched off and therefore not
    /// in the sweep, instead of showing the user a row of hex.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// True only when the user ticked this device while it was showing as a keyboard
    /// or a mouse — that is, with the warning in front of them.
    ///
    /// <para>This is the whole keyboard-and-mouse guard, and it is a stored fact
    /// rather than a live test because the live test is not stable. The class of
    /// device is <c>0x000000</c> while a device is out of range, so something ticked
    /// while it was switched off may classify as Unknown on Monday and as a keyboard
    /// on Tuesday. A guard that only ran at ticking time would wave that device
    /// through for ever. So the check runs again at the moment of sleep, against the
    /// live classification, and asks this field whether the user was ever actually
    /// warned. If they were not, the device is skipped and the skip is logged.</para>
    /// </summary>
    public bool InputDeviceConfirmed { get; set; }
}

/// <summary>
/// Everything this module remembers between runs, in
/// <c>%APPDATA%\Islet\bluetooth.json</c>.
///
/// <para><b>Nothing is on by default and nothing is chosen by default.</b> Not
/// caution for its own sake: a module that disconnects Bluetooth devices on a fresh
/// install would, on the wrong machine, be a module that silently drops somebody's
/// keyboard the first time the lid closes. <see cref="IModule.EnabledByDefault"/> is
/// false for the module and <see cref="Devices"/> is empty here, so a first run does
/// nothing at all until somebody picks something.</para>
/// </summary>
public sealed class BluetoothSleepOptions
{
    /// <summary>Disconnect the chosen devices when the machine goes to sleep.</summary>
    public bool DisconnectOnSleep { get; set; }

    /// <summary>
    /// Try to bring back, on wake, whatever was actually connected at sleep.
    ///
    /// <para>Separate from the switch above because the two halves have genuinely
    /// different reliability. Disconnecting is a single call to the Bluetooth driver
    /// and either works or returns an error we can show. Reconnecting is a nudge:
    /// Windows and the device negotiate it between them, and a headset that has
    /// since attached itself to a phone will stay there. Somebody who wants the
    /// battery saving and is happy to press the button on their headphones should be
    /// able to have the first without the second.</para>
    /// </summary>
    public bool ReconnectOnWake { get; set; } = true;

    /// <summary>
    /// How long after waking to wait before nudging. The radio is not ready the
    /// instant the machine is, and a nudge sent into a stack that is still coming up
    /// is a nudge wasted.
    /// </summary>
    public int ReconnectDelaySeconds { get; set; } = 6;

    /// <summary>The devices this applies to. Empty on a fresh install, and that is the point.</summary>
    public List<DeviceChoice> Devices { get; set; } = [];

    [JsonIgnore]
    public bool AnythingToDo => DisconnectOnSleep && Devices.Count > 0;

    /// <summary>The stored choice for a device, or null if it was never ticked.</summary>
    public DeviceChoice? ChoiceFor(string id)
    {
        foreach (var choice in Devices)
        {
            if (string.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase)) return choice;
        }

        return null;
    }

    // ------------------------------------------------------------------
    // Persistence. The same shape as every other module's options file.
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>%APPDATA%\Islet\bluetooth.json</c>, the same shape as every other
    /// module's options file.
    /// </summary>
    internal static string FilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "bluetooth.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static BluetoothSleepOptions Load() => Load(FilePath);

    /// <summary>The path is a parameter so the checks can round-trip a real file.</summary>
    internal static BluetoothSleepOptions Load(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path)) return new BluetoothSleepOptions();

            var text = System.IO.File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<BluetoothSleepOptions>(text, Json);
            return loaded is null ? new BluetoothSleepOptions() : Sanitise(loaded);
        }
        catch (Exception ex) when (ex is System.IO.IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"bluetooth: could not read settings ({ex.GetType().Name}), using defaults");
            return new BluetoothSleepOptions();
        }
    }

    public void Save() => Save(FilePath);

    internal void Save(string path)
    {
        try
        {
            var folder = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) System.IO.Directory.CreateDirectory(folder);

            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Write($"bluetooth: could not save settings ({ex.GetType().Name})");
        }
    }

    /// <summary>
    /// What a file off disk has to survive before it is believed.
    ///
    /// <para>This is not defensive habit. The file holds the list of devices it is
    /// acceptable to disconnect, so a malformed entry is not a cosmetic problem —
    /// an id that is not an address would be carried all the way to the driver. A
    /// row that does not parse as a hardware address is dropped, and duplicates are
    /// collapsed so that a hand-edited file cannot produce two disconnects for one
    /// device.</para>
    /// </summary>
    public static BluetoothSleepOptions Sanitise(BluetoothSleepOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<DeviceChoice>(options.Devices.Count);

        foreach (var choice in options.Devices)
        {
            if (BluetoothClassification.AddressFor(choice.Id) is not { } address) continue;

            // Normalised, so "aa55cc112233" and "AA55CC112233" are one device and
            // not two.
            var id = BluetoothClassification.IdFor(address);
            if (!seen.Add(id)) continue;

            kept.Add(new DeviceChoice
            {
                Id = id,
                Name = choice.Name ?? string.Empty,
                InputDeviceConfirmed = choice.InputDeviceConfirmed,
            });
        }

        options.Devices = kept;

        // A delay of zero would fire the nudge into a radio that is still coming up;
        // a delay of ten minutes is somebody's typo. Both are clamped rather than
        // rejected, because neither is worth throwing the whole file away for.
        options.ReconnectDelaySeconds = Math.Clamp(options.ReconnectDelaySeconds, 1, 120);

        return options;
    }
}
