// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Text;

namespace Islet.Core;

/// <summary>What sort of thing an accessory is, as far as Windows will say.</summary>
public enum AccessoryKind
{
    /// <summary>Windows gave no category we recognise, and the name did not help.</summary>
    Unknown = 0,
    Mouse = 1,
    Keyboard = 2,
    Headset = 3,
    Speaker = 4,
    Controller = 5,
    Pen = 6,
    Phone = 7,
}

/// <summary>
/// One wireless accessory and, if it says, how much charge it has left.
/// </summary>
/// <param name="Id">
/// Stable for as long as the device stays paired — the container id where Windows
/// gives one, the device instance id otherwise. It is the key the alerts engine
/// hangs its per-device state on, so it has to survive the device being switched
/// off and switched on again.
///
/// <para>It is also derived from the hardware address, which makes it personal
/// data. Nothing in Islet writes it to a file or to the log; see the note on
/// privacy in <see cref="AccessoryBattery"/>.</para>
/// </param>
/// <param name="Name">What Windows Settings calls it. Never empty — a device with
/// no name of its own gets a plain label for its kind.</param>
/// <param name="Percent">
/// Null when the device does not report a level, which is the common case and the
/// whole reason this is nullable. A device that reports nothing must never read as
/// a device at zero per cent: one is silence, the other is an emergency.
/// </param>
public readonly record struct Accessory(string Id, string Name, AccessoryKind Kind, int? Percent);

/// <summary>
/// The charge left in wireless mice, keyboards, headsets, controllers and phones.
///
/// <para><b>Where the number comes from.</b> The device property
/// <c>{104EA319-6EE2-4701-BD47-8DDBF425BBE5}</c> property 2, read through SetupAPI.
/// It is undocumented and absent from every public header, but it is the number
/// Windows Settings itself prints beside a Bluetooth device, it costs a few
/// milliseconds, and it needs no elevation and no capability declaration. The
/// alternatives — opening each HID device and calling <c>HidP_GetUsageValue</c>
/// against the power usage page, or walking the GATT battery service through
/// <c>Windows.Devices.Bluetooth</c> — are both a great deal more code for devices
/// this property already covers. They would add the devices it does not cover,
/// which is the honest argument for doing them later; see the README.</para>
///
/// <para><b>It is a cached value, not a live reading.</b> A neighbouring property
/// under the same key holds the time the level was last updated, and on the machine
/// this was written on that timestamp was nine hours old while the device sat
/// connected the whole time. Windows refreshes the level when the device volunteers
/// it, which for most accessories is minutes to hours apart. Two consequences, both
/// of which shape the alerts rule: polling faster than about a minute buys nothing,
/// and a sustain period here is not filtering a spike the way it does for processor
/// load — it is guarding against a single bad read while a device reconnects.</para>
///
/// <para><b>One entry per device, not per device node.</b> This matters more than it
/// sounds. The one Bluetooth accessory paired to the development machine spreads
/// itself over twenty-three device nodes — a GATT node, nine service nodes, a
/// hands-free node, two transport nodes — and all twenty-three carry the same
/// container id. Reporting device nodes would report one phone twenty-three times.
/// So nodes are grouped by container and each container is one accessory.</para>
///
/// <para><b>Privacy.</b> A device name is the user's own ("Sam's headphones") and
/// an id carries the hardware address. Neither is ever logged, and neither is ever
/// written to a settings file: the alerts engine keys its state on the id in memory
/// only, and the one log line an accessory alert produces is deliberately written
/// without the name. Nothing here reaches the network.</para>
/// </summary>
public static partial class AccessoryBattery
{
    /// <summary>
    /// Every present accessory that either reports a level or is one of the device
    /// categories that ought to, emptiest first. Empty when nothing is paired, which
    /// on most desktops is the permanent and correct answer.
    /// </summary>
    public static IReadOnlyList<Accessory> Read() => Group(Sweep());

    // ------------------------------------------------------------------
    // The pure half: grouping, classification, and what counts as a level.
    //
    // Everything below this line down to the Win32 section is a function of its
    // arguments and nothing else, which is the only reason any of it can be checked
    // on a machine with no wireless accessory attached to it.
    // ------------------------------------------------------------------

