// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;
using Islet.Modules.Agents;
using Islet.Modules.Alerts;
using Islet.Modules.Audio;
using Islet.Modules.Automations;
using Islet.Modules.Bluetooth;
using Islet.Modules.Camera;
using Islet.Modules.Capture;
using Islet.Modules.Clipboard;
using Islet.Modules.Convert;
using Islet.Modules.Desk;
using Islet.Modules.Dictation;
using Islet.Modules.Display;
using Islet.Modules.DynamicIsland;
using Islet.Modules.EyeBreaks;
using Islet.Modules.Files;
using Islet.Modules.FocusGuard;
using Islet.Modules.FolderRules;
using Islet.Modules.Input;
using Islet.Modules.Layouts;
using Islet.Modules.Machine;
using Islet.Modules.MenuBar;
using Islet.Modules.Mixer;
using Islet.Modules.Network;
using Islet.Modules.Palette;
using Islet.Modules.Planner;
using Islet.Modules.Pomodoro;
using Islet.Modules.Power;
using Islet.Modules.Preview;
using Islet.Modules.Presenter;
using Islet.Modules.Quick;
using Islet.Modules.Radial;
using Islet.Modules.Shelf;
using Islet.Modules.Snap;
using Islet.Modules.Startup;
using Islet.Modules.Storage;
using Islet.Modules.TextReplace;
using Islet.Modules.TextTools;
using Islet.Modules.Timers;
using Islet.Modules.TrayTidy;
using Islet.Modules.Upkeep;
using Islet.Modules.Usage;
using Islet.Modules.Wallpaper;
using Islet.Modules.Watch;

namespace Islet.App;

