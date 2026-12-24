// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.Radial;

/// <summary>
/// A ring of actions at the pointer: hold the chord, flick towards one, let go.
///
/// The claim a radial menu makes is that it is faster than a list, and the reason
/// is not that it looks better. A list makes you read, find and then aim at a
/// position. A ring makes you point in a direction — and a direction can be aimed
/// at before you have read anything, which is why people get fast at these in a
/// day. The whole of that claim rests on the selection following the *angle* from
/// where the pointer already is, so <see cref="RadialGeometry"/> is the part of
/// this module worth checking, and the checks are mostly about it.
///
/// Every action in it comes from the command palette. That is not laziness: it is
/// what stops a second list of actions growing beside the first one and slowly
/// disagreeing with it.
///
/// Off by default, like the palette and for the same reason: it takes a global
/// shortcut, and a shortcut claimed on a first run is one taken from whatever the
/// person already had on it.
/// </summary>
public sealed partial class RadialModule : IModule, IConfigurableModule
{
    /// <summary>The name this module's shortcut is registered under.</summary>
    internal const string ShortcutId = "radial.open";
    /// <summary>
    /// Ctrl+Alt+R. Named rather than written into the registration below, so the
    /// checks can hold it against <see cref="ShadowedShortcuts"/> -- this was
    /// Ctrl+Shift+Space, which is a parameter hint in most editors, and nothing
    /// would have noticed because RegisterHotKey accepts it happily.
    /// </summary>
    public static HotKey DefaultShortcut { get; } =
        new(HotKeyModifiers.Control | HotKeyModifiers.Alt, 0x52 /* R */);


    private RadialOptions _options = RadialOptions.Load();
    private RadialWindow? _window;
    private bool _running;

    public string Id => "radial";

    public string Name => "Radial menu";

    public string Description =>
        "A ring of actions at the mouse pointer. Hold the shortcut, flick towards one and " +
        "let go — the direction is the target, so you never have to read a list or aim at it.";

    /// <summary>
    /// Off until asked for. It takes a global shortcut, and it draws over whatever
    /// you are working in.
    /// </summary>
    public bool EnabledByDefault => false;

    internal RadialOptions Options => _options;

    /// <summary>What the shortcut is bound to, for the hold-and-release to read.</summary>
    internal HotKey Shortcut { get; private set; }

    public void Start()
    {
        if (_running) return;
        _running = true;

        _options = RadialOptions.Load();

        // Through the registry, not RegisterHotKey: it is the one place in the
        // process that talks to Windows about hot keys, and the only reason the
        // shortcuts page can show what Islet has taken.
        ShortcutRegistry.Shared.Add(
            new ShortcutAction(
                ShortcutId,
                "Tools",
                "Open the radial menu",
                DefaultShortcut),
            OnShortcut);

        ShortcutRegistry.Shared.Changed += OnShortcutsChanged;
        ReadShortcut();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        ShortcutRegistry.Shared.Changed -= OnShortcutsChanged;
        ShortcutRegistry.Shared.Remove(ShortcutId);

        // Closed, not hidden. Stop means giving everything back, and a hidden
        // layered window still holds a handle and a surface to draw into.
        if (_window is not null)
        {
            _window.Dismissed -= OnDismissed;
            _window.Close();
            _window = null;
        }
    }

    public object CreateSettingsView() => new RadialSettingsView(this);

    /// <summary>
    /// Opens the ring at the pointer, with no chord. Public so the settings page
    /// can offer a "show me" button — a ring you cannot see while you are
    /// arranging it is a ring you arrange badly.
    ///
    /// No chord, deliberately, and this was a real bug before it was a comment.
    /// Passing the shortcut's own modifiers here meant the ring armed as soon as
    /// the pointer left the dead zone and then found those modifiers were not
    /// being held — because nobody had pressed them, the button had been
    /// clicked — and ran whatever the pointer happened to be aimed at. The live
    /// harness caught it by switching the machine's keep-awake on. Opened this
    /// way the ring waits for a click or a key, which is what somebody arranging
    /// their slots wants anyway.
    /// </summary>
    public void Open() => Open(HotKeyModifiers.None);

    private void OnShortcut()
    {
        // The shortcut's callback can arrive on the hot key service's own thread,
        // and a window may only be touched from the thread that made it.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        dispatcher.BeginInvoke(DispatcherPriority.Send, () => Open(Shortcut.Modifiers));
    }

    private void Open(HotKeyModifiers chord)
    {
        if (!_running) return;

        // Built on first use. Someone who has the module on but has never pressed
        // the shortcut pays for an instance of this class and nothing else.
        if (_window is null)
        {
            _window = new RadialWindow();
            _window.Dismissed += OnDismissed;
        }

        _window.Open(_options, chord);
    }

    private void OnDismissed(object? sender, string? commandId)
    {
        if (commandId is null) return;

        // After the ring is off screen, never before: building the palette's
        // command list reads the Recycle Bin and the TCP table, and the one thing
        // this window must never do is make somebody wait.
        var message = RadialActions.Run(commandId);
        if (!string.IsNullOrEmpty(message)) Log.Write("radial: " + message);
    }

    private void OnShortcutsChanged(object? sender, EventArgs e) => ReadShortcut();

    /// <summary>
    /// Keeps a copy of what the shortcut is bound to.
    ///
    /// The ring needs the *modifiers*, because letting go of them is what runs the
    /// selected slot, and the person can rebind the shortcut on the shortcuts page
    /// at any moment. Reading it back on every change is cheaper and more honest
    /// than assuming it is still what we asked for — it may have been refused.
    /// </summary>
    private void ReadShortcut()
    {
        foreach (var binding in ShortcutRegistry.Shared.Bindings)
        {
            if (!string.Equals(binding.Action.Id, ShortcutId, StringComparison.Ordinal)) continue;
            Shortcut = binding.Current;
            return;
        }

        Shortcut = default;
    }
}
