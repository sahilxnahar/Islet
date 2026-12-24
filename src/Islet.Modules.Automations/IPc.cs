// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Automations;

/// <summary>The things Windows can be asked to say something about. Only what a rule needs is listened to.</summary>
[Flags]
internal enum Source
{
    None = 0,
    Cable = 1,
    Battery = 2,

    /// <summary>A window opened, closed or came to the front.</summary>
    Windows = 4,

    Unlock = 8,
    Wake = 16,
    Monitors = 32,
    Sound = 64,
    Wifi = 128,

    /// <summary>The clock or the time zone was changed.</summary>
    Clock = 256,
}

/// <summary>A program with a window open.</summary>
/// <param name="Key">Its file name in small letters. Never its folder, which can hold somebody's name.</param>
/// <param name="Window">One of its windows. What is in the title is never read.</param>
internal readonly record struct OpenApp(string Key, IntPtr Window);

/// <summary>A monitor or a sound device.</summary>
internal readonly record struct Thing(string Id, string Name);

/// <summary>
/// Everything this module asks of Windows. A seam: the checks have a pretend one, with a
/// cable they can pull out and a clock they can move.
/// </summary>
internal interface IPc : IDisposable
{
    /// <summary>Time since the computer started, sleep included. Nobody can set it.</summary>
    TimeSpan Elapsed { get; }

    DateTime UtcNow { get; }

    TimeZoneInfo Zone { get; }

    /// <summary>How long since the keyboard, mouse or touch screen was last used.</summary>
    TimeSpan Idle { get; }

    /// <summary>Whether something is asking Windows to keep the screen on, as a film or a call does.</summary>
    bool IsScreenHeldOn { get; }

    BatteryStatus Power { get; }

    /// <summary>Programs with a window, hidden and minimised ones apart. One entry for each program.</summary>
    IReadOnlyList<OpenApp> OpenApps();

    /// <summary>
    /// The program in front. An empty key for the desktop, and null for the parts of Windows
    /// that come and go over everything, such as the Start menu.
    /// </summary>
    OpenApp? Front();

    /// <summary>Whether a program is running, with a window or without.</summary>
    bool IsRunning(string key);

    IReadOnlyList<Thing> Monitors { get; }

    IReadOnlyList<Thing> SoundDevices { get; }

    /// <summary>The network Wi-Fi is on, or empty.</summary>
    string Wifi { get; }

    /// <summary>
    /// The window somebody is working in, or zero. Never Islet's own, the desktop or the taskbar.
    /// </summary>
    /// <param name="beneathIslet">Look under Islet's window, which is in front because a button on it was pressed.</param>
    IntPtr WindowInFront(bool beneathIslet);

    /// <summary>Whether that window is still there and still that program's.</summary>
    bool Belongs(IntPtr window, string key);

    /// <summary>Listens to exactly these from now on, and holds nothing for any other.</summary>
    void Listen(Source wanted);

    /// <summary>Something may have changed there. On the thread that made this, and only for what is listened to.</summary>
    event Action<Source>? Changed;

    /// <summary>Once, replacing whatever was asked for before. Null for never.</summary>
    void RingIn(TimeSpan? time);

    event Action? Rang;
}
