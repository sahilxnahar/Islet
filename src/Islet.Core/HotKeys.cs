// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;

namespace Islet.Core;

/// <summary>The modifier keys Windows will accept alongside a hot key.</summary>
/// <remarks>
/// The values are the MOD_* constants RegisterHotKey expects, so this enum can be
/// handed straight to the API without a translation table.
/// </remarks>
[Flags]
public enum HotKeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,

    /// <summary>
    /// Either Windows key. Windows reserves a long list of Win+key combinations for
    /// itself (Win+L, Win+D, Win+Tab and so on) and will simply refuse those, which
    /// is reported as a clash like any other.
    /// </summary>
    Windows = 0x0008,
}

/// <summary>How a registration attempt turned out.</summary>
public enum HotKeyOutcome
{
    /// <summary>
    /// Nobody has asked yet. Zero, so that a result nothing has filled in reads as
    /// "no answer" and not as success.
    /// </summary>
    NotAttempted = 0,

    Registered = 1,

    /// <summary>The shortcut text could not be read as a shortcut.</summary>
    Unreadable = 2,

    /// <summary>Another program holds this combination, or Windows reserves it.</summary>
    TakenByAnotherApp = 3,

    /// <summary>Another part of Islet already asked for this combination.</summary>
    TakenByIslet = 4,

    /// <summary>Windows refused for some other reason; the message says which.</summary>
    Refused = 5,
}

/// <summary>
/// The result of asking for a hot key. Never throws for a clash — a shortcut
/// someone else owns is an ordinary thing to run into, and the caller needs to be
/// able to say so in its own UI rather than crash or go quiet.
/// </summary>
public readonly record struct HotKeyResult(HotKeyOutcome Outcome, HotKey Key, string Message)
{
    public bool Ok => Outcome == HotKeyOutcome.Registered;
}

/// <summary>
/// One shortcut: the modifiers and the key, with text parsing both ways so that
/// settings files and settings screens can speak in "Ctrl+Shift+Space" rather than
/// in virtual-key numbers.
/// </summary>
public readonly record struct HotKey(HotKeyModifiers Modifiers, uint VirtualKey)
{
    public bool IsEmpty => VirtualKey == 0;

    /// <summary>
    /// Reads text such as <c>Ctrl+Shift+Space</c>. Accepts the spellings people
    /// actually type: Control/Ctrl/Ctl, Win/Windows/Super/Meta, Esc/Escape,
    /// Enter/Return, PgUp/PageUp, and so on. Case and spacing do not matter.
    /// </summary>
    public static bool TryParse(string? text, out HotKey hotKey)
    {
        hotKey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var modifiers = HotKeyModifiers.None;
        uint key = 0;

        foreach (var raw in SplitParts(text))
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;

            switch (part.ToUpperInvariant())
            {
                case "CTRL" or "CTL" or "CONTROL":
                    modifiers |= HotKeyModifiers.Control;
                    continue;
                case "SHIFT" or "SHFT":
                    modifiers |= HotKeyModifiers.Shift;
                    continue;
                case "ALT" or "MENU" or "OPTION":
                    modifiers |= HotKeyModifiers.Alt;
                    continue;
                case "WIN" or "WINDOWS" or "SUPER" or "META" or "CMD":
                    modifiers |= HotKeyModifiers.Windows;
                    continue;
            }

            // Anything that is not a modifier has to be the key itself, and there
            // is only ever one of those.
            if (key != 0) return false;
            if (!KeyNames.TryGetVirtualKey(part, out key)) return false;
        }

        if (key == 0) return false;

        hotKey = new HotKey(modifiers, key);
        return true;
    }

    /// <summary>
    /// Same as <see cref="TryParse"/> but falls back to <paramref name="fallback"/>
    /// when the text makes no sense — what a settings loader wants, since a hand-
    /// edited JSON file should not leave a module with no shortcut at all.
    /// </summary>
    public static HotKey ParseOr(string? text, HotKey fallback) =>
        TryParse(text, out var parsed) ? parsed : fallback;

    /// <summary>
    /// Splits on '+' while letting '+' itself be the key: "Ctrl++" ends in an empty
    /// part, which is the plus key rather than a mistake.
    /// </summary>
    private static List<string> SplitParts(string text)
    {
        var parts = new List<string>();
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '+') continue;

            // Nothing before this '+' means the previous one was the separator and
            // this one is the key — "Ctrl++" is Ctrl and the plus key.
            var part = text[start..i];
            parts.Add(part.Trim().Length == 0 ? "+" : part);
            start = i + 1;
        }

        if (start < text.Length) parts.Add(text[start..]);
        return parts;
    }

    /// <summary>
    /// Writes the shortcut the way Windows writes its own: modifiers in the order
    /// Ctrl, Alt, Shift, Win, then the key.
    /// </summary>
    public override string ToString()
    {
        if (IsEmpty) return string.Empty;

        var text = new System.Text.StringBuilder();
        if (Modifiers.HasFlag(HotKeyModifiers.Control)) text.Append("Ctrl+");
        if (Modifiers.HasFlag(HotKeyModifiers.Alt)) text.Append("Alt+");
        if (Modifiers.HasFlag(HotKeyModifiers.Shift)) text.Append("Shift+");
        if (Modifiers.HasFlag(HotKeyModifiers.Windows)) text.Append("Win+");
        text.Append(KeyNames.NameOf(VirtualKey));
        return text.ToString();
    }
}

