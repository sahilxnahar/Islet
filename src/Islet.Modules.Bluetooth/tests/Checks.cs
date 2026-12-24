// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Islet.Core;
using Islet.Modules.Bluetooth;

namespace Islet.Modules.Bluetooth.Tests;

/// <summary>
/// Headless checks for Bluetooth-on-sleep.
///
/// <para>The classifier and the planner are the parts worth checking and the parts
/// most likely to be subtly wrong, because the thing they get wrong is somebody's
/// keyboard. They are also pure functions over device rows, which is the only reason
/// any of this can be checked at all: the development machine has exactly one paired
/// Bluetooth device — a phone — and it was switched off for the whole of this work.
/// A check written against the real radio would pass on an empty list for ever.</para>
///
/// <para>What is checked, in order of how much it matters:</para>
///
/// <list type="number">
/// <item>A keyboard or a mouse is never disconnected without an explicit, recorded
/// confirmation — including when it only becomes recognisable as one after it was
/// ticked.</item>
/// <item>Nothing is disconnected on a fresh install.</item>
/// <item>Waking restores what was connected at sleep, not everything ticked.</item>
/// <item>A device that is gone on wake is left alone rather than chased.</item>
/// <item>The settings file cannot smuggle a bad device id through to the driver.</item>
/// </list>
///
/// <para>Run with <c>dotnet run --project tests</c>.</para>
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        ClassificationChecks();
        InputProtectionChecks();
        DefaultsChecks();
        SleepPlanChecks();
        WakePlanChecks();
        BulkSelectionChecks();
        OptionsChecks();
        RealDeviceChecks();

        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    // Builders. A device is five fields; writing them out at every call site would
    // bury the one field each check is actually about.
    // ------------------------------------------------------------------

    private static PairedDevice Device(
        string id, string name, BluetoothDeviceKind kind, bool connected, bool input = false) =>
        new(id, name, kind, connected, input);

    /// <summary>A headset: the device this whole module exists for.</summary>
    private static PairedDevice Headset(string id = "AA0000000001", bool connected = true) =>
        Device(id, "WH-1000XM4", BluetoothDeviceKind.Audio, connected);

    /// <summary>A keyboard, correctly recognised as one.</summary>
    private static PairedDevice Keyboard(string id = "BB0000000002", bool connected = true) =>
        Device(id, "MX Keys", BluetoothDeviceKind.Keyboard, connected, input: true);

    private static BluetoothSleepOptions Options(params DeviceChoice[] devices)
    {
        var options = new BluetoothSleepOptions { DisconnectOnSleep = true };
        options.Devices.AddRange(devices);
        return options;
    }

    private static DeviceChoice Ticked(string id, bool confirmedInput = false) =>
        new() { Id = id, Name = "whatever", InputDeviceConfirmed = confirmedInput };

    // ------------------------------------------------------------------

    private static void ClassificationChecks()
    {
        Section("classification");

        // Class of device, major 5 (peripheral). Bit 0x10 of the minor is keyboard,
        // 0x20 is pointing device. The minor sits at bits 2..7 of the 24-bit field,
        // so a keyboard is 0x40 << 2 = 0x540 with major 5 at bits 8..12.
        var keyboardCod = (5u << 8) | (0x10u << 2);
        var mouseCod = (5u << 8) | (0x20u << 2);
        var comboCod = (5u << 8) | (0x30u << 2);

        Eq("class of device: keyboard", BluetoothDeviceKind.Keyboard,
            BluetoothClassification.KindFrom(keyboardCod, null, false));
        Eq("class of device: mouse", BluetoothDeviceKind.Mouse,
            BluetoothClassification.KindFrom(mouseCod, null, false));
        Eq("class of device: keyboard with a trackpad is a keyboard", BluetoothDeviceKind.Keyboard,
            BluetoothClassification.KindFrom(comboCod, null, false));

        Eq("class of device: audio", BluetoothDeviceKind.Audio,
            BluetoothClassification.KindFrom((4u << 8) | (6u << 2), null, false));
        Eq("class of device: phone", BluetoothDeviceKind.Phone,
            BluetoothClassification.KindFrom(2u << 8, null, false));

        // A peripheral that is neither a keyboard nor a pointer — a joystick, a
        // scanner — keeps the protection rather than losing it on a technicality.
        Eq("an unclassified peripheral still counts as input", BluetoothDeviceKind.Keyboard,
            BluetoothClassification.KindFrom((5u << 8) | (0x01u << 2), null, false));

        // The finding that shaped the design: a device that is out of range reports
        // no class at all. Measured on this machine — the paired phone read
        // 0x000000 while it was away.
        Eq("no class of device falls through to the name", BluetoothDeviceKind.Audio,
            BluetoothClassification.KindFrom(0, "Sam's AirPods", false));
        Eq("no class and no name is Unknown, not a guess", BluetoothDeviceKind.Unknown,
            BluetoothClassification.KindFrom(0, null, false));
        Eq("a name that matches nothing stays Unknown", BluetoothDeviceKind.Unknown,
            BluetoothClassification.KindFrom(0, "ZX-9", false));

        // The HID service is what survives a device being switched off, which is the
        // case the class of device cannot cover.
        Eq("HID service with no class is treated as a keyboard", BluetoothDeviceKind.Keyboard,
            BluetoothClassification.KindFrom(0, "ZX-9", true));
        Eq("HID service plus a mousey name is a mouse", BluetoothDeviceKind.Mouse,
            BluetoothClassification.KindFrom(0, "MX Master 3 Mouse", true));

        Check("an address round-trips through the id",
            BluetoothClassification.AddressFor(BluetoothClassification.IdFor(0xAA55CC112233UL)) == 0xAA55CC112233UL);
        Check("a non-address id is refused", BluetoothClassification.AddressFor("not-an-address") is null);
        Check("an over-long id is refused", BluetoothClassification.AddressFor("AA55CC112233AA") is null);
        Check("an empty id is refused", BluetoothClassification.AddressFor("") is null);

        // Describe is where the two rules meet, so it is worth one pass of its own.
        var described = BluetoothClassification.Describe(
            0x112233445566UL, "  Sony Headphones  ", 0, true, []);
        Eq("Describe trims the name", "Sony Headphones", described.Name);
        Eq("Describe classifies from the name", BluetoothDeviceKind.Audio, described.Kind);
        Check("Describe marks audio as not-input", !described.LooksLikeInput);

        var noName = BluetoothClassification.Describe(1, "   ", mouseCod, false, null);
        Eq("a nameless device gets a label for its kind", "Mouse", noName.Name);
    }

    private static void InputProtectionChecks()
    {
        Section("keyboards and mice");

        // The headline guarantee. A keyboard in the list, ticked, but never
        // confirmed — which is what a hand-edited settings file looks like, and what
        // a future bulk-select bug would look like.
        var plan = BluetoothSleepPlanner.PlanSleep(
            [Keyboard()], Options(Ticked("BB0000000002")));

        Eq("an unconfirmed keyboard is not disconnected", 0, plan.Disconnect.Count);
        Eq("and the skip says why", SkipReason.UnconfirmedInputDevice, plan.Skipped.Single().Reason);

        // Confirmed, it goes through. The user is allowed to make this choice.
        var confirmed = BluetoothSleepPlanner.PlanSleep(
            [Keyboard()], Options(Ticked("BB0000000002", confirmedInput: true)));
        Eq("a confirmed keyboard is disconnected", 1, confirmed.Disconnect.Count);

        // The case the stored flag exists for, and the reason the guard runs at sleep
        // rather than only at ticking time. The user ticked this device while it was
        // switched off, when it classified as Unknown and showed no warning. It is a
        // keyboard. It must not go through.
        var surprise = Device("CC0000000003", "ZX-9", BluetoothDeviceKind.Keyboard, true, input: true);
        var late = BluetoothSleepPlanner.PlanSleep(
            [surprise], Options(Ticked("CC0000000003", confirmedInput: false)));

        Eq("a device that only turns out to be a keyboard later is dropped", 0, late.Disconnect.Count);
        Eq("  and the skip names the reason", SkipReason.UnconfirmedInputDevice, late.Skipped.Single().Reason);

        // LooksLikeInput is the wider net: a device whose kind says nothing but which
        // carries the HID service is protected anyway.
        var hidOnly = Device("DD0000000004", "ZX-9", BluetoothDeviceKind.Unknown, true, input: true);
        Eq("an unrecognised HID device is protected too", 0,
            BluetoothSleepPlanner.PlanSleep([hidOnly], Options(Ticked("DD0000000004"))).Disconnect.Count);

        Check("IsInput: the HID service alone is enough",
            BluetoothClassification.IsInput(BluetoothDeviceKind.Unknown, hasHidService: true));
        Check("IsInput: the kind alone is enough",
            BluetoothClassification.IsInput(BluetoothDeviceKind.Mouse, hasHidService: false));
        Check("IsInput: a headset is neither",
            !BluetoothClassification.IsInput(BluetoothDeviceKind.Audio, hasHidService: false));
    }

    private static void DefaultsChecks()
    {
        Section("a fresh install does nothing");

        var fresh = new BluetoothSleepOptions();

        Check("the feature is off", !fresh.DisconnectOnSleep);
        Eq("no device is chosen", 0, fresh.Devices.Count);
        Check("so there is nothing to do", !fresh.AnythingToDo);

        // The two together: even with every kind of device connected and the module
        // running, a fresh install disconnects nothing.
        var plan = BluetoothSleepPlanner.PlanSleep(
            [Headset(), Keyboard(), Device("EE0000000005", "JBL Flip", BluetoothDeviceKind.Audio, true)],
            fresh);

        Eq("and nothing is planned", 0, plan.Disconnect.Count);

        // Switching the feature on without picking anything is still nothing.
        var onButEmpty = new BluetoothSleepOptions { DisconnectOnSleep = true };
        Check("switched on with nothing chosen is still nothing to do", !onButEmpty.AnythingToDo);
        Eq("and still disconnects nothing", 0,
            BluetoothSleepPlanner.PlanSleep([Headset()], onButEmpty).Disconnect.Count);
    }

    private static void SleepPlanChecks()
    {
        Section("what sleeping disconnects");

        var options = Options(Ticked("AA0000000001"), Ticked("EE0000000005"));

        var devices = new List<PairedDevice>
        {
            Headset(),                                                              // ticked, connected
            Device("EE0000000005", "JBL Flip", BluetoothDeviceKind.Audio, false),   // ticked, already off
            Device("FF0000000006", "Someone else", BluetoothDeviceKind.Audio, true),// connected, not ticked
        };

        var plan = BluetoothSleepPlanner.PlanSleep(devices, options);

        Eq("only the ticked, connected device", 1, plan.Disconnect.Count);
        Eq("  and it is the right one", "AA0000000001", plan.Disconnect[0].Id);

        Check("a device that was already off is skipped, not disconnected",
            plan.Skipped.Any(s => s.Id == "EE0000000005" && s.Reason == SkipReason.NotConnected));

        Check("a connected device nobody ticked is not mentioned at all",
            plan.Disconnect.All(d => d.Id != "FF0000000006")
            && plan.Skipped.All(s => s.Id != "FF0000000006"));

        // The feature switch gates the whole plan, not just the saving of it.
        options.DisconnectOnSleep = false;
        Eq("the switch being off plans nothing", 0,
            BluetoothSleepPlanner.PlanSleep(devices, options).Disconnect.Count);
    }

    private static void WakePlanChecks()
    {
        Section("what waking restores");

        // The point of remembering: three devices are ticked, one was connected when
        // the machine slept. Waking must bring back that one.
        var remembered = new[] { "AA0000000001" };

        var onWake = new List<PairedDevice>
        {
            Headset(connected: false),                                               // the one to bring back
            Device("EE0000000005", "JBL Flip", BluetoothDeviceKind.Audio, false),    // ticked, but was off at sleep
        };

        var plan = BluetoothSleepPlanner.PlanWake(onWake, remembered);

        Eq("one device to reconnect", 1, plan.Reconnect.Count);
        Eq("  and it is the one that was connected at sleep", "AA0000000001", plan.Reconnect[0].Id);
        Check("the device the user had already switched off stays off",
            plan.Reconnect.All(d => d.Id != "EE0000000005"));

        // Windows often gets there first. Nudging something already up is how a
        // reconnect turns into a disconnect.
        var back = BluetoothSleepPlanner.PlanWake([Headset(connected: true)], remembered);
        Eq("a device Windows already brought back is not nudged", 0, back.Reconnect.Count);
        Eq("  it is counted as already back", 1, back.AlreadyBack.Count);

        // Unpaired while the machine slept, or a different adapter.
        var gone = BluetoothSleepPlanner.PlanWake([], remembered);
        Eq("a device that is simply gone is not chased", 0, gone.Reconnect.Count);
        Eq("  it is reported missing", 1, gone.Missing.Count);
        Eq("  by id", "AA0000000001", gone.Missing[0]);

        // And the mixture, because the three lists have to stay separate.
        var mixed = BluetoothSleepPlanner.PlanWake(
            [Headset(connected: false), Device("EE0000000005", "JBL Flip", BluetoothDeviceKind.Audio, true)],
            ["AA0000000001", "EE0000000005", "999999999999"]);

        Eq("mixed: one to reconnect", 1, mixed.Reconnect.Count);
        Eq("mixed: one already back", 1, mixed.AlreadyBack.Count);
        Eq("mixed: one gone", 1, mixed.Missing.Count);

        Eq("nothing remembered means nothing to do", 0,
            BluetoothSleepPlanner.PlanWake([Headset()], []).Reconnect.Count);
    }

    private static void BulkSelectionChecks()
    {
        Section("bulk selection");

        Check("a headset may be ticked in bulk", BluetoothSleepPlanner.MayBulkSelect(Headset()));
        Check("a keyboard may not", !BluetoothSleepPlanner.MayBulkSelect(Keyboard()));
        Check("nor may an unrecognised HID device",
            !BluetoothSleepPlanner.MayBulkSelect(
                Device("DD0000000004", "ZX-9", BluetoothDeviceKind.Unknown, true, input: true)));
        Check("a mouse may not",
            !BluetoothSleepPlanner.MayBulkSelect(
                Device("11", "MX Master", BluetoothDeviceKind.Mouse, true, input: true)));
    }

    private static void OptionsChecks()
    {
        Section("the settings file");

        // A file is the one place a bad device id can come from, and the id is
        // carried all the way to the Bluetooth driver.
        var dirty = new BluetoothSleepOptions
        {
            Devices =
            [
                Ticked("aa55cc112233"),          // lowercase: same device as the next
                Ticked("AA55CC112233"),
                Ticked("not-an-address"),
                Ticked(""),
            ],
            ReconnectDelaySeconds = 9999,
        };

        var clean = BluetoothSleepOptions.Sanitise(dirty);

        Eq("duplicates and rubbish are dropped", 1, clean.Devices.Count);
        Eq("  and the id is normalised", "AA55CC112233", clean.Devices[0].Id);
        Eq("an absurd delay is clamped", 120, clean.ReconnectDelaySeconds);

        var slow = BluetoothSleepOptions.Sanitise(new BluetoothSleepOptions { ReconnectDelaySeconds = 0 });
        Eq("and a zero delay too", 1, slow.ReconnectDelaySeconds);

        // Sanitising must not quietly lose the confirmation flag: that would turn a
        // deliberately chosen keyboard into one that is silently skipped, or worse.
        var confirmed = BluetoothSleepOptions.Sanitise(
            Options(Ticked("BB0000000002", confirmedInput: true)));
        Check("the input confirmation survives sanitising", confirmed.Devices[0].InputDeviceConfirmed);

        // A real round trip through a real file.
        var folder = Path.Combine(Path.GetTempPath(), "islet-bt-checks-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, "bluetooth.json");

        try
        {
            var saved = Options(Ticked("AA0000000001"), Ticked("BB0000000002", confirmedInput: true));
            saved.ReconnectOnWake = false;
            saved.Save(path);

            var loaded = BluetoothSleepOptions.Load(path);

            Eq("round trip: devices", 2, loaded.Devices.Count);
            Check("round trip: the switch", loaded.DisconnectOnSleep);
            Check("round trip: reconnect off stays off", !loaded.ReconnectOnWake);
            Check("round trip: the confirmation",
                loaded.ChoiceFor("BB0000000002")!.InputDeviceConfirmed);
            Check("round trip: an unconfirmed device stays unconfirmed",
                !loaded.ChoiceFor("AA0000000001")!.InputDeviceConfirmed);
            Check("ChoiceFor ignores case", loaded.ChoiceFor("aa0000000001") is not null);
            Check("ChoiceFor returns null for a device nobody ticked",
                loaded.ChoiceFor("999999999999") is null);

            Check("a missing file is defaults, not a crash",
                !BluetoothSleepOptions.Load(Path.Combine(folder, "nope.json")).DisconnectOnSleep);

            File.WriteAllText(path, "{ this is not json");
            Check("a corrupt file is defaults, not a crash",
                !BluetoothSleepOptions.Load(path).DisconnectOnSleep);

            Check("the file lives beside the other modules' settings",
                string.Equals(Path.GetDirectoryName(BluetoothSleepOptions.FilePath), Log.Directory, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { /* best effort */ }
        }
    }

    private static void RealDeviceChecks()
    {
        Section("the one device this machine actually has");

        // Not a live sweep: this is the row the real sweep produced on the
        // development machine on 22 Dec 2026, written down. The phone was paired and
        // out of range, which is why the class of device is zero — and that zero is
        // the whole reason the guard runs again at sleep. A check against the live
        // radio would pass on an empty list and prove nothing.
        var phone = BluetoothClassification.Describe(
            address: 0xAA55CC112233UL,
            name: "Kestrel",
            classOfDevice: 0,
            isConnected: false,
            services:
            [
                new Guid("0000110a-0000-1000-8000-00805f9b34fb"), // A2DP source
                new Guid("0000110c-0000-1000-8000-00805f9b34fb"), // AVRCP target
                new Guid("0000110e-0000-1000-8000-00805f9b34fb"), // AVRCP
                new Guid("0000111f-0000-1000-8000-00805f9b34fb"), // hands-free AG
                new Guid("0000112f-0000-1000-8000-00805f9b34fb"), // phonebook
                new Guid("00001132-0000-1000-8000-00805f9b34fb"), // message access
            ]);

        Eq("the phone fixture's id", "AA55CC112233", phone.Id);
        Check("it carries no HID service, so it is not protected as input", !phone.LooksLikeInput);
        Check("it reads as disconnected", !phone.IsConnected);

        // And here is the honest answer, which is not the flattering one: with no
        // class of device, no HID service and a name the keyword list does not
        // match — "Kestrel" contains no word for what it is — the real
        // paired device on this machine classifies as Unknown. That is the designed
        // behaviour (a name that matches nothing is never guessed at) and it is
        // worth pinning down, because it is also the shape of the one case that
        // could go wrong: a device with a personal name, out of range, with nothing
        // to classify it by. What saves that case is not the classifier but the
        // service list, which Windows keeps while a device is away — a paired
        // keyboard still reports its HID service from across the house, and that is
        // the signal the guard actually leans on.
        Eq("the real device classifies as Unknown, not a guess", BluetoothDeviceKind.Unknown, phone.Kind);

        // The same row, if it had been a keyboard: the HID service alone protects it
        // even though every other signal says nothing.
        var awayKeyboard = BluetoothClassification.Describe(
            0xAA55CC112234UL, "Mallow", 0, false,
            [BluetoothClassification.HumanInterfaceDevice]);
        Check("an out-of-range keyboard is still protected by its service list",
            awayKeyboard.LooksLikeInput);

        // And the behaviour that follows: ticked but not connected, so nothing is
        // disconnected and nothing is remembered to restore.
        var plan = BluetoothSleepPlanner.PlanSleep([phone], Options(Ticked("AA55CC112233")));
        Eq("a ticked device that is away is not disconnected", 0, plan.Disconnect.Count);
        Eq("  it is skipped as not connected", SkipReason.NotConnected, plan.Skipped.Single().Reason);
    }

    // ------------------------------------------------------------------

    private static void Check(string name, bool condition, string? detail = null)
    {
        if (condition) { _passed++; return; }

        _failed++;
        Console.WriteLine($"  FAIL  {name}{(string.IsNullOrEmpty(detail) ? "" : "  -> " + detail)}");
    }

    private static void Eq(string name, int expected, int actual) =>
        Check(name, expected == actual, $"expected {expected} got {actual}");

    private static void Eq(string name, string expected, string actual) =>
        Check(name, string.Equals(expected, actual, StringComparison.Ordinal),
              $"expected [{expected}] got [{actual}]");

    private static void Eq<T>(string name, T expected, T actual) where T : struct, Enum =>
        Check(name, expected.Equals(actual), $"expected {expected} got {actual}");

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }
}
