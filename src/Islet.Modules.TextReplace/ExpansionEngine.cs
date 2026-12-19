// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>
/// Watches typing, decides when a trigger has been completed at a word boundary,
/// and hands the replacement to the injector.
///
/// Everything in the hook callback is on the hot path for every keystroke on the
/// machine. It does a bounded number of dictionary lookups and nothing else: no
/// I/O, no clipboard, no SendInput. Windows silently uninstalls a low-level hook
/// that takes longer than LowLevelHooksTimeout (300 ms by default), so the actual
/// work happens on <see cref="TextInjector"/>'s thread.
/// </summary>
public sealed class ExpansionEngine : IDisposable
{
    // 128, not 64: a trigger may now be a whole phrase, and the buffer has to
    // hold one with room in front of it for the word-boundary test.
    private const int BufferCapacity = 128;

    private readonly ReplacementStore _store;
    private readonly TextInjector _injector;

    // The hook delegates MUST be held in fields. Passed only to SetWindowsHookEx,
    // the GC collects them and the process dies later inside a native callback with
    // an unreadable stack. This is the single most common bug in hook code written
    // in a managed language.
    private readonly NativeMethods.HookProc _keyboardProc;
    private readonly NativeMethods.HookProc _mouseProc;

    private readonly char[] _buffer = new char[BufferCapacity];
    private int _length;

    private readonly byte[] _keyState = new byte[256];
    private readonly char[] _translated = new char[8];

    private readonly ProcessInfoCache _processInfo = new();
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;

    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private IntPtr _lastForeground;
    private int _suppressKeyUpVirtualKey = -1;
    private bool _elevationLogged;

    private TextReplaceOptions _options;
    private DispatcherTimer? _diagnosticsTimer;

    public ExpansionEngine(ReplacementStore store, TextReplaceOptions options, TextInjector injector)
    {
        _store = store;
        _options = options;
        _injector = injector;
        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
    }

    /// <summary>Raised on the UI thread after a successful expansion.</summary>
    public event EventHandler<Replacement>? Expanded;

    public TextReplaceOptions Options
    {
        get => _options;
        set { _options = value; ResetBuffer(); }
    }

    public bool IsRunning => _keyboardHook != IntPtr.Zero;

    /// <summary>
    /// Installs the hooks. Must be called on a thread with a message loop — the
    /// module calls it from the UI thread, which has one.
    /// </summary>
    public void Start()
    {
        if (_keyboardHook != IntPtr.Zero) return;

        var module = NativeMethods.GetModuleHandle(IntPtr.Zero);

        _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WhKeyboardLl, _keyboardProc, module, 0);
        if (_keyboardHook == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"Could not install the keyboard hook (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        // A click moves the caret somewhere else entirely, so whatever was buffered
        // before it is no longer next to where the following character will land.
        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WhMouseLl, _mouseProc, module, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            Log.Write($"text-replace: mouse hook failed ({Marshal.GetLastWin32Error()}); " +
                      "the buffer will not reset on click");
        }