/// <summary>Key names in both directions, so a shortcut survives a round trip.</summary>
internal static class KeyNames
{
    /// <summary>
    /// The canonical name for each key, first entry wins when formatting. Later
    /// entries for the same code are accepted aliases when parsing.
    /// </summary>
    private static readonly (string Name, uint Vk)[] Table =
    [
        ("Space", 0x20),
        ("Enter", 0x0D), ("Return", 0x0D),
        ("Tab", 0x09),
        ("Escape", 0x1B), ("Esc", 0x1B),
        ("Backspace", 0x08), ("Back", 0x08),
        ("Delete", 0x2E), ("Del", 0x2E),
        ("Insert", 0x2D), ("Ins", 0x2D),
        ("Home", 0x24),
        ("End", 0x23),
        ("PageUp", 0x21), ("PgUp", 0x21), ("Prior", 0x21),
        ("PageDown", 0x22), ("PgDn", 0x22), ("Next", 0x22),
        ("Left", 0x25),
        ("Up", 0x26),
        ("Right", 0x27),
        ("Down", 0x28),
        ("PrintScreen", 0x2C), ("PrtSc", 0x2C),
        ("Pause", 0x13), ("Break", 0x13),
        ("CapsLock", 0x14),
        ("NumLock", 0x90),
        ("ScrollLock", 0x91),
        // "Apps" has to be the canonical spelling: TryParse reads "Menu" as a name
        // for Alt (as Win32 does), so formatting this key as "Menu" produced text that
        // could not be read back, and the shortcut was silently lost on reload.
        ("Apps", 0x5D), ("Menu", 0x5D),

        // The punctuation keys. Windows names these VK_OEM_*, which tells nobody
        // anything, so they are spelled as the character they carry on a UK or US
        // keyboard — which is what a settings file should hold.
        (";", 0xBA), ("Semicolon", 0xBA),
        ("=", 0xBB), ("Plus", 0xBB), ("Equals", 0xBB), ("+", 0xBB),
        (",", 0xBC), ("Comma", 0xBC),
        ("-", 0xBD), ("Minus", 0xBD),
        (".", 0xBE), ("Period", 0xBE),
        ("/", 0xBF), ("Slash", 0xBF),
        ("`", 0xC0), ("Backtick", 0xC0), ("Grave", 0xC0),
        ("[", 0xDB), ("LeftBracket", 0xDB),
        ("\\", 0xDC), ("Backslash", 0xDC),
        ("]", 0xDD), ("RightBracket", 0xDD),
        ("'", 0xDE), ("Quote", 0xDE),

        ("NumPadMultiply", 0x6A),
        ("NumPadAdd", 0x6B),
        ("NumPadSubtract", 0x6D),
        ("NumPadDecimal", 0x6E),
        ("NumPadDivide", 0x6F),
    ];

    private static readonly Dictionary<string, uint> ByName = BuildByName();
    private static readonly Dictionary<uint, string> ByCode = BuildByCode();

