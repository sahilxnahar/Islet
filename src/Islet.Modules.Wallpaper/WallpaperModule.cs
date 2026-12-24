// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Wallpaper;

/// <summary>
/// A wallpaper for each screen, and a folder to rotate through.
///
/// Windows can already set one picture on every screen, so that is not what
/// this is for. It is for the two things Settings makes hard: a different
/// picture per screen, and a rotation whose interval you choose rather than
/// picking from a fixed list.
/// </summary>
public sealed partial class WallpaperModule : IConfigurableModule, IDisposable
{
    internal const string ShortcutId = "wallpaper.next";

    private readonly WallpaperOptions _options = WallpaperOptions.Load();
    private DispatcherTimer? _timer;

    public string Id => "wallpaper";

    public string Name => "Wallpaper";

    public string Description => "A picture per screen, and a folder to rotate through.";

    // Claims a shortcut. It changes no wallpaper until a folder has been chosen.
    public bool EnabledByDefault => true;

    public void Start()
    {
        ShortcutRegistry.Shared.Add(
            new ShortcutAction(ShortcutId, Name, "Next wallpaper",
                Default: new HotKey(HotKeyModifiers.Control | HotKeyModifiers.Alt, 0x57)), // W
            Next);

        StartOrStopTimer();
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        ShortcutRegistry.Shared.Remove(ShortcutId);

        // The wallpaper now on screen is deliberately left alone. Switching the
        // module off should stop Islet changing the desktop, not take back a
        // change the user can see and may well have chosen to keep.
    }

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }

    public object CreateSettingsView() => new WallpaperSettingsView(_options, this);

    /// <summary>Moves every screen on to its next picture.</summary>
    internal void Next()
    {
        var pictures = Pictures.In(_options.Folder);
        if (pictures.Count == 0) return;

        var screens = Wallpapers.Screens();

        if (!_options.DifferentPerScreen || screens.Count <= 1)
        {
            var one = Pictures.Next(pictures, Wallpapers.Current(null));
            if (one is not null) Wallpapers.Set(null, one);
            return;
        }

        // Each screen walks the same list from wherever it happens to be, so two
        // screens showing the same picture drift apart rather than marching in
        // step — which is the point of asking for a different one per screen.
        foreach (var screen in screens)
        {
            var next = Pictures.Next(pictures, Wallpapers.Current(screen.Id));
            if (next is not null) Wallpapers.Set(screen.Id, next);
        }
    }

    /// <summary>Called by the settings view when the folder or interval changes.</summary>
    internal void StartOrStopTimer()
    {
        _timer?.Stop();
        _timer = null;

        if (_options.EveryMinutes <= 0 || Pictures.In(_options.Folder).Count == 0) return;

        var app = Application.Current;
        if (app is null) return;

        _timer = new DispatcherTimer(DispatcherPriority.Background, app.Dispatcher)
        {
            Interval = TimeSpan.FromMinutes(_options.EveryMinutes),
        };
        _timer.Tick += (_, _) => Next();
        _timer.Start();
    }

    /// <summary>True while a rotation is actually scheduled. For the checks.</summary>
    internal bool Rotating => _timer?.IsEnabled == true;
}