/// <summary>
/// Every module there is. A new one is registered here and nowhere else: its page, its card
/// under Features, its row in the sidebar and its commands in the palette all come from it.
///
/// Apart from App, so that the checks can look at the same list the app starts with.
/// Making a module starts nothing.
/// </summary>
internal static class ModuleList
{
    internal static ModuleHost Create(Settings settings, bool expanded = false)
    {
        var host = new ModuleHost();
        host.Register(new DynamicIslandModule(settings) { StartExpanded = expanded });
        host.Register(new MenuBarModule(settings));
        host.Register(new MixerModule());
        host.Register(new GameModeModule(settings));

        // Off until asked for, like every module that watches something: this one
        // installs a system-wide keyboard hook.
        host.Register(new TextReplaceModule());

        // Both watch something too: the clipboard module hooks the clipboard chain
        // and keeps a history on disk, and conversion shells out to ffmpeg when asked.
        host.Register(new ClipboardModule());
        host.Register(new ConvertModule());

        // Tier 1 and 2: a command palette on a global hotkey, keyboard window
        // snapping, and a way to see the tray icons Windows hides.
        host.Register(new QuickModule());
        host.Register(new PaletteModule());
        host.Register(new SnapModule());

        // Saved arrangements of windows. Off by default, like Snap, because it moves them.
        host.Register(new LayoutsModule());

        // Hot corners, and hiding a window in the tray. On, with both of them off
        // inside it, so that each one has a single switch.
        host.Register(new DeskModule());
        host.Register(new TrayTidyModule());

        // Watches what the menu bar already reads and says something when the
        // machine has been in trouble for a while. Off until asked for: it is the
        // one module that can interrupt you.
        host.Register(new AlertsModule());
        host.Register(new BluetoothModule());

        // Mute every microphone at once. The mute key and Win+Alt+K only reach the
        // default device, so on a call with the laptop open and a headset plugged
        // in, the laptop's own array stays live and nobody tells you. Also an
        // output priority list, and keeping an unplug from being suddenly loud.
        // Off by default: it wants a hotkey and it changes which device plays.
        host.Register(new AudioModule());

        // A live picture of the webcam, on Ctrl+Alt+C. On by default, which is
        // safe here for a reason worth stating: enabling this module registers a
        // hot key and nothing else. The device is opened when the window opens
        // and released when it closes, so Islet is never why an indicator light
        // is on. If that ever stops being true, this default should change with it.
        host.Register(new CameraModule());

        // A picture per screen and a folder to rotate through. On by default:
        // like the camera, enabling it only registers a hot key — nothing moves
        // until there is a folder to move through, and there is none to begin with.
        host.Register(new WallpaperModule());

        // Brightness for every screen, including the external monitors Windows'
        // own slider cannot reach. On by default because it only reads until a
        // slider is moved; putting screens back at sign-in is the part that acts
        // unasked, and that stays off until somebody switches it on.
        host.Register(new DisplayModule());

        // Scroll inversion for the wheel without touching the trackpad, which
        // Windows cannot do at all: its only switch is per-device, needs
        // administrator and re-enumerates the device. Plus cleaning mode, which
        // locks input so the screen can be wiped. Off by default — it installs
        // system-wide hooks and changes which way the screen moves.
        host.Register(new InputModule());

        // Disk cleanup over a hard-coded allowlist of caches, and a face for
        // `winget upgrade`. Off by default because it deletes things, and nothing
        // is ever selected for deletion without being ticked first.
        host.Register(new UpkeepModule());

        // What is using the disk and the memory, as a map. Off by default: it can move files to
        // the Recycle Bin. Switched on it looks at nothing until its page is open.
        host.Register(new StorageModule());

        // Somewhere to put a file down between two folders, and a note that saves
        // itself. Off by default: it takes two hotkeys when it starts.
        host.Register(new ShelfModule());

        // Keeps a corner of a window you cannot see in the island. On by default,
        // which is unusual for something that can act — but with no watch saved it
        // starts no capture, makes no Direct3D device, and reads nothing. It is a
        // facility until you point it at a window.
        host.Register(new WatchModule());
        host.Register(new MachineModule());

        // What starts when you sign in, and what each one costs. It reads when its page
        // is opened and at no other time.
        host.Register(new StartupModule());

        // What this computer is connected by, and a speed test. It sends nothing until
        // somebody presses Run on its page.
        host.Register(new NetworkModule());

        // Countdown timers, a stopwatch and reminders. On by default: with nothing set it
        // reads no file and waits for nothing.
        host.Register(new TimersModule());

        // How long each app is in front. Off by default, because it is a record of what
        // somebody does. Encrypted, and in no log, backup or problem report.
        host.Register(new UsageModule());

        // Speech into text, on this computer. Off by default, because it opens the microphone,
        // and only ever between its shortcut and the end of the sentence.
        host.Register(new DictationModule());

        // What to do with text selected in another program, and reading it aloud. Off by
        // default: it takes a shortcut, and reads what is selected when that is pressed.
        host.Register(new TextToolsModule());

        // Rename many files, find duplicates, and see what has a file open. On by default:
        // it does nothing at all until a button on its page is pressed.
        host.Register(new FilesModule());

        // Rules that tidy folders such as Downloads. Off by default: it moves things nobody
        // is holding. A rule does nothing until somebody has seen what it would do.
        host.Register(new FolderRulesModule());

        // Space shows the file that is selected in File Explorer. Off by default: it listens
        // for a key everybody types, and PowerToys Peek and QuickLook answer the same one.
        host.Register(new PreviewModule());

        // Screenshots, text and colours from the screen. Off until asked for: ShareX and
        // PowerToys do the same, and somebody may have them already.
        host.Register(new CaptureModule());

        // Draw on the screen, zoom, dim the rest, show clicks and shortcut keys. Off until
        // asked for: PowerToys does some of it. Enabling it registers one shortcut; its thread
        // and windows are there only while one of the tools is on.
        host.Register(new PresenterModule());

        // What the laptop does when it is unplugged, and the theme by time of day. Off
        // until asked for: it changes the brightness, the power plan and the theme.
        var power = new PowerModule();
        host.Register(power);
        power.Connect(new ModulePauser(host, settings.IsModuleEnabled));

        // A focus block, counting down in the island. On by default, and it costs one
        // object until somebody starts one: no timer, no file read, and a shortcut
        // bound to nothing.
        host.Register(new PomodoroModule());

        // A reminder to look away from the screen. Off until asked for, because it interrupts.
        // One timer, four times a minute, while it is on.
        host.Register(new EyeBreaksModule());

        // To-dos, sticky notes and a month. Off until asked for: Windows has sticky notes of its
        // own, and most people a to-do list somewhere. One alarm for the next thing due.
        host.Register(new PlannerModule());

        // Offers to put a distracting app away during a focus block. Off until asked for, because
        // it interrupts. It looks at which window is in front only while a block is on.
        host.Register(new FocusGuardModule());

        // A ring of actions at the cursor, drawn from the palette's command list so
        // the two cannot drift apart. Off by default: it takes a chord.
        host.Register(new RadialModule());

        // What your coding agents are doing. On by default, and it costs one object
        // until you open its page — the scan belongs to the view and runs only while
        // the view is on screen.
        host.Register(new AgentsModule());

        // "When this happens, do that", with what the other modules offer the palette. Off by
        // default: it does things nobody pressed a button for.
        host.Register(new AutomationsModule());

        return host;
    }
}