    /// <summary>One row straight off a device node, before anything is made of it.</summary>
    internal readonly record struct DeviceNode(
        string InstanceId,
        Guid ContainerId,
        string? Name,
        string? Category,
        byte? RawLevel);

    /// <summary>
    /// A level we are willing to believe.
    ///
    /// Zero is a real reading and a flat battery, so it cannot be used as the
    /// "unknown" marker. Anything above 100 is a driver filling in a blank — 255 is
    /// the usual one — and becomes null rather than being clamped to 100, because
    /// clamping would turn "no idea" into "full" and hide the device.
    /// </summary>
    internal static int? LevelFrom(byte? raw) => raw is { } value && value <= 100 ? value : null;

    /// <summary>
    /// Windows' own container category, which is the only classification signal here
    /// that is not guesswork.
    ///
    /// Only <c>Communication.Phone</c> was seen on real hardware while this was
    /// written, so every other arm is reasoned from the documented vocabulary rather
    /// than observed. That is why an unrecognised <c>Input.*</c> still returns
    /// Unknown rather than a guess: being wrong about what a device is would put the
    /// wrong word in a notification.
    /// </summary>
    internal static AccessoryKind KindFromCategory(string? category) => category?.Trim() switch
    {
        null or "" => AccessoryKind.Unknown,
        var c when Is(c, "Input.Mouse") => AccessoryKind.Mouse,
        var c when Is(c, "Input.Keyboard") => AccessoryKind.Keyboard,
        var c when Is(c, "Input.Gamepad") || Is(c, "Input.Joystick") => AccessoryKind.Controller,
        var c when Is(c, "Input.Pen") || Is(c, "Input.Stylus") => AccessoryKind.Pen,
        var c when Is(c, "Audio.Headset") || Is(c, "Audio.Headphone") => AccessoryKind.Headset,
        var c when Is(c, "Audio.Speaker") => AccessoryKind.Speaker,
        var c when Is(c, "Communication.Phone") => AccessoryKind.Phone,
        _ => AccessoryKind.Unknown,
    };

    private static bool Is(string category, string token) =>
        category.Equals(token, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The fallback, for the many devices Windows files under no category at all.
    ///
    /// Matching on a name is guesswork and is treated as such: it runs only when the
    /// category said nothing, and a name that matches nothing stays Unknown. Users
    /// rename their devices, and the alerts message reads perfectly well without a
    /// noun for the kind.
    /// </summary>
    internal static AccessoryKind KindFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return AccessoryKind.Unknown;

        // Ordinal-ignore-case throughout: these are English product-name tokens, and
        // a culture-sensitive comparison here would behave differently in Turkish
        // for no gain.
        bool Has(string token) => name.Contains(token, StringComparison.OrdinalIgnoreCase);

        if (Has("mouse")) return AccessoryKind.Mouse;
        if (Has("keyboard") || Has("keypad")) return AccessoryKind.Keyboard;
        if (Has("headset") || Has("headphone") || Has("earbud") || Has("airpod") || Has("buds"))
            return AccessoryKind.Headset;
        if (Has("controller") || Has("gamepad") || Has("joystick") || Has("dualsense") || Has("dualshock"))
            return AccessoryKind.Controller;
        if (Has("speaker") || Has("soundbar")) return AccessoryKind.Speaker;
        if (Has("stylus") || Has("pen")) return AccessoryKind.Pen;

        return AccessoryKind.Unknown;
    }

    /// <summary>
    /// A plain word for a kind — for a device that has no name of its own, and for
    /// the headline of an alert about one. Public because the alerts module writes
    /// "Mouse battery is low" with it.
    /// </summary>
    public static string LabelFor(AccessoryKind kind) => kind switch
    {
        AccessoryKind.Mouse => "Mouse",
        AccessoryKind.Keyboard => "Keyboard",
        AccessoryKind.Headset => "Headset",
        AccessoryKind.Speaker => "Speaker",
        AccessoryKind.Controller => "Controller",
        AccessoryKind.Pen => "Pen",
        AccessoryKind.Phone => "Phone",
        _ => "Accessory",
    };

    /// <summary>
    /// Whether a node is worth considering at all.
    ///
    /// Two ways in, and the second is narrower than it looks. A node that reports a
    /// level is in, whatever it is. Otherwise it is in only when Windows has filed it
    /// under a category this code maps to a kind — which deliberately excludes the
    /// bare "Audio" category, because on the development machine that is the laptop's
    /// own speakers and a built-in speaker is not an accessory with a battery.
    /// </summary>
    internal static bool IsCandidate(DeviceNode node) =>
        node.RawLevel is not null || KindFromCategory(node.Category) != AccessoryKind.Unknown;