        if (_options.Diagnostics)
        {
            _diagnosticsTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(10),
            };
            _diagnosticsTimer.Tick += (_, _) => FlushDiagnostics();
            _diagnosticsTimer.Start();
        }

        Log.Write("text-replace: hooks installed");
    }

    public void Stop()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        _diagnosticsTimer?.Stop();
        _diagnosticsTimer = null;

        ResetBuffer();
        FlushDiagnostics();
        Log.Write("text-replace: hooks removed");
    }

    public void Dispose() => Stop();

    // ---- hook callbacks -------------------------------------------------

    private IntPtr MouseCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == NativeMethods.HcAction)
        {
            var message = wParam.ToInt32();
            if (message is NativeMethods.WmLbuttondown
                        or NativeMethods.WmRbuttondown
                        or NativeMethods.WmMbuttondown)
            {
                ResetBuffer();
            }
        }

        return NativeMethods.CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private IntPtr KeyboardCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code == NativeMethods.HcAction)
            {
                var result = ProcessKey(wParam.ToInt32(), lParam, out var handled);
                if (handled) return result;
            }
        }
        catch (Exception ex)
        {
            // An exception escaping into native code would tear the process down.
            // The worst acceptable outcome here is one missed expansion.
            Log.Write($"text-replace: keyboard callback error: {ex}");
            ResetBuffer();
        }

        return NativeMethods.CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private IntPtr ProcessKey(int message, IntPtr lParam, out bool handled)
    {
        handled = false;

        var isKeyDown = message is NativeMethods.WmKeydown or NativeMethods.WmSyskeydown;
        var isKeyUp = message is NativeMethods.WmKeyup or NativeMethods.WmSyskeyup;
        if (!isKeyDown && !isKeyUp) return IntPtr.Zero;

        var info = Marshal.PtrToStructure<NativeMethods.KbdllHookStruct>(lParam);
        var injected = (info.flags & NativeMethods.LlkhfInjected) != 0;
        var ours = info.dwExtraInfo == TextInjector.InjectionSignature;

        if (_options.Diagnostics && isKeyDown) CountKey(injected, ours);

        // Our own synthetic input. Always ignored, whatever the settings say:
        // otherwise the backspaces and the paste we just sent would feed straight
        // back into the buffer.
        if (ours) return IntPtr.Zero;

        // Input injected by another program. Ignored by default, and that default
        // is what stops dictated text from firing triggers and from racing us for
        // the caret.
        if (_options.IgnoreSyntheticInput && injected) return IntPtr.Zero;

        var virtualKey = (int)info.vkCode;

        if (isKeyUp)
        {
            if (_suppressKeyUpVirtualKey == virtualKey)
            {
                _suppressKeyUpVirtualKey = -1;
                handled = true;
                return new IntPtr(1);
            }

            return IntPtr.Zero;
        }

        if (!_options.Enabled) return IntPtr.Zero;

        // Typing in a different window than last time: the buffer belonged to the
        // old one.
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground != _lastForeground)
        {
            _lastForeground = foreground;
            ResetBuffer();
            CheckElevation(foreground);
        }

        // Never expand inside our own windows, or typing a trigger into the
        // "Replace" box would expand as you type and make that entry uneditable.
        NativeMethods.GetWindowThreadProcessId(foreground, out var foregroundProcessId);
        if (foregroundProcessId == _ownProcessId) return IntPtr.Zero;

        if (IsListed(_options.ExcludedApps, foreground)) return IntPtr.Zero;

        if (virtualKey == NativeMethods.VkBack)
        {
            if (_length > 0) _length--;
            return IntPtr.Zero;
        }

        if (NativeMethods.IsNavigationKey(virtualKey)) { ResetBuffer(); return IntPtr.Zero; }

        var ctrl = IsDown(NativeMethods.VkControl);
        var alt = IsDown(NativeMethods.VkMenu);
        var win = IsDown(NativeMethods.VkLwin) || IsDown(NativeMethods.VkRwin);

        // AltGr arrives as Ctrl+Alt and does produce characters on many layouts, so
        // it goes through to translation. A real Ctrl- or Win-chord is a command.
        if (win || (ctrl && !alt)) { ResetBuffer(); return IntPtr.Zero; }

        if (virtualKey == NativeMethods.VkReturn) return HandleBoundary('\n', NativeMethods.VkReturn, out handled);
        if (virtualKey == NativeMethods.VkTab) return HandleBoundary('\t', NativeMethods.VkTab, out handled);

        if (!TryTranslate(virtualKey, info.scanCode, foreground, out var character)) return IntPtr.Zero;

        if (IsBoundaryChar(character)) return HandleBoundary(character, 0, out handled);

        Append(character);

        // An instant-mode entry fires here rather than at the next boundary. The
        // character just typed is NOT swallowed: it is already on its way to the
        // application, and the backspaces that follow count it in.
        TryInstant();
        return IntPtr.Zero;
    }

    /// <summary>
    /// Whether a longer trigger is still reachable from what just matched plus the
    /// boundary character about to be typed.
    ///
    /// The prefix is built on the stack: this is asked on every match, and the
    /// answer is usually no, so allocating a string to find that out would be a
    /// waste on the hook's thread.
    /// </summary>
    private bool HasLongerTriggerReachable(int matchedLength, char boundary)
    {
        Span<char> prefix = stackalloc char[matchedLength + 1];
        _buffer.AsSpan(_length - matchedLength, matchedLength).CopyTo(prefix);
        prefix[matchedLength] = boundary;

        return _store.HasLongerTriggerStartingWith(prefix);
    }

    /// <summary>
    /// Expansion for entries that do not wait for a boundary key. Returns true when
    /// one fired.
    ///
    /// Runs on every keystroke, so it leaves immediately when no entry is in one of
    /// the instant modes — which is the normal state of an ordinary list — and
    /// allocates nothing until something actually matches.
    /// </summary>
    private bool TryInstant()
    {
        if (_store.MaxInstantTriggerLength == 0) return false;

        var buffer = _buffer.AsSpan(0, _length);
        var max = Math.Min(_store.MaxInstantTriggerLength, buffer.Length);
        var processName = _processInfo.GetProcessName(_lastForeground);

        for (var length = max; length >= 1; length--)
        {
            if (!_store.HasInstantTriggerOfLength(length)) continue;

            var start = buffer.Length - length;
            var atWordStart = start == 0 || IsStartBoundary(buffer[start - 1]);

            var match = _store.LookupInstant(buffer.Slice(start, length), _options.CaseMode, atWordStart);
            if (match is null || !match.AllowedIn(processName)) continue;

            if (_options.SuppressInPasswordFields && LooksLikePasswordField()) return false;

            var candidate = new string(_buffer, start, length);
            var expansion = ApplyCase(candidate, match, match.Case ?? _options.CaseMode);

            var injection = IsListed(_options.KeystrokeApps, _lastForeground)
                ? InjectionMode.Keystrokes
                : _options.InjectionMode;

            _injector.Trace = _options.Diagnostics;
            _injector.Enqueue(candidate, candidate.Length, expansion, 0, injection, _options);
            ResetBuffer();

            Expanded?.Invoke(this, match);
            return true;
        }

        return false;
    }

    /// <summary>
    /// A boundary character completes a word. If what came just before it is a
    /// trigger, the boundary key is swallowed and the replacement goes in with the
    /// boundary character included, so the user sees "On my way! " appear at once.
    /// </summary>
    private IntPtr HandleBoundary(char boundary, int trailingVirtualKey, out bool handled)
    {
        handled = false;

        // A trigger may END in a boundary character — "(c)" is the obvious one.
        // Such a trigger can only ever fire in an instant mode, and only if we look
        // once the character is in the buffer instead of treating it purely as a
        // terminator. Skipped at capacity, where Append would shift a character off
        // the front and the buffer could not be restored.
        if (trailingVirtualKey == 0
            && _store.MaxInstantTriggerLength > 0
            && _length < BufferCapacity)
        {
            Append(boundary);
            if (TryInstant()) return IntPtr.Zero;

            // No match, so put the buffer back exactly as the word-boundary logic
            // below expects to find it.
            _length--;
        }

        var processName = _processInfo.GetProcessName(_lastForeground);

        // Matched over the buffer directly. FindMatch runs on every boundary
        // character the user types, so nothing here may allocate until there is
        // actually something to expand.
        var match = FindMatch(_store, _buffer.AsSpan(0, _length), _options.CaseMode,
                              out var matchedLength, candidate => candidate.AllowedIn(processName));

        if (match is null) return PassBoundaryThrough(boundary, trailingVirtualKey);

        // "ty" must not fire while "ty so much" is still being typed. Without this
        // the shorter trigger wins at the first space and the longer one can never
        // be reached, because its opening words have already been replaced.
        if (_options.PreferLongerTriggers && HasLongerTriggerReachable(matchedLength, boundary))
            return PassBoundaryThrough(boundary, trailingVirtualKey);

        if (_options.SuppressInPasswordFields && LooksLikePasswordField())
            return PassBoundaryThrough(boundary, trailingVirtualKey);

        // Past every reason not to expand, so the one allocation is worth making.
        var typed = new string(_buffer, _length - matchedLength, matchedLength);

        // The entry's own case rule wins over the global one; null means it has no
        // opinion and the global setting applies.
        var expansion = ApplyCase(typed, match, match.Case ?? _options.CaseMode);

        // Return and Tab cannot be folded into the pasted text: a newline inside the
        // paste is a literal line break, not the "send" or "next field" the user
        // meant. They are re-sent as a keystroke after the paste instead.
        if (trailingVirtualKey == 0) expansion += boundary;

        var mode = IsListed(_options.KeystrokeApps, _lastForeground)
            ? InjectionMode.Keystrokes
            : _options.InjectionMode;

        _injector.Trace = _options.Diagnostics;
        _injector.Enqueue(typed, typed.Length, expansion, trailingVirtualKey, mode, _options);
        ResetBuffer();

        Expanded?.Invoke(this, match);

        _suppressKeyUpVirtualKey = trailingVirtualKey != 0 ? trailingVirtualKey : -1;
        handled = true;
        return new IntPtr(1);   // swallow the boundary key
    }

    /// <summary>
    /// Lets a boundary key through without expanding. The character is kept in the
    /// buffer so the next word still knows it begins at a boundary; Return and Tab
    /// end the buffer instead, because they end the line or the field.
    /// </summary>
    private IntPtr PassBoundaryThrough(char boundary, int trailingVirtualKey)
    {
        if (trailingVirtualKey == 0) Append(boundary);
        else ResetBuffer();

        return IntPtr.Zero;
    }

    /// <summary>
    /// The string form, for callers and tests that have one. The matcher itself
    /// works on a span; this cuts the matched trigger out only once there is a hit.
    /// </summary>
    internal static Replacement? FindMatch(ReplacementStore store, string buffer,
                                           CaseMode mode, out string? typed,
                                           Func<Replacement, bool>? allow = null)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        var match = FindMatch(store, buffer.AsSpan(), mode, out var matchedLength, allow);
        typed = match is null ? null : buffer.Substring(buffer.Length - matchedLength, matchedLength);
        return match;
    }

    /// <summary>
    /// The longest trigger that is a suffix of <paramref name="buffer"/> and begins
    /// at a word boundary. Longest first, so "sahcoctag" is not shadowed by a
    /// shorter "sah". Static and pure, so it can be tested without a keyboard hook.
    ///
    /// <paramref name="matchedLength"/> is how many trailing characters the trigger
    /// took, which is also how many backspaces the injector will need. Returning a
    /// length rather than a string is the whole point: this runs on every boundary
    /// character typed, and a string per candidate was garbage on the UI thread.
    /// </summary>
    internal static Replacement? FindMatch(ReplacementStore store, ReadOnlySpan<char> buffer,
                                           CaseMode mode, out int matchedLength,
                                           Func<Replacement, bool>? allow = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        matchedLength = 0;
        if (buffer.IsEmpty || store.Count == 0) return null;

        var max = Math.Min(store.MaxTriggerLength, buffer.Length);

        for (var length = max; length >= 1; length--)
        {
            // Cheapest test first: no trigger is this long, so there is nothing to
            // look up and no reason to hash a slice of the buffer.
            if (!store.HasTriggerOfLength(length)) continue;

            var start = buffer.Length - length;

            // The trigger must itself start at a boundary, so the "rl" inside "curl"
            // stays inert.
            if (start > 0 && !IsStartBoundary(buffer[start - 1])) continue;

            var match = store.Lookup(buffer.Slice(start, length), mode);
            if (match is not null && (allow is null || allow(match)))
            {
                matchedLength = length;
                return match;
            }
        }

        return null;
    }

    internal static bool IsStartBoundary(char c) => !(char.IsLetterOrDigit(c) || c == '_');

    internal static bool IsBoundaryChar(char c) =>
        c is ' ' or '\t' or '\n' or '\r'
          or '.' or ',' or ';' or ':' or '!' or '?'
          or ')' or ']' or '}' or '"' or '\'';

    internal static string ApplyCase(string typed, Replacement match, CaseMode mode)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(typed);

        if (mode != CaseMode.SmartCase) return match.Expansion;
        if (string.Equals(typed, match.Trigger, StringComparison.Ordinal)) return match.Expansion;

        var letters = 0;
        var uppers = 0;

        foreach (var c in typed)
        {
            if (!char.IsLetter(c)) continue;
            letters++;
            if (char.IsUpper(c)) uppers++;
        }

        if (letters == 0) return match.Expansion;

        // ALL CAPS, at least two letters — a single capital is Title case, not caps.
        if (uppers == letters && letters >= 2) return match.Expansion.ToUpperInvariant();

        // Title case: first letter capitalised, the rest not.
        if (uppers == 1 && char.IsUpper(FirstLetter(typed)))
        {
            for (var i = 0; i < match.Expansion.Length; i++)
            {
                if (!char.IsLetter(match.Expansion[i])) continue;
                if (char.IsUpper(match.Expansion[i])) return match.Expansion;

                return string.Concat(
                    match.Expansion.AsSpan(0, i),
                    char.ToUpperInvariant(match.Expansion[i]).ToString(),
                    match.Expansion.AsSpan(i + 1));
            }
        }

        return match.Expansion;
    }

    private static char FirstLetter(string value)
    {
        foreach (var c in value)
        {
            if (char.IsLetter(c)) return c;
        }

        return '\0';
    }

    private static bool IsDown(int virtualKey) =>
        (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    // ---- key translation -------------------------------------------------

    /// <summary>
    /// Turns a virtual key code into the character it would actually produce, using
    /// the keyboard layout of the window being typed into rather than this app's
    /// own. Without that, a non-US layout would be matched against the wrong
    /// characters.
    /// </summary>
    private bool TryTranslate(int virtualKey, uint scanCode, IntPtr foreground, out char character)
    {
        character = '\0';

        // VK_PACKET carries the character itself in scanCode. There is nothing to
        // translate and ToUnicodeEx would return nothing for it. Dictation tools,
        // emoji pickers and on-screen keyboards all arrive this way.
        if (virtualKey == NativeMethods.VkPacket)
        {
            if (scanCode == 0) return false;
            character = (char)scanCode;
            return true;
        }

        var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var layout = NativeMethods.GetKeyboardLayout(threadId);

        if (!NativeMethods.GetKeyboardState(_keyState)) return false;

        // GetKeyboardState reflects the message queue, which during a low-level hook
        // may not yet include the key being processed. Patch in the live modifiers.
        _keyState[NativeMethods.VkShift] = (byte)(IsDown(NativeMethods.VkShift) ? 0x80 : 0);
        _keyState[NativeMethods.VkControl] = (byte)(IsDown(NativeMethods.VkControl) ? 0x80 : 0);
        _keyState[NativeMethods.VkMenu] = (byte)(IsDown(NativeMethods.VkMenu) ? 0x80 : 0);
        _keyState[NativeMethods.VkCapital] =
            (byte)((NativeMethods.GetKeyState(NativeMethods.VkCapital) & 0x0001) != 0 ? 0x01 : 0);

        if (scanCode == 0)
        {
            scanCode = NativeMethods.MapVirtualKeyEx((uint)virtualKey, NativeMethods.MapvkVkToVsc, layout);
        }

        var count = NativeMethods.ToUnicodeEx((uint)virtualKey, scanCode, _keyState,
                                              _translated, _translated.Length, 0, layout);

        if (count < 0)
        {
            // A dead key. Its pending state lives on this thread, separate from the
            // target application's, so the next keystroke composes here too. Drop
            // what was buffered rather than guess.
            ResetBuffer();
            return false;
        }

        if (count == 0) return false;

        character = _translated[count - 1];
        return true;
    }

    // ---- per-application behaviour ---------------------------------------

    private bool IsListed(List<string> names, IntPtr hwnd)
    {
        if (names.Count == 0) return false;

        var name = _processInfo.GetProcessName(hwnd);
        if (name is null) return false;

        foreach (var candidate in names)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// Best-effort password-field detection. It works for native edit controls,
    /// which covers Windows dialogs and Win32 apps, and it does NOT work in browsers
    /// or Electron apps, which draw their own fields. Stated as a limitation rather
    /// than implied to be a guarantee.
    /// </summary>
    private static bool LooksLikePasswordField()
    {
        try
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;

            var targetThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
            if (targetThread == 0) return false;

            var thisThread = NativeMethods.GetCurrentThreadId();

            IntPtr focus;
            var attached = NativeMethods.AttachThreadInput(thisThread, targetThread, true);
            try { focus = NativeMethods.GetFocus(); }
            finally { if (attached) NativeMethods.AttachThreadInput(thisThread, targetThread, false); }

            if (focus == IntPtr.Zero) return false;

            var className = NativeMethods.ClassNameOf(focus);
            if (!className.Contains("Edit", StringComparison.OrdinalIgnoreCase)) return false;

            // SendMessageTimeout, not SendMessage: this runs on the thread that owns
            // the keyboard hook, and an application that has stopped pumping would
            // otherwise hang it long enough for Windows to tear the hook down.
            NativeMethods.SendMessageTimeout(focus, NativeMethods.EmGetpasswordchar,
                IntPtr.Zero, IntPtr.Zero, NativeMethods.SmtoAbortifhung, 100, out var passwordChar);

            return passwordChar != IntPtr.Zero;
        }
        catch (Exception ex)
        {
            Log.Write($"text-replace: password-field check failed: {ex.Message}");
            return false;
        }
    }

    private void CheckElevation(IntPtr hwnd)
    {
        if (_elevationLogged || hwnd == IntPtr.Zero) return;

        try
        {
            if (!_processInfo.IsElevated(hwnd)) return;

            _elevationLogged = true;

            // No process name and no window title: this line ends up in logs users
            // paste into bug reports.
            Log.Write("text-replace: typing seen in a window owned by an elevated " +
                      "process; Windows will not let an ordinary app send input there");
        }
        catch (Exception ex)
        {
            Log.Write($"text-replace: elevation check failed: {ex.Message}");
        }
    }

    // ---- diagnostics ------------------------------------------------------

    private int _keysPhysical;
    private int _keysInjected;
    private int _keysOurs;

    /// <summary>
    /// Counters only — never which keys. "Nothing happened" and "the hook never saw
    /// the key" are otherwise impossible to tell apart, and that is the whole
    /// diagnostic value; the key codes themselves are the user's typing and have no
    /// business in a log file.
    /// </summary>
    private void CountKey(bool injected, bool ours)
    {
        if (ours) _keysOurs++;
        else if (injected) _keysInjected++;
        else _keysPhysical++;
    }

    private void FlushDiagnostics()
    {
        if (_keysPhysical == 0 && _keysInjected == 0 && _keysOurs == 0) return;

        Log.Write($"text-replace: hook saw {_keysPhysical} physical, {_keysInjected} injected " +
                  $"(by others), {_keysOurs} own key-down events");

        _keysPhysical = 0;
        _keysInjected = 0;
        _keysOurs = 0;
    }

    // ---- buffer -----------------------------------------------------------

    private void Append(char c)
    {
        if (_length == BufferCapacity)
        {
            Array.Copy(_buffer, 1, _buffer, 0, BufferCapacity - 1);
            _length = BufferCapacity - 1;
        }

        _buffer[_length++] = c;
    }

    private void ResetBuffer() => _length = 0;
}

