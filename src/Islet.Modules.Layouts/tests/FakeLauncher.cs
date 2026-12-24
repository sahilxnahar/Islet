// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;

namespace Islet.Modules.Layouts.Tests;

/// <summary>A Start menu that is a list, and pretend programs that put windows on a <see cref="FakeDesktop"/>.</summary>
internal sealed class FakeLauncher(FakeDesktop desktop) : ILauncher
{
    internal List<InstalledApp> Installed { get; } = [];

    internal List<string> Folders { get; } = [];

    /// <summary>What opening something puts on the desktop, by target. Absent means no window.</summary>
    internal Dictionary<string, OpenWindow> Shows { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What opening something answers, by target, for the ones that fail.</summary>
    internal Dictionary<string, string> Fails { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What opening something does besides, by target.</summary>
    internal Dictionary<string, Action> Does { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal List<string> Asked { get; } = [];

    /// <summary>How many windows there were each time, which shows whether one waited for the last.</summary>
    internal List<int> WindowsWhenAsked { get; } = [];

    internal ulong Free { get; set; } = ulong.MaxValue;

    internal int ListsRead { get; private set; }

    public IReadOnlyList<InstalledApp> Apps()
    {
        ListsRead++;
        return Installed;
    }

    public IReadOnlyList<string> OpenFolders() => Folders;

    public string OpensWith(string extension) => extension == ".docx" ? @"C:\Apps\word\word.exe" : "";

    public ulong FreeMemory() => Free;

    public string? Open(SetItem item, InstalledApp? app)
    {
        lock (Asked)
        {
            Asked.Add(item.Target);
            WindowsWhenAsked.Add(desktop.Open.Count);
        }

        if (Does.TryGetValue(item.Target, out var does)) does();
        if (Fails.TryGetValue(item.Target, out var why)) return why;
        if (item.Kind == SetItemKind.App && app is null) return "it is not installed on this computer";
        if (Shows.TryGetValue(item.Target, out var window)) desktop.Open = [.. desktop.Open, window];
        return null;
    }

    /// <summary>Puts a window up a little after it was started, as real programs do.</summary>
    internal void ShowsLater(string target, OpenWindow window, int milliseconds) => Does[target] = () =>
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Thread.Sleep(milliseconds);
            desktop.Open = [.. desktop.Open, window];
        });
}