    private static Dictionary<string, uint> BuildByName()
    {
        var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, vk) in Table) map.TryAdd(name, vk);

        for (var c = 'A'; c <= 'Z'; c++) map.TryAdd(c.ToString(), (uint)c);
        for (var d = 0; d <= 9; d++) map.TryAdd(d.ToString(CultureInfo.InvariantCulture), (uint)('0' + d));
        for (var f = 1; f <= 24; f++) map.TryAdd("F" + f.ToString(CultureInfo.InvariantCulture), (uint)(0x6F + f));
        for (var n = 0; n <= 9; n++) map.TryAdd("NumPad" + n.ToString(CultureInfo.InvariantCulture), (uint)(0x60 + n));

        return map;
    }

    private static Dictionary<uint, string> BuildByCode()
    {
        var map = new Dictionary<uint, string>();

        foreach (var (name, vk) in Table) map.TryAdd(vk, name);

        for (var c = 'A'; c <= 'Z'; c++) map.TryAdd((uint)c, c.ToString());
        for (var d = 0; d <= 9; d++) map.TryAdd((uint)('0' + d), d.ToString(CultureInfo.InvariantCulture));
        for (var f = 1; f <= 24; f++) map.TryAdd((uint)(0x6F + f), "F" + f.ToString(CultureInfo.InvariantCulture));
        for (var n = 0; n <= 9; n++) map.TryAdd((uint)(0x60 + n), "NumPad" + n.ToString(CultureInfo.InvariantCulture));

        return map;
    }

    public static bool TryGetVirtualKey(string name, out uint virtualKey) =>
        ByName.TryGetValue(name, out virtualKey);

    public static string NameOf(uint virtualKey) =>
        ByCode.TryGetValue(virtualKey, out var name)
            ? name
            : "Key" + virtualKey.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Process-wide global shortcuts.
///
/// Windows only delivers WM_HOTKEY to the thread that called RegisterHotKey, and
/// only while that thread is pumping messages. Tying that to a UI thread looks
/// convenient and goes wrong in two ways: a module that starts before any window
/// exists has nowhere to register, and a module whose window closes silently loses
/// its shortcut. So this owns a thread of its own with a hidden message-only
/// window on it, and lives for as long as the process does.
///
/// The window is a plain STATIC parented to HWND_MESSAGE. A message-only window
/// never paints, never appears in the task bar or Alt+Tab, and costs nothing;
/// registering a window class for it would buy nothing, because WM_HOTKEY is read
/// straight out of the message loop rather than in a window procedure.
///
/// Every call is safe from any thread. Callbacks come back on the synchronisation
/// context that registered them — in practice the WPF dispatcher — so a module can
/// touch its own windows in the callback without marshalling by hand.
/// </summary>
public sealed partial class HotKeys : IDisposable
{
    private const int WmHotKey = 0x0312;

    /// <summary>WM_APP + 1: "there is work in the queue".</summary>
    private const uint WmWork = 0x8000 + 1;

    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private const int ErrorHotkeyNotRegistered = 1419;

    private static readonly IntPtr HwndMessage = new(-3);
    private static readonly Lock SharedGate = new();
    private static HotKeys? _shared;

    /// <summary>
    /// The one every module should use. Created on first touch, so a build where
    /// nothing wants a shortcut never starts the thread.
    /// </summary>
    public static HotKeys Shared
    {
        get
        {
            lock (SharedGate) return _shared ??= new HotKeys();
        }
    }

    private sealed record Entry(
        int WindowsId,
        HotKey Key,
        Action OnPressed,
        SynchronizationContext? Context);

    private readonly Dictionary<string, Entry> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Entry> _byWindowsId = [];
    private readonly Lock _gate = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _work = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Thread _thread;

    private IntPtr _window;
    private int _threadId;
    private int _nextWindowsId = 1;
    private string? _startFailure;
    private bool _disposed;

    public HotKeys()
    {
        _thread = new Thread(Pump)
        {
            IsBackground = true,
            Name = "Islet hot keys",
        };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        // Nothing can be registered before the window exists, and the first
        // registration usually happens microseconds later, so wait here rather than
        // making every caller deal with a not-ready-yet state.
        if (!_ready.Wait(TimeSpan.FromSeconds(5)))
            _startFailure = "The hot key thread did not start.";

        if (_startFailure is not null) Log.Write("Hot keys: " + _startFailure);
    }

    /// <summary>True when the service is able to take registrations.</summary>
    public bool IsRunning => _startFailure is null && !_disposed;