    /// <summary>
    /// Device nodes in, accessories out: filter to candidates, group by container,
    /// and settle on one name, one kind and one level for each.
    /// </summary>
    internal static IReadOnlyList<Accessory> Group(IEnumerable<DeviceNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        // Keyed by container where there is one. A built-in device gets the all-zero
        // container id, and so would every other one, so those fall back to their own
        // instance id and stay separate.
        var groups = new Dictionary<string, List<DeviceNode>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        foreach (var node in nodes)
        {
            if (!IsCandidate(node)) continue;

            var key = node.ContainerId == Guid.Empty
                ? node.InstanceId
                : node.ContainerId.ToString();

            if (string.IsNullOrEmpty(key)) continue;

            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
                order.Add(key);
            }

            list.Add(node);
        }

        var result = new List<Accessory>(groups.Count);

        foreach (var key in order)
        {
            var group = groups[key];

            // The lowest believable level in the container. Several nodes of one
            // device can carry the property and a warning should act on the worst of
            // them; in practice they agree.
            int? percent = null;
            DeviceNode? source = null;

            foreach (var node in group)
            {
                if (LevelFrom(node.RawLevel) is not { } level) continue;
                if (percent is not null && level >= percent) continue;

                percent = level;
                source = node;
            }

            // The kind comes from whichever node Windows bothered to categorise,
            // which is often not the node carrying the level.
            var kind = AccessoryKind.Unknown;
            foreach (var node in group)
            {
                kind = KindFromCategory(node.Category);
                if (kind != AccessoryKind.Unknown) break;
            }

            // The name of the node that supplied the level is the one the user sees
            // beside that level in Windows Settings, so it is the one to echo back.
            var name = Clean(source?.Name)
                       ?? group.Select(n => Clean(n.Name)).FirstOrDefault(n => n is not null);

            if (kind == AccessoryKind.Unknown) kind = KindFromName(name);

            result.Add(new Accessory(key, name ?? LabelFor(kind), kind, percent));
        }

        // Emptiest first, devices that say nothing last, then by name so that the
        // order is the same on every sweep and a list in the UI does not shuffle.
        result.Sort(static (a, b) =>
        {
            if (a.Percent != b.Percent)
            {
                if (a.Percent is null) return 1;
                if (b.Percent is null) return -1;
                return a.Percent.Value.CompareTo(b.Percent.Value);
            }

            // Ordinal: this is only a tie-break between two devices reading the same
            // percentage, and a stable order matters more here than an alphabet.
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        return result;
    }

    private static string? Clean(string? name)
    {
        var text = name?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    // ------------------------------------------------------------------
    // The Win32 half.
    // ------------------------------------------------------------------

    /// <summary>
    /// Every present device node, with the four properties this file cares about.
    ///
    /// All of them, rather than the Bluetooth enumerators only. Measured on the
    /// development machine: 210 present nodes swept in 3 ms, against 0.6 ms for
    /// BTHENUM, BTHLE and BTHLEDEVICE together. Two and a half milliseconds once a
    /// minute is not worth guessing a list of enumerator names for — a mouse on a
    /// vendor dongle is not on any of them, and sweeping everything means the filter
    /// is "does it report a battery level", which cannot be wrong about where to look.
    /// </summary>
    private static List<DeviceNode> Sweep()
    {
        var nodes = new List<DeviceNode>();

        nint set;

        try
        {
            set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Windows without SetupAPI is not a thing, but a stripped container might
            // be. Say so once rather than throwing out of a sensor.
            WarnOnce();
            return nodes;
        }

        if (set == InvalidHandle) return nodes;

        try
        {
            var data = new SpDevinfoData { cbSize = Marshal.SizeOf<SpDevinfoData>() };

            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref data); index++)
            {
                data.cbSize = Marshal.SizeOf<SpDevinfoData>();

                var level = ReadByte(set, ref data, BatteryKey);
                var category = ReadStringList(set, ref data, CategoryKey);

                // The overwhelming majority of the sweep is PCI bridges and the like.
                // Skipping them before reading the two dearer string properties is
                // what keeps the whole pass in single-figure milliseconds.
                if (level is null && category is null) continue;

                nodes.Add(new DeviceNode(
                    InstanceId: ReadString(set, ref data, InstanceIdKey) ?? string.Empty,
                    ContainerId: ReadGuid(set, ref data, ContainerIdKey) ?? Guid.Empty,
                    Name: ReadString(set, ref data, NameKey),
                    Category: category,
                    RawLevel: level));
            }
        }
        finally
        {
            _ = SetupDiDestroyDeviceInfoList(set);
        }

        return nodes;
    }

