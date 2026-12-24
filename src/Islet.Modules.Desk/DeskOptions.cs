// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>What a corner does. The names go in the settings file, so they stay as they are.</summary>
internal enum CornerAction
{
    Nothing = 0,
    ShowDesktop = 1,
    TaskView = 2,
    Lock = 3,
    DisplayOff = 4,
    NotificationCentre = 5,
}

/// <summary>
/// The key that has to be held for a corner to count. Not the Windows key: letting go of
/// it opens Start, on top of whatever the corner had just done.
/// </summary>
internal enum CornerKey
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 3,

    /// <summary>More than one of them. Never a choice, only something a keyboard can be doing.</summary>
    Several = 4,
}

internal sealed class CornerSetting
{
    internal const int MinDwell = 0;
    internal const int MaxDwell = 2000;

    /// <summary>Shorter than this and the hand has not finished arriving.</summary>
    internal const int MinDisplayOffDwell = 500;

    public CornerAction Action { get; set; }

    public CornerKey Key { get; set; }

    public int DwellMs { get; set; } = 250;

    [JsonIgnore]
    internal int EffectiveDwell =>
        Action == CornerAction.DisplayOff ? Math.Max(DwellMs, MinDisplayOffDwell) : DwellMs;

    internal void Clamp()
    {
        if (!Enum.IsDefined(Action)) Action = CornerAction.Nothing;
        if (!Enum.IsDefined(Key) || Key == CornerKey.Several) Key = CornerKey.None;
        DwellMs = Math.Clamp(DwellMs, MinDwell, MaxDwell);
    }
}

/// <summary>
/// The settings, in <c>%APPDATA%\Islet\desk.json</c>. Everything in it is off until
/// somebody switches it on.
/// </summary>
internal sealed class DeskOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    internal static string FilePath => Path.Combine(Log.Directory, "desk.json");

    public bool HotCorners { get; set; }

    public CornerSetting TopLeft { get; set; } = new();

    public CornerSetting TopRight { get; set; } = new();

    public CornerSetting BottomLeft { get; set; } = new();

    public CornerSetting BottomRight { get; set; } = new();

    /// <summary>Whether a shortcut may hide a window and leave an icon in the tray for it.</summary>
    public bool HideToTray { get; set; }

    /// <summary>Whether a shortcut may keep a window above the others.</summary>
    public bool KeepOnTop { get; set; }

    /// <summary>Whether such a window gets a coloured edge, where Windows can draw one.</summary>
    public bool KeepOnTopEdge { get; set; } = true;

    internal CornerSetting For(ScreenCorner corner) => corner switch
    {
        ScreenCorner.TopLeft => TopLeft,
        ScreenCorner.TopRight => TopRight,
        ScreenCorner.BottomLeft => BottomLeft,
        _ => BottomRight,
    };

    internal static DeskOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new DeskOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"desk: settings unreadable ({ex.GetType().Name}), using defaults");
            return new DeskOptions();
        }
    }

    internal static DeskOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<DeskOptions>(text, Json) ?? new DeskOptions();

        // A hand-edited "topLeft": null is legal JSON and would otherwise be a crash later.
        options.TopLeft ??= new();
        options.TopRight ??= new();
        options.BottomLeft ??= new();
        options.BottomRight ??= new();
        options.Clamp();
        return options;
    }

    internal string ToJson() => JsonSerializer.Serialize(this, Json);

    private void Clamp()
    {
        foreach (var corner in Enum.GetValues<ScreenCorner>()) For(corner).Clamp();
    }

    internal void Save()
    {
        try
        {
            Clamp();
            AtomicFile.WriteAllText(FilePath, ToJson());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"desk: settings not saved ({ex.GetType().Name})");
        }
    }
}
