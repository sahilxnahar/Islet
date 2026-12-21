// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Core;

/// <summary>
/// Names the well-known shortcuts that a global hot key would quietly take away
/// from whatever application has focus.
///
/// Islet already handles the case where <c>RegisterHotKey</c> refuses: another
/// program got there first, Windows answers 1409, and the shortcuts page says so.
/// This is the opposite case, and the common one. Most applications never
/// register their shortcuts globally — an editor reads Ctrl+Space out of its own
/// message loop — so Windows has nothing to refuse and Islet's registration
/// succeeds. From then on the keystroke is delivered to Islet and the focused
/// application never sees it. Nothing fails, nothing is logged, and the symptom
/// reaches the user as "IntelliSense stopped working" weeks later, with no reason
/// to suspect the tray app that has been running since login.
///
/// So a successful registration is not evidence that a combination was free. It
/// only means Islet asked first, and starting at login means Islet always does.
///
/// The list below is a judgement call and is openly incomplete: it holds the
/// combinations common enough that shadowing one will surprise somebody. Missing
/// an entry makes this advice quieter than it should be; a wrong entry makes it
/// wrong, which is worse, so each one here names software that genuinely uses it.
/// </summary>
public static class ShadowedShortcuts
{
    private const uint Space = 0x20;
    private const uint Left = 0x25;
    private const uint Up = 0x26;
    private const uint Right = 0x27;
    private const uint Down = 0x28;

    private static uint Letter(char c) => (uint)char.ToUpperInvariant(c);

    private const HotKeyModifiers Ctrl = HotKeyModifiers.Control;
    private const HotKeyModifiers Shift = HotKeyModifiers.Shift;
    private const HotKeyModifiers Alt = HotKeyModifiers.Alt;

    private static readonly (HotKeyModifiers Modifiers, uint Key, string Used)[] Entries =
    [
        // The editor ones. Ctrl+Space is the worst of them: it is both the
        // completion key in every major editor and the key Windows uses to switch
        // a Chinese, Japanese or Korean keyboard between its input modes, so
        // taking it can leave somebody unable to type their own language.
        (Ctrl, Space, "completion in VS Code, Visual Studio and IntelliJ, and the input-mode switch for Chinese, Japanese and Korean keyboards"),
        (Ctrl | Shift, Space, "parameter hints in VS Code and Visual Studio"),

        // Paste as plain text. Widely used, and its absence is maddening rather
        // than obvious, because ordinary paste keeps working.
        (Ctrl | Shift, Letter('v'), "paste as plain text in VS Code, Chrome, Slack, Teams and Discord"),

        // Ctrl+Alt+arrow belongs to the graphics driver on most Intel and AMD
        // laptops, where it rotates the display. Shadowing it is harmless;
        // failing to shadow it is how people end up with a sideways screen.
        (Ctrl | Alt, Left, "display rotation on most Intel and AMD graphics drivers"),
        (Ctrl | Alt, Right, "display rotation on most Intel and AMD graphics drivers"),
        (Ctrl | Alt, Up, "display rotation on most Intel and AMD graphics drivers"),
        (Ctrl | Alt, Down, "display rotation on most Intel and AMD graphics drivers"),

        // NVDA's own shortcut for starting itself, which its installer sets on the
        // shortcut it creates. This one is not an inconvenience if Islet takes it:
        // somebody who reads the screen with NVDA would be left unable to start the
        // program they need in order to use the machine at all - and unable to read
        // whatever Islet put on screen to explain why. Nothing here is ever bound to it.
        (Ctrl | Alt, Letter('n'), "starting NVDA, the screen reader - someone who needs it would be left unable to start it"),

        // Browser and editor combinations people reach for without thinking.
        (Ctrl | Shift, Letter('t'), "reopen the last closed tab in every major browser"),
        (Ctrl | Shift, Letter('n'), "a new private window in Chrome and Edge, and a new folder in File Explorer"),
        (Ctrl | Shift, Letter('p'), "the command palette in VS Code, and a private window in Firefox"),
        (Ctrl | Shift, Letter('i'), "developer tools in every major browser"),
        (Ctrl | Shift, Letter('c'), "inspect an element in every major browser"),
        (Ctrl | Shift, Letter('j'), "the console in Chrome and Edge, and downloads in Firefox"),
        (Ctrl | Shift, Letter('f'), "search across files in VS Code and Visual Studio"),
        (Ctrl | Shift, Letter('e'), "the file tree in VS Code"),
        (Ctrl | Shift, Letter('k'), "delete the current line in VS Code"),
        (Ctrl | Shift, Letter('l'), "select every occurrence in VS Code"),
        (Ctrl | Shift, Letter('s'), "Save As in most applications"),
        (Ctrl | Shift, Letter('z'), "redo in most applications"),
        (Ctrl | Shift, Letter('h'), "replace across files in VS Code"),
    ];

    /// <summary>
    /// What the given combination would be taken away from, or null when nothing
    /// well known uses it.
    /// </summary>
    public static string? Describe(HotKey key)
    {
        foreach (var entry in Entries)
        {
            if (entry.Modifiers == key.Modifiers && entry.Key == key.VirtualKey)
                return entry.Used;
        }

        return null;
    }

    /// <summary>
    /// A sentence for the shortcuts page, or null when there is nothing to say.
    /// Phrased as what will happen rather than as a scolding: the user may well
    /// want this combination anyway, and deliberately taking Ctrl+Shift+V from a
    /// browser is a legitimate choice as long as it is a choice.
    /// </summary>
    public static string? Warning(HotKey key)
    {
        var used = Describe(key);
        return used is null ? null : $"Taking this from other programs: it is {used}.";
    }

    /// <summary>Every combination in the list — the tests walk this.</summary>
    public static IReadOnlyList<HotKey> Known { get; } =
        [.. Entries.Select(e => new HotKey(e.Modifiers, e.Key))];
}