    private static bool _warned;

    private static void WarnOnce()
    {
        if (_warned) return;
        _warned = true;
        Log.Write("accessory battery: SetupAPI unavailable, accessory levels off");
    }

    private static byte? ReadByte(nint set, ref SpDevinfoData data, DevPropKey key)
    {
        Span<byte> buffer = stackalloc byte[4];

        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer, 4, out var required, 0))
            return null;

        return type == DevpropTypeByte && required >= 1 ? buffer[0] : null;
    }

    private static string? ReadString(nint set, ref SpDevinfoData data, DevPropKey key)
    {
        Span<byte> buffer = stackalloc byte[512];

        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer,
                (uint)buffer.Length, out var required, 0))
        {
            return null;
        }

        if (type != DevpropTypeString || required < 2) return null;

        var length = (int)Math.Min(required, (uint)buffer.Length);
        var text = Encoding.Unicode.GetString(buffer[..length]).TrimEnd('\0');
        return text.Length > 0 ? text : null;
    }

    /// <summary>
    /// The first string of a REG_MULTI_SZ-style property.
    ///
    /// The container category is a list, and a device can be in more than one, but
    /// the first is the one Windows treats as primary and the only one Settings
    /// shows.
    /// </summary>
    private static string? ReadStringList(nint set, ref SpDevinfoData data, DevPropKey key)
    {
        Span<byte> buffer = stackalloc byte[512];

        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer,
                (uint)buffer.Length, out var required, 0))
        {
            return null;
        }

        if (type != DevpropTypeStringList || required < 2) return null;

        var length = (int)Math.Min(required, (uint)buffer.Length);
        var text = Encoding.Unicode.GetString(buffer[..length]);
        var end = text.IndexOf('\0', StringComparison.Ordinal);
        if (end >= 0) text = text[..end];

        return text.Length > 0 ? text : null;
    }

    private static Guid? ReadGuid(nint set, ref SpDevinfoData data, DevPropKey key)
    {
        Span<byte> buffer = stackalloc byte[16];

        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer, 16, out var required, 0))
            return null;

        return type == DevpropTypeGuid && required >= 16 ? new Guid(buffer) : null;
    }

    private static readonly nint InvalidHandle = -1;

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;

    private const uint DevpropTypeByte = 0x00000003;
    private const uint DevpropTypeGuid = 0x0000000D;
    private const uint DevpropTypeString = 0x00000012;
    private const uint DevpropTypeStringList = 0x00002012;

    /// <summary>
    /// The battery level. Undocumented, and the only unelevated route to the number
    /// Windows Settings shows.
    /// </summary>
    private static readonly DevPropKey BatteryKey =
        new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);

    /// <summary>DEVPKEY_DeviceContainer_Category.</summary>
    private static readonly DevPropKey CategoryKey =
        new(new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 90);

    /// <summary>DEVPKEY_NAME.</summary>
    private static readonly DevPropKey NameKey =
        new(new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 10);

    /// <summary>DEVPKEY_Device_ContainerId.</summary>
    private static readonly DevPropKey ContainerIdKey =
        new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);

    /// <summary>DEVPKEY_Device_InstanceId.</summary>
    private static readonly DevPropKey InstanceIdKey =
        new(new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 256);

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevinfoData
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [LibraryImport("setupapi.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint SetupDiGetClassDevsW(
        IntPtr classGuid, string? enumerator, IntPtr parent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInfo(nint set, uint index, ref SpDevinfoData data);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDevicePropertyW(
        nint set,
        ref SpDevinfoData data,
        ref DevPropKey key,
        out uint propertyType,
        Span<byte> buffer,
        uint bufferSize,
        out uint requiredSize,
        uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint set);
}
