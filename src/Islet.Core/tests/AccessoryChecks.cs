// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using static Islet.Core.Tests.Checks;
using Node = Islet.Core.AccessoryBattery.DeviceNode;

namespace Islet.Core.Tests;

/// <summary>
/// The pure half of <see cref="AccessoryBattery"/>: turning a pile of device nodes
/// into a list of accessories.
///
/// <para>Worth checking carefully, because the machine this was written on has
/// exactly one accessory paired — a phone — and on most machines running these
/// checks there will be none at all. A check against the live sweep would therefore
/// pass against an empty list for ever and prove nothing. So the sweep is checked
/// only for not throwing, and all the real work is done against device nodes handed
/// in by hand, including the exact shape the one real device produced.</para>
///
/// <para>Nothing here reads a device, and nothing here needs Bluetooth.</para>
/// </summary>
internal static class AccessoryChecks
{
    /// <summary>
    /// Stands in for the container every Bluetooth node of one physical device
    /// shares. That they all share one is the whole point of the grouping; which
    /// GUID it is does not matter.
    ///
    /// Deliberately a made-up value rather than the one observed on the machine this
    /// was written on. A real container id is a stable identifier for somebody's
    /// personal device, and this file is in a public repository.
    /// </summary>
    private static readonly Guid Container = new("11111111-2222-3333-4444-555555555555");

    internal static void Run()
    {
        LevelChecks();
        CategoryChecks();
        NameChecks();
        GroupingChecks();
        RealDeviceChecks();
        SweepChecks();
    }

    private static Node Node_(
        string id = "node",
        Guid? container = null,
        string? name = null,
        string? category = null,
        byte? level = null) =>
        new(id, container ?? Guid.Empty, name, category, level);

    // ------------------------------------------------------------------

    /// <summary>
    /// Which raw bytes become a reading. The one that matters is that nothing turns
    /// an absent level into a zero: zero means a dead mouse.
    /// </summary>
    private static void LevelChecks()
    {
        Section("Accessory battery: what counts as a level");

        Check("a missing property is no reading", AccessoryBattery.LevelFrom(null) is null);
        Check("zero per cent is a real reading", AccessoryBattery.LevelFrom(0) == 0);
        Check("so is one per cent", AccessoryBattery.LevelFrom(1) == 1);
        Check("and a hundred", AccessoryBattery.LevelFrom(100) == 100);

        // 255 is the usual driver filler. Clamping it to 100 would quietly turn
        // "no idea" into "full"; dropping it leaves the device listed with no level,
        // which is the truth.
        Check("101 is a driver filling in a blank, not a reading",
            AccessoryBattery.LevelFrom(101) is null);
        Check("255 likewise", AccessoryBattery.LevelFrom(255) is null);
    }

    private static void CategoryChecks()
    {
        Section("Accessory battery: what Windows says a device is");

        Check("no category says nothing",
            AccessoryBattery.KindFromCategory(null) == AccessoryKind.Unknown);
        Check("an empty category says nothing",
            AccessoryBattery.KindFromCategory("") == AccessoryKind.Unknown);

        Check("Input.Mouse", AccessoryBattery.KindFromCategory("Input.Mouse") == AccessoryKind.Mouse);
        Check("Input.Keyboard", AccessoryBattery.KindFromCategory("Input.Keyboard") == AccessoryKind.Keyboard);
        Check("Input.Gamepad", AccessoryBattery.KindFromCategory("Input.Gamepad") == AccessoryKind.Controller);
        Check("Audio.Headset", AccessoryBattery.KindFromCategory("Audio.Headset") == AccessoryKind.Headset);
        Check("Audio.Headphone", AccessoryBattery.KindFromCategory("Audio.Headphone") == AccessoryKind.Headset);

        // The one arm of that switch that was seen on real hardware.
        Check("Communication.Phone — the one actually observed on this machine",
            AccessoryBattery.KindFromCategory("Communication.Phone") == AccessoryKind.Phone);

        Check("case does not matter",
            AccessoryBattery.KindFromCategory("input.mouse") == AccessoryKind.Mouse);

        // Bare "Audio" is the laptop's own speakers on the development machine. If
        // it were treated as an accessory, every machine would list its internal
        // audio as a device with no battery.
        Check("a bare Audio category is not an accessory",
            AccessoryBattery.KindFromCategory("Audio") == AccessoryKind.Unknown);
        Check("and neither is a printer",
            AccessoryBattery.KindFromCategory("PrintFax.Printer.Virtual") == AccessoryKind.Unknown);

        // An Input category this code does not know is still not a guess.
        Check("an unknown Input subtype is not guessed at",
            AccessoryBattery.KindFromCategory("Input.Somethingelse") == AccessoryKind.Unknown);
    }

