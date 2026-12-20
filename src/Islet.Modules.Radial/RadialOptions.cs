// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Modules.Radial;

/// <summary>
/// What one slot holds.
///
/// Three shapes, distinguished by which fields are set rather than by a kind tag,
/// because a tag that can disagree with the fields is a third thing to keep right:
///
/// * empty — no command, no children;
/// * an action — a palette command id;
/// * a sub-ring — children, and no command of its own.
/// </summary>
internal sealed class RadialSlot
{
    /// <summary>
    /// The palette command this runs, by <see cref="Islet.Modules.Palette.PaletteCommand.Id"/>.
    ///
    /// An id, never a captured delegate. The palette builds its commands fresh
    /// every time so their wording reads the machine as it is now — "switch to the
    /// dark theme" only while you are in the light one — and a radial menu holding
    /// its own copy of that list would start lying the moment anything changed.
    /// </summary>
    public string? CommandId { get; set; }

    /// <summary>
    /// What to draw on the slot.
    ///
    /// Saved rather than looked up, and that is a deliberate trade. Building the
    /// palette's command list reads the Recycle Bin's size and the TCP table, which
    /// is fine for a window you are about to type into and not fine for a menu
    /// whose entire claim is that it is already open by the time you have thought
    /// about it. So the ring draws from this, and the command list is built once,
    /// after a release, on the way to running something.
    ///
    /// The cost is that a slot's wording can go stale against a toggle's current
    /// state. The settings page refreshes it whenever it is opened.
    /// </summary>
    public string? Label { get; set; }

    /// <summary>A Segoe Fluent Icons glyph, cached the same way and for the same reason.</summary>
    public string? Glyph { get; set; }

    /// <summary>
    /// The slots of the sub-ring this opens, or null when this is not a sub-ring.
    ///
    /// One level, and no more. A second level stops being faster than a menu — you
    /// are no longer flicking, you are navigating — and the whole reason to build
    /// this rather than another list goes away. <see cref="RadialOptions.Normalise"/>
    /// enforces it on load rather than trusting the file.
    /// </summary>
    public List<RadialSlot>? Children { get; set; }

    [JsonIgnore]
    public bool IsSubMenu => Children is { Count: > 0 };

    [JsonIgnore]
    public bool IsEmpty => !IsSubMenu && string.IsNullOrWhiteSpace(CommandId);

    internal RadialSlot Copy() => new()
    {
        CommandId = CommandId,
        Label = Label,
        Glyph = Glyph,
        Children = Children?.ConvertAll(c => c.Copy()),
    };
}