    /// <summary>The ids currently holding a shortcut.</summary>
    public IReadOnlyList<string> RegisteredIds
    {
        get
        {
            lock (_gate) return [.. _byId.Keys];
        }
    }

    /// <summary>The shortcut held by <paramref name="id"/>, if it holds one.</summary>
    public HotKey? KeyFor(string id)
    {
        lock (_gate) return _byId.TryGetValue(id, out var entry) ? entry.Key : null;
    }

    /// <summary>
    /// Takes a shortcut, named so it can be taken back later. Registering an id that
    /// already holds one replaces it, which is what a settings screen wants when
    /// someone changes a shortcut.
    /// </summary>
    /// <param name="id">
    /// A stable name for the registration — "palette.open", say. Not the shortcut.
    /// </param>
    public HotKeyResult Register(string id, HotKey key, Action onPressed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(onPressed);

        if (key.IsEmpty)
            return new HotKeyResult(HotKeyOutcome.Unreadable, key, "No shortcut was given.");

        if (!IsRunning)
            return new HotKeyResult(HotKeyOutcome.Refused, key,
                _startFailure ?? "The hot key service has been shut down.");

        // Catching a clash inside Islet here rather than letting Windows do it: it
        // would refuse the second registration with the same error another app's
        // clash gives, and "Convert already has Ctrl+Space" is a far more useful
        // thing to tell someone than "another program has it".
        lock (_gate)
        {
            foreach (var (otherId, entry) in _byId)
            {
                if (!string.Equals(otherId, id, StringComparison.Ordinal) && entry.Key == key)
                {
                    return new HotKeyResult(HotKeyOutcome.TakenByIslet, key,
                        $"{key} is already used by '{otherId}' in Islet.");
                }
            }
        }

        Unregister(id);

        var context = SynchronizationContext.Current;
        var result = new HotKeyResult(HotKeyOutcome.Refused, key, "Not attempted.");

        Run(() =>
        {
            int windowsId;
            lock (_gate) windowsId = _nextWindowsId++;

            if (!RegisterHotKey(_window, windowsId, (uint)key.Modifiers | ModNoRepeat, key.VirtualKey))
            {
                var error = Marshal.GetLastWin32Error();
                result = error == ErrorHotkeyAlreadyRegistered
                    ? new HotKeyResult(HotKeyOutcome.TakenByAnotherApp, key,
                        $"{key} is already taken by another program, or reserved by Windows.")
                    : new HotKeyResult(HotKeyOutcome.Refused, key,
                        $"Windows would not give Islet {key} (error {error.ToString(CultureInfo.InvariantCulture)}).");
                return;
            }

            var entry = new Entry(windowsId, key, onPressed, context);
            lock (_gate)
            {
                _byId[id] = entry;
                _byWindowsId[windowsId] = entry;
            }

            result = new HotKeyResult(HotKeyOutcome.Registered, key, $"{key} is yours.");
        });

        Log.Write($"Hot key '{id}': {result.Message}");
        return result;
    }

    /// <summary>Convenience for text straight out of a settings file.</summary>
    public HotKeyResult Register(string id, string shortcut, Action onPressed) =>
        HotKey.TryParse(shortcut, out var key)
            ? Register(id, key, onPressed)
            : new HotKeyResult(HotKeyOutcome.Unreadable, default,
                $"'{shortcut}' is not a shortcut Islet can read.");

    /// <summary>
    /// Gives a shortcut back. Returns false when that id was not holding one, which
    /// is not an error — Stop() calling this on a module that never managed to
    /// register is the normal case.
    /// </summary>
    public bool Unregister(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (_disposed || _startFailure is not null) return false;

        Entry? entry;
        lock (_gate)
        {
            if (!_byId.Remove(id, out entry)) return false;
            _byWindowsId.Remove(entry.WindowsId);
        }

        Run(() => UnregisterOnPumpThread(entry));
        return true;
    }

    private void UnregisterOnPumpThread(Entry entry)
    {
        if (UnregisterHotKey(_window, entry.WindowsId)) return;

        var error = Marshal.GetLastWin32Error();
        if (error != ErrorHotkeyNotRegistered)
            Log.Write($"Hot keys: releasing {entry.Key} failed (error {error.ToString(CultureInfo.InvariantCulture)})");
    }