    private static void NameChecks()
    {
        Section("Accessory battery: guessing from a name");

        Check("a mouse", AccessoryBattery.KindFromName("MX Master 3 Mouse") == AccessoryKind.Mouse);
        Check("a keyboard", AccessoryBattery.KindFromName("K380 Keyboard") == AccessoryKind.Keyboard);
        Check("a headset", AccessoryBattery.KindFromName("WH-1000XM5 Headphones") == AccessoryKind.Headset);
        Check("earbuds", AccessoryBattery.KindFromName("AirPods Pro") == AccessoryKind.Headset);
        Check("a controller", AccessoryBattery.KindFromName("DualSense Wireless Controller") == AccessoryKind.Controller);
        Check("case does not matter here either", AccessoryBattery.KindFromName("wireless MOUSE") == AccessoryKind.Mouse);

        // The important negative: people rename their devices, and a name that
        // matches nothing must not become a wrong noun in a notification.
        Check("a renamed device is not guessed at",
            AccessoryBattery.KindFromName("Sam’s thing") == AccessoryKind.Unknown);
        Check("nor is an empty name", AccessoryBattery.KindFromName("") == AccessoryKind.Unknown);
        Check("nor a null one", AccessoryBattery.KindFromName(null) == AccessoryKind.Unknown);

        Eq("an unknown kind still gets a word", "Accessory", AccessoryBattery.LabelFor(AccessoryKind.Unknown));
        Eq("and a known one gets its own", "Mouse", AccessoryBattery.LabelFor(AccessoryKind.Mouse));
    }

    private static void GroupingChecks()
    {
        Section("Accessory battery: grouping device nodes");

        // Nothing in, nothing out — and not an exception, because an empty list is
        // the normal state of most machines.
        Eq("no nodes, no accessories", 0, AccessoryBattery.Group([]).Count);

        // A PCI bridge is not an accessory. Neither is anything else that reports
        // no level and has no category worth the name.
        var junk = AccessoryBattery.Group([
            Node_("pci", name: "PCI Express Root Port"),
            Node_("audio", name: "Speakers", category: "Audio"),
        ]);
        Eq("devices with no level and no accessory category are dropped", 0, junk.Count);

        // A device that reports a level is in, whatever Windows calls it.
        var bare = AccessoryBattery.Group([Node_("dongle", name: "Wireless Receiver", level: 44)]);
        Eq("a device that reports a level is listed whatever its category", 1, bare.Count);
        Check("and its level is kept", bare[0].Percent == 44);
        Check("its kind is unknown rather than wrong", bare[0].Kind == AccessoryKind.Unknown);

        // A categorised accessory that reports nothing is still worth listing: the
        // user gets to see that Islet can see it and that it says nothing.
        var quiet = AccessoryBattery.Group([
            Node_("m", Guid.NewGuid(), "Desk Mouse", "Input.Mouse"),
        ]);
        Eq("an accessory that reports no level is still listed", 1, quiet.Count);
        Check("with no level, not a zero", quiet[0].Percent is null);
        Check("and the right kind", quiet[0].Kind == AccessoryKind.Mouse);

        // Two nodes, one container: one accessory.
        var paired = AccessoryBattery.Group([
            Node_("a", Container, "Headphones", level: 30),
            Node_("b", Container, "Hands-Free AG", "Audio.Headset"),
        ]);
        Eq("two nodes of one device are one accessory", 1, paired.Count);
        Check("the level is kept", paired[0].Percent == 30);
        Check("the kind comes from whichever node carried a category",
            paired[0].Kind == AccessoryKind.Headset);
        Eq("and the name from the node that carried the level", "Headphones", paired[0].Name);

        // Two nodes disagreeing: take the worse, because this drives a warning.
        var disagree = AccessoryBattery.Group([
            Node_("a", Container, "Left", level: 70),
            Node_("b", Container, "Right", level: 20),
        ]);
        Eq("nodes that disagree are one accessory", 1, disagree.Count);
        Check("and the lower reading wins", disagree[0].Percent == 20);
        Eq("the name follows the reading that won", "Right", disagree[0].Name);

        // No container id at all: separate devices, keyed by their own node id.
        var internals = AccessoryBattery.Group([
            Node_("hid-1", Guid.Empty, "Mouse One", "Input.Mouse"),
            Node_("hid-2", Guid.Empty, "Mouse Two", "Input.Mouse"),
        ]);
        Eq("nodes with no container stay separate", 2, internals.Count);
        Check("and are keyed on something stable",
            internals.Select(a => a.Id).Distinct().Count() == 2);

        // A device with no name of its own gets a word rather than an empty label.
        var nameless = AccessoryBattery.Group([Node_("x", Guid.NewGuid(), null, "Input.Keyboard")]);
        Eq("a nameless keyboard is called Keyboard", "Keyboard", nameless[0].Name);

        // Order: emptiest first, silent ones last. The UI and the notification both
        // want the device in trouble at the top.
        var ordered = AccessoryBattery.Group([
            Node_("a", Guid.NewGuid(), "Full", "Input.Mouse", 90),
            Node_("b", Guid.NewGuid(), "Silent", "Input.Mouse"),
            Node_("c", Guid.NewGuid(), "Flat", "Input.Mouse", 5),
        ]);
        Eq("three accessories", 3, ordered.Count);
        Eq("the emptiest is first", "Flat", ordered[0].Name);
        Eq("then the fuller one", "Full", ordered[1].Name);
        Eq("and the one that says nothing is last", "Silent", ordered[2].Name);

        // The name falls back to another node's when the level-bearing node is
        // anonymous, rather than becoming a bare kind label.
        var fallback = AccessoryBattery.Group([
            Node_("a", Container, null, level: 12),
            Node_("b", Container, "Sam’s Keyboard", "Input.Keyboard"),
        ]);
        Eq("an anonymous level node borrows the device's name", "Sam’s Keyboard", fallback[0].Name);
    }