/// <summary>
/// This module's settings, in <c>%APPDATA%\Islet\radial-settings.json</c>.
///
/// Its own file rather than the shared one for the same reason the display module
/// has one: the interesting part is a list of slots with a list of slots inside it,
/// and that does not belong in a flat settings bag.
/// </summary>
internal sealed class RadialOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "radial-settings.json");

    /// <summary>
    /// How many slots the ring has. Eight by default: 45 degrees each, which is
    /// wide enough that a careless flick still lands where it was aimed.
    /// </summary>
    public int Slots { get; set; } = RadialGeometry.DefaultSlots;

    /// <summary>How far out, in pixels, before anything is selected.</summary>
    public double DeadZone { get; set; } = RadialGeometry.DefaultDeadZone;

    /// <summary>
    /// Whether letting go of the shortcut's modifiers runs the selected slot.
    ///
    /// On, because it is the interaction the ring is for: hold, flick, let go. Off
    /// turns it into a menu that waits for a click, which is what someone using a
    /// pen or a trackpad may well want.
    /// </summary>
    public bool CommitOnRelease { get; set; } = true;

    /// <summary>The ring, in order from twelve o'clock, clockwise.</summary>
    public List<RadialSlot> Items { get; set; } = [];

    /// <summary>
    /// Brings a loaded file into a state the rest of the module can assume:
    /// a legal slot count, a legal dead zone, exactly that many slots in the list,
    /// and nothing nested more than one deep.
    ///
    /// Called on load and before every save, so a hand-edited file and a file this
    /// module wrote are the same thing by the time anything reads them.
    /// </summary>
    internal RadialOptions Normalise()
    {
        Slots = RadialGeometry.ClampSlots(Slots);
        DeadZone = RadialGeometry.ClampDeadZone(DeadZone);

        Items ??= [];
        while (Items.Count < Slots) Items.Add(new RadialSlot());
        if (Items.Count > Slots) Items.RemoveRange(Slots, Items.Count - Slots);

        for (var i = 0; i < Items.Count; i++)
        {
            Items[i] ??= new RadialSlot();
            var slot = Items[i];

            if (slot.Children is null) continue;

            // Grandchildren go, and the slot keeps its children. Dropping the whole
            // sub-ring instead would punish someone for one bad entry in a file
            // they probably edited by hand.
            foreach (var child in slot.Children)
            {
                child.Children = null;
            }

            slot.Children.RemoveAll(c => c is null || c.IsEmpty);
            if (slot.Children.Count == 0) slot.Children = null;

            // A slot cannot be both. Children win: somebody who built a sub-ring
            // meant the sub-ring.
            if (slot.IsSubMenu) slot.CommandId = null;
        }

        return this;
    }

    /// <summary>
    /// The ring everyone gets before they have chosen anything.
    ///
    /// Eight slots of things that are safe to run by accident. Nothing that sleeps
    /// the machine, empties the Recycle Bin or locks the screen: a flick is easy to
    /// make by mistake while you are learning what is where, and the first mistake
    /// should cost nothing worse than a settings page opening.
    /// </summary>
    internal static RadialOptions Defaults()
    {
        var options = new RadialOptions
        {
            Items =
            [
                new RadialSlot { CommandId = "theme", Label = "Light / dark", Glyph = "\uE793" },
                new RadialSlot { CommandId = "keep-awake", Label = "Keep awake", Glyph = "\uE945" },
                new RadialSlot { CommandId = "hidden-files", Label = "Hidden files", Glyph = "\uE8B7" },
                new RadialSlot { CommandId = "file-extensions", Label = "Extensions", Glyph = "\uE8A5" },
                new RadialSlot
                {
                    Label = "Settings",
                    Glyph = "\uE713",
                    Children =
                    [
                        new RadialSlot { CommandId = "settings-display", Label = "Display", Glyph = "\uE713" },
                        new RadialSlot { CommandId = "settings-sound", Label = "Sound", Glyph = "\uE713" },
                        new RadialSlot { CommandId = "settings-bluetooth", Label = "Bluetooth", Glyph = "\uE713" },
                        new RadialSlot { CommandId = "settings-power", Label = "Power", Glyph = "\uE945" },
                        new RadialSlot { CommandId = "settings-apps", Label = "Apps", Glyph = "\uE713" },
                        new RadialSlot { CommandId = "settings-startup", Label = "Startup", Glyph = "\uE713" },
                    ],
                },
                new RadialSlot { CommandId = "taskbar-autohide", Label = "Taskbar", Glyph = "\uE700" },
                new RadialSlot { CommandId = "desktop-icons", Label = "Desktop icons", Glyph = "\uE8B7" },
                new RadialSlot { CommandId = "islet-log", Label = "Islet's folder", Glyph = "\uE8B7" },
            ],
        };

        return options.Normalise();
    }

    internal static RadialOptions Load() => Load(FilePath);

    /// <summary>
    /// The path is a parameter so the checks can round-trip a file in %TEMP%
    /// without going anywhere near the settings of a live install.
    /// </summary>
    internal static RadialOptions Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return Defaults();

            var text = File.ReadAllText(path);

            // An empty file is not a damaged one, and the difference matters
            // because the other branch writes a line into the app's log that reads
            // like corruption. A zero-byte settings file is what an interrupted
            // write leaves behind, and it means exactly what no file at all means.
            //
            // This was a wrong comment before it was a fix: it claimed an empty
            // file "deserialises to null rather than throwing". It does not —
            // System.Text.Json throws JsonException on an empty input, and only
            // the literal text "null" gives back null. So the benign case was
            // taking the loud path, and the live app had logged
            // "radial: settings unreadable (JsonException), using defaults"
            // six times over an empty file that nothing was wrong with.
            if (string.IsNullOrWhiteSpace(text)) return Defaults();

            var loaded = JsonSerializer.Deserialize<RadialOptions>(text, Json);

            // The literal "null", which is valid JSON and no settings at all.
            return loaded is null ? Defaults() : loaded.Normalise();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Core.Log.Write($"radial: settings unreadable ({ex.GetType().Name}), using defaults");
            return Defaults();
        }
    }

    internal void Save() => Save(FilePath);

    internal void Save(string path)
    {
        try
        {
            Normalise();

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Log.Write($"radial: settings not saved ({ex.GetType().Name})");
        }
    }
}
