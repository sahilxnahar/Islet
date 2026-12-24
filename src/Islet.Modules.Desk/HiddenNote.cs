// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// One window that has been hidden or kept on top, in enough detail to be sure of finding the same one
/// again: handles are reused, and so are process ids. No title, because titles are private
/// and this is a file on a disk.
/// </summary>
internal sealed record HiddenWindow(long Handle, uint ProcessId, long ProcessStarted, string ClassName)
{
    /// <summary>Not written down: it is <see cref="Handle"/> in the type Windows takes.</summary>
    internal IntPtr Hwnd => checked((IntPtr)Handle);

    /// <summary>A console window reports whichever program is using it, and that changes.</summary>
    private const string Console = "ConsoleWindowClass";

    /// <summary>
    /// Whether the window this handle names today is the one that was hidden. Null when
    /// the handle names nothing any more.
    /// </summary>
    internal bool IsStill(HiddenWindow? now) =>
        now is not null && now.Handle == Handle && now.ClassName == ClassName &&
        (ClassName == Console || (now.ProcessId == ProcessId && now.ProcessStarted == ProcessStarted));
}

/// <summary>
/// What is hidden right now, on disk, written before anything is hidden and rewritten as
/// windows come back. If Islet is killed, this is the only thing that knows. A second file
/// of the same kind holds the windows being kept on top.
/// </summary>
internal sealed class HiddenNote
{
    private readonly string _path;

    internal static string DefaultPath => Path.Combine(Log.Directory, "hidden-windows.json");

    internal static string OnTopPath => Path.Combine(Log.Directory, "windows-on-top.json");

    internal HiddenNote(string path) => _path = path;

    internal IReadOnlyList<HiddenWindow> Read()
    {
        try
        {
            return File.Exists(_path) ? Parse(File.ReadAllText(_path)) : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"desk: a list of windows could not be read ({ex.GetType().Name})");
            return [];
        }
    }

    internal static IReadOnlyList<HiddenWindow> Parse(string text) =>
        [.. (JsonSerializer.Deserialize<List<HiddenWindow?>>(text) ?? []).FindAll(w => w is { ClassName: not null })!];

    /// <summary>False if it could not be written, in which case nothing may be hidden.</summary>
    internal bool Write(IReadOnlyList<HiddenWindow> windows)
    {
        try
        {
            if (windows.Count == 0) File.Delete(_path);
            else AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(windows));
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return windows.Count == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"desk: a list of windows could not be written ({ex.GetType().Name})");
            return false;
        }
    }
}