    /// <summary>
    /// The exact device-node layout the one real accessory on the development
    /// machine produced, as a fixture.
    ///
    /// Twenty-three nodes, every one of them carrying the same container id, one of
    /// them carrying the battery level and a different one carrying the category.
    /// This is the shape that makes grouping necessary rather than tidy: reported
    /// node by node it is twenty-three accessories, and only one of those entries
    /// would have a level.
    /// </summary>
    private static void RealDeviceChecks()
    {
        Section("Accessory battery: the one real device, as it actually appeared");

        var nodes = new List<Node>
        {
            // The BTHLE node — the only one with a level, and the only one Windows
            // Settings shows a percentage against.
            Node_("BTHLE\\DEV_x", Container, "iPhone", "Communication.Phone", 63),

            // The BTHENUM service nodes, none of which carry a level.
            Node_("BTHENUM\\a", Container, "Service Discovery Service"),
            Node_("BTHENUM\\b", Container, "GATT"),
            Node_("BTHENUM\\c", Container, "Personal Area Network NAP Service"),
            Node_("BTHENUM\\d", Container, "iPhone A2DP SNK"),
            Node_("BTHENUM\\e", Container, "MAP MAS-iOS"),
            Node_("BTHENUM\\f", Container, "AAP Client"),
            Node_("BTHENUM\\g", Container, "iPhone Avrcp Transport"),
            Node_("BTHENUM\\h", Container, "iPhone Hands-Free HF"),
            Node_("BTHENUM\\i", Container, "Sam’s phone", "Unknown"),
            Node_("BTHENUM\\j", Container, "iPhone Avrcp Transport"),
            Node_("BTHENUM\\k", Container, "Wireless iAP"),
            Node_("BTHENUM\\l", Container, "Phonebook Access Pse Service"),
            Node_("BTHENUM\\m", Container, "Wireless iAP v2"),
        };

        // The nine GATT service children, all identically named.
        for (var i = 0; i < 9; i++)
            nodes.Add(Node_($"BTHLEDEVICE\\{i}", Container, "Bluetooth LE Generic Attribute Service"));

        Eq("the fixture is the twenty-three nodes that were measured", 23, nodes.Count);

        var found = AccessoryBattery.Group(nodes);

        Eq("twenty-three device nodes are one accessory", 1, found.Count);
        Check("with the level the property actually returned", found[0].Percent == 63);
        Check("classified from its container category", found[0].Kind == AccessoryKind.Phone);
        Eq("and named as the node carrying the level was named", "iPhone", found[0].Name);
        Eq("keyed on the container they all shared", Container.ToString(), found[0].Id);

        // The same device switched off is simply absent from a sweep. It must not
        // come back as a device at zero per cent.
        Eq("switched off, it is not in the list at all", 0, AccessoryBattery.Group([]).Count);
    }

    /// <summary>
    /// The live sweep. Deliberately a thin check, because it is the one part of
    /// this file whose result depends on what happens to be paired.
    /// </summary>
    private static void SweepChecks()
    {
        Section("Accessory battery: the live sweep");

        var first = AccessoryBattery.Read();
        Check("the sweep returns a list rather than throwing", first is not null);

        var second = AccessoryBattery.Read();
        Eq("and the same list twice running", first!.Count, second.Count);

        // Whatever this machine has, these have to hold. On a machine with nothing
        // paired they hold vacuously, which is why the real checks are the ones
        // above and this says so out loud rather than looking like coverage.
        foreach (var accessory in first)
        {
            Check("every accessory has an id", !string.IsNullOrEmpty(accessory.Id));
            Check("every accessory has a name", !string.IsNullOrEmpty(accessory.Name));
            Check("no level is out of range", accessory.Percent is null or (>= 0 and <= 100));
        }

        Console.WriteLine(first.Count == 0
            ? "  (nothing paired on this machine reports a level — the checks above "
              + "carry the weight, this sweep proves only that it runs)"
            : $"  (this machine: {first.Count} accessor{(first.Count == 1 ? "y" : "ies")}, "
              + $"{first.Count(a => a.Percent is not null)} reporting a level)");
    }
}