/// <summary>
/// Window handle to process name and integrity level, cached. Called from the
/// keyboard hook, so it must not do an expensive lookup per keystroke.
/// </summary>
internal sealed class ProcessInfoCache
{
    private readonly Dictionary<uint, bool> _elevationByProcessId = [];

    private IntPtr _cachedHwnd;
    private string? _cachedName;

    public string? GetProcessName(IntPtr hwnd)
    {
        if (hwnd == _cachedHwnd) return _cachedName;

        _cachedHwnd = hwnd;
        _cachedName = null;

        try
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
            if (processId != 0)
            {
                using var process = Process.GetProcessById((int)processId);
                _cachedName = process.ProcessName;
            }
        }
        catch (ArgumentException) { _cachedName = null; }
        catch (InvalidOperationException) { _cachedName = null; }

        return _cachedName;
    }

    /// <summary>
    /// True when the window's process runs at a higher integrity level than this
    /// one, which is why keystrokes sent to it would be dropped by UIPI.
    /// </summary>
    public bool IsElevated(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        if (processId == 0) return false;

        if (_elevationByProcessId.TryGetValue(processId, out var cached)) return cached;

        var elevated = false;
        var process = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);

        if (process != IntPtr.Zero)
        {
            var token = IntPtr.Zero;
            try
            {
                if (NativeMethods.OpenProcessToken(process, NativeMethods.TokenQuery, out token))
                    elevated = IntegrityLevelOf(token) > NativeMethods.SecurityMandatoryMediumRid;
            }
            finally
            {
                if (token != IntPtr.Zero) NativeMethods.CloseHandle(token);
                NativeMethods.CloseHandle(process);
            }
        }
        else
        {
            // Cannot even open the process: almost always because it sits at a
            // higher integrity level than we do.
            elevated = Marshal.GetLastWin32Error() == NativeMethods.ErrorAccessDenied;
        }

        if (_elevationByProcessId.Count > 256) _elevationByProcessId.Clear();
        _elevationByProcessId[processId] = elevated;
        return elevated;
    }

    private static int IntegrityLevelOf(IntPtr token)
    {
        NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, IntPtr.Zero, 0, out var size);
        if (size == 0) return 0;

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenIntegrityLevel, buffer, size, out size))
                return 0;

            var label = Marshal.PtrToStructure<NativeMethods.TokenMandatoryLabel>(buffer);
            var countPointer = NativeMethods.GetSidSubAuthorityCount(label.Label.Sid);
            int count = Marshal.ReadByte(countPointer);
            var ridPointer = NativeMethods.GetSidSubAuthority(label.Label.Sid, (uint)(count - 1));
            return Marshal.ReadInt32(ridPointer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