    /// <summary>Gives every shortcut back and stops the thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_startFailure is null)
        {
            try
            {
                Run(() =>
                {
                    Entry[] entries;
                    lock (_gate)
                    {
                        entries = [.. _byId.Values];
                        _byId.Clear();
                        _byWindowsId.Clear();
                    }

                    foreach (var entry in entries) UnregisterOnPumpThread(entry);

                    if (_window != IntPtr.Zero)
                    {
                        DestroyWindow(_window);
                        _window = IntPtr.Zero;
                    }

                    PostQuitMessage(0);
                });
            }
            catch (TimeoutException ex)
            {
                Log.Write("Hot keys: shutdown timed out, " + ex.Message);
            }

            _thread.Join(TimeSpan.FromSeconds(2));
        }

        _ready.Dispose();
        Log.Write("Hot keys: released");
    }

    // ---- the pump thread ----

    private void Pump()
    {
        _threadId = Environment.CurrentManagedThreadId;

        _window = CreateWindowExW(
            0, "STATIC", "Islet hot keys", 0, 0, 0, 0, 0,
            HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        if (_window == IntPtr.Zero)
        {
            _startFailure =
                "Windows would not create the hidden window (error " +
                Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + ").";
            _ready.Set();
            return;
        }

        _ready.Set();

        while (true)
        {
            var got = GetMessageW(out var message, IntPtr.Zero, 0, 0);

            // 0 is WM_QUIT, -1 is an error; both mean stop.
            if (got is 0 or -1) break;

            if (message.message == WmHotKey)
            {
                Fire(unchecked((int)(long)message.wParam));
                continue;
            }

            if (message.message == WmWork)
            {
                while (_work.TryDequeue(out var job)) job();
                continue;
            }

            TranslateMessage(ref message);
            DispatchMessageW(ref message);
        }

        // Belt and braces: if the loop ever leaves by the error path, the
        // registrations still have to go back.
        if (_window == IntPtr.Zero) return;

        lock (_gate)
        {
            foreach (var entry in _byId.Values) UnregisterHotKey(_window, entry.WindowsId);
            _byId.Clear();
            _byWindowsId.Clear();
        }

        DestroyWindow(_window);
        _window = IntPtr.Zero;
    }

    private void Fire(int windowsId)
    {
        Entry? entry;
        lock (_gate)
        {
            if (!_byWindowsId.TryGetValue(windowsId, out entry)) return;
        }

        var callback = entry.OnPressed;

        void Invoke()
        {
            try
            {
                callback();
            }
            catch (Exception ex)
            {
                // A module throwing in its shortcut handler must not take the pump
                // down with it, or every other shortcut in the process dies too.
                Log.Write($"Hot key {entry.Key} handler threw: {ex}");
            }
        }

        if (entry.Context is { } context) context.Post(_ => Invoke(), null);
        else Invoke();
    }

    /// <summary>
    /// Runs <paramref name="job"/> on the pump thread and waits for it. Everything
    /// that touches a hot key registration has to happen there: Windows ties a
    /// registration to the thread that made it.
    /// </summary>
    private void Run(Action job)
    {
        if (Environment.CurrentManagedThreadId == _threadId)
        {
            job();
            return;
        }

        var done = new ManualResetEventSlim(false);
        Exception? failure = null;

        _work.Enqueue(() =>
        {
            try
            {
                job();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });

        PostMessageW(_window, WmWork, IntPtr.Zero, IntPtr.Zero);

        if (!done.Wait(TimeSpan.FromSeconds(5)))
            throw new TimeoutException("The hot key thread stopped answering.");

        done.Dispose();
        if (failure is not null)
            throw new InvalidOperationException("Hot key work failed: " + failure.Message, failure);
    }

    // ---- interop ----
    //
    // LibraryImport generates with ExactSpelling set, so the W suffix has to be
    // written out by hand: unlike DllImport it will not find CreateWindowExW from
    // the name "CreateWindowEx", and the failure only shows at run time.

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x;
        public int y;
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW",
        StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr hWnd);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)]
    private static partial int GetMessageW(out Msg message, IntPtr hWnd, uint filterMin, uint filterMax);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(ref Msg message);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial IntPtr DispatchMessageW(ref Msg message);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int exitCode);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hWnd, int id);
}
