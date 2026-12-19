// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>
/// Performs the replacement: backspace over the trigger, then insert the expansion.
///
/// Runs on its own dedicated STA thread, and that is not incidental. The low-level
/// keyboard hook lives on the UI thread; anything that sleeps on the UI thread also
/// stalls the hook, and Windows silently uninstalls a low-level hook that exceeds
/// LowLevelHooksTimeout (300 ms by default). Injection has to wait — for the target
/// to process the backspaces, and for it to read the clipboard before the old
/// contents go back — so it waits somewhere other than the hook's thread.
///
/// STA because the clipboard requires it.
/// </summary>
public sealed class TextInjector : IDisposable
{
    /// <summary>
    /// Stamped into dwExtraInfo on every event this module synthesizes, so the hook
    /// recognises its own output even when the user has turned off "ignore
    /// synthetic input". Arbitrary but distinctive: 'TXRP'.
    /// </summary>
    public static readonly IntPtr InjectionSignature = new(0x54585250);

    private readonly BlockingCollection<Job> _queue = new();
    private readonly Thread _thread;

    private volatile bool _disposed;

    public TextInjector()
    {
        _thread = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "Islet.TextReplace.Injector",
        };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>
    /// Log each expansion. Never its CONTENT: the list holds bank details and home
    /// addresses, so only the trigger and a character count ever reach the log.
    /// </summary>
    public bool Trace { get; set; }

    public void Enqueue(string label, int backspaces, string text, int trailingVirtualKey,
                        InjectionMode mode, TextReplaceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (_disposed) return;

        var job = new Job
        {
            Label = label,
            Backspaces = backspaces,
            Text = text,
            TrailingVirtualKey = trailingVirtualKey,
            Mode = mode,
            PasteDelayMs = options.PasteDelayMs,
            RestoreDelayMs = options.ClipboardRestoreDelayMs,
            RestoreClipboard = options.RestoreClipboard,
        };

        try { _queue.Add(job); }
        catch (InvalidOperationException) { /* disposed while we were queueing */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _queue.CompleteAdding(); }
        catch (ObjectDisposedException) { }

        if (!_thread.Join(1500)) Log.Write("text-replace: injector thread did not exit cleanly");

        _queue.Dispose();
    }

    // ------------------------------------------------------------------

    private sealed class Job
    {
        public required string Label { get; init; }
        public required int Backspaces { get; init; }
        // Settable because placeholders are resolved on the injector thread, after
        // the job is queued: the clipboard can only be read from an STA thread, and
        // it has to be read before the paste overwrites it with our own text.
        public required string Text { get; set; }

        /// <summary>Characters back from the end of the text where the caret belongs.</summary>
        public int CaretFromEnd { get; set; }
        public required int TrailingVirtualKey { get; init; }
        public required InjectionMode Mode { get; init; }
        public required int PasteDelayMs { get; init; }
        public required int RestoreDelayMs { get; init; }
        public required bool RestoreClipboard { get; init; }
    }

    private void WorkerLoop()
    {
        foreach (var job in _queue.GetConsumingEnumerable())
        {
            try
            {
                Run(job);
            }
            catch (Exception ex)
            {
                Log.Write($"text-replace: injection failed: {ex}");
            }
        }
    }

    private void Run(Job job)
    {
        // Before anything else, and before the clipboard is touched: {date}, {time},
        // {clipboard} and {cursor} become real text.
        if (Placeholders.Any(job.Text))
        {
            var (resolved, caret) = Placeholders.Expand(job.Text, ClipboardText);
            job.Text = resolved;
            job.CaretFromEnd = caret;
        }

        if (Trace)
        {
            Log.Write($"text-replace: expanded '{job.Label}' — {job.Backspaces} backspaces, " +
                      $"{job.Text.Length} chars, mode {job.Mode}, trailing key {job.TrailingVirtualKey}");
        }

        // A modifier the user is still holding would corrupt everything after it:
        // typing "omw?" means Shift is down when the expansion fires, which turns
        // our Ctrl+V into Ctrl+Shift+V — "paste without formatting" in some apps,
        // nothing at all in others.
        ReleaseHeldModifiers();

        if (job.Backspaces > 0)
        {
            SendBackspaces(job.Backspaces, job.PasteDelayMs);

            // Let the target chew through the backspaces before the paste goes in.
            // A flat 25 ms was not enough: with the paste queued hard behind a burst
            // of backspaces, the target can read its keyboard state before our Ctrl
            // key-down has been applied to it, and the paste then lands as a bare
            // "v", or not at all. Scale with the number of backspaces.
            //
            // The coefficient used to be 2 ms, with a floor of 40. That was fine
            // while every trigger was one short word — three backspaces and the
            // floor covered it — but phrase triggers broke it: "see you soon" is
            // twelve backspaces and got 44 ms, four more than a three-letter
            // trigger. The symptom is the first characters of the trigger surviving
            // ("sSee you soon!"), because the paste landed before the target had
            // drained the queue. Intermittent, and only ever on the long triggers.
            //
            // Four milliseconds a backspace gives a phrase real headroom and
            // leaves short triggers where they were. The wait is on this thread,
            // not the hook's, so a longer one costs responsiveness nowhere.
            var settle = Math.Clamp(job.PasteDelayMs + (job.Backspaces * 4), 40, 300);
            Thread.Sleep(settle);
        }

        if (job.Text.Length > 0)
        {
            if (job.Mode == InjectionMode.ClipboardPaste) PasteViaClipboard(job);
            else TypeUnicode(job.Text);
        }

        MoveCaretBack(job);

        if (job.TrailingVirtualKey != 0)
        {
            // Give the paste a moment to land before Return, or a chat app sends an
            // empty message ahead of the text.
            Thread.Sleep(Math.Max(job.PasteDelayMs, 15));
            TapVirtualKey(job.TrailingVirtualKey);
        }
    }

    // ---- clipboard path --------------------------------------------------

    private static void PasteViaClipboard(Job job)
    {
        var saved = job.RestoreClipboard ? CaptureClipboard() : null;

        if (!SetClipboardText(job.Text))
        {
            // Could not take the clipboard, or it does not hold what we put there.
            // Type the text rather than paste something unintended, and put the
            // user's own clipboard back in case we overwrote it on the way.
            Log.Write("text-replace: clipboard unusable; typing the expansion instead");
            if (job.RestoreClipboard) RestoreClipboard(saved);
            TypeUnicode(job.Text);
            return;
        }

        var ours = NativeMethods.GetClipboardSequenceNumber();

        SendCtrlV(job.PasteDelayMs);

        if (!job.RestoreClipboard) return;

        // How long to wait before putting the old clipboard back.
        //
        // This is the one genuinely racy moment in the design. Ctrl+V is queued
        // behind the backspaces and the target reads the clipboard whenever it gets
        // round to it. Restore too early and it pastes the PREVIOUS contents — not
        // merely wrong, but capable of dropping something private into a chat
        // window. Measured against the Windows 11 Notepad, 180 ms sat right on the
        // edge and failed intermittently. So: wait generously, and scale with the
        // number of backspaces the target has to work through first.
        var delay = Math.Clamp(job.RestoreDelayMs + (job.Backspaces * 10), 250, 2000);
        Thread.Sleep(delay);

        // Waiting longer brings the opposite hazard: the user may have copied
        // something of their own meanwhile, and a restore would destroy it. The
        // sequence number says whether the clipboard still holds what we put there.
        if (NativeMethods.GetClipboardSequenceNumber() != ours)
        {
            Log.Write("text-replace: clipboard changed by another program mid-expansion; leaving it alone");
            return;
        }

        RestoreClipboard(saved);
    }

    private static readonly string[] PreservedFormats =
    [
        DataFormats.UnicodeText,
        DataFormats.Html,
        DataFormats.Rtf,
        DataFormats.FileDrop,
        DataFormats.Bitmap,
    ];

    private static DataObject? CaptureClipboard()
    {
        try
        {
            // What GetDataObject returns is a live wrapper around whatever the
            // owning app published, and it stops working the moment the clipboard
            // changes. Copy out what matters immediately.
            var current = Clipboard.GetDataObject();
            if (current is null) return null;

            var copy = new DataObject();
            var any = false;

            foreach (var format in PreservedFormats)
            {
                try
                {
                    if (!current.GetDataPresent(format)) continue;

                    var data = current.GetData(format);
                    if (data is null) continue;

                    copy.SetData(format, data);
                    any = true;
                }
                catch (ExternalException)
                {
                    // A format we cannot round-trip. Skip it.
                }
                catch (OutOfMemoryException)
                {
                    // A very large bitmap. Better to lose one format than to fail.
                }
            }

            return any ? copy : null;
        }
        catch (ExternalException ex)
        {
            Log.Write($"text-replace: could not read the clipboard: {ex.Message}");
            return null;
        }
    }

    private static void RestoreClipboard(DataObject? saved)
    {
        try
        {
            if (saved is null) Retry(Clipboard.Clear);
            else Retry(() => Clipboard.SetDataObject(saved, copy: true));
        }
        catch (ExternalException ex)
        {
            Log.Write($"text-replace: could not restore the clipboard: {ex.Message}");
        }
    }

    /// <summary>
    /// Puts text on the clipboard, marked so clipboard managers and Windows
    /// Clipboard History skip it.
    ///
    /// This matters more than it looks. The list contains bank account numbers;
    /// without these markers, expanding one would file account details into a
    /// searchable history database as a side effect of typing.
    /// </summary>
    private static bool SetClipboardText(string text)
    {
        try
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, text);
            data.SetData(DataFormats.Text, text);

            // Documented Windows markers.
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", DwordStream(0));
            data.SetData("CanIncludeInClipboardHistory", DwordStream(0));
            data.SetData("CanUploadToCloudClipboard", DwordStream(0));

            // The long-standing de-facto marker, honoured by Ditto and others.
            data.SetData("Clipboard Viewer Ignore", DwordStream(0));

            // copy: true matters. With copy: false the data stays owned by this
            // process and is only produced when the pasting app asks for it, which
            // needs the owning thread to pump messages. This thread is a worker
            // loop with no message pump, so the request would go unanswered and the
            // target would paste whatever was there before.
            Retry(() => Clipboard.SetDataObject(data, copy: true));

            // Read it back before pasting. If the clipboard did not take our text,
            // pasting would insert whatever was there before — which could mean
            // dropping an unrelated snippet, or a password, into a chat window.
            string? readBack = null;
            try { readBack = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (ExternalException) { }

            if (!string.Equals(readBack, text, StringComparison.Ordinal))
            {
                Log.Write($"text-replace: clipboard verification failed (wanted {text.Length} chars, " +
                          $"clipboard has {(readBack is null ? "non-text" : readBack.Length + " chars")})");
                return false;
            }

            return true;
        }
        catch (ExternalException ex)
        {
            Log.Write($"text-replace: could not set the clipboard: {ex.Message}");
            return false;
        }
    }

    private static MemoryStream DwordStream(uint value) => new(BitConverter.GetBytes(value));

    /// <summary>
    /// Clipboard calls fail while another process has the clipboard open. That is
    /// routine rather than exceptional, so retry briefly before giving up.
    /// </summary>
    private static void Retry(Action action)
    {
        const int Attempts = 8;

        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (ExternalException)
            {
                if (attempt == Attempts - 1) throw;
                Thread.Sleep(12);
            }
        }
    }

    // ---- raw input --------------------------------------------------------

    private static NativeMethods.Input KeyInput(int virtualKey, ushort scan, uint flags) =>
        new()
        {
            type = NativeMethods.InputKeyboard,
            u = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KeybdInput
                {
                    wVk = (ushort)virtualKey,
                    wScan = scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = InjectionSignature,
                },
            },
        };

    private static void Send(List<NativeMethods.Input> inputs)
    {
        if (inputs.Count == 0) return;

        var array = inputs.ToArray();
        var sent = NativeMethods.SendInput((uint)array.Length, array, Marshal.SizeOf<NativeMethods.Input>());

        if (sent != array.Length)
        {
            // The usual cause is UIPI: an ordinary process cannot send input to a
            // window owned by an elevated one.
            Log.Write($"text-replace: SendInput delivered {sent} of {array.Length} events " +
                      $"(error {Marshal.GetLastWin32Error()}); the target window is probably elevated");
        }
    }

    /// <summary>
    /// Backspace over the trigger, one key at a time.
    ///
    /// The whole burst used to go in a single SendInput array, and SendInput even
    /// reported every event delivered — the log check for partial delivery never
    /// fired once. The events were injected; the target dropped them. Windows 11's
    /// Notepad is a WinUI app with an asynchronous text pipeline, and it loses keys
    /// from a burst it cannot drain in time.
    ///
    /// The symptom was the first characters of a trigger surviving the expansion —
    /// "sSee you soon!", "ty sthank you so very much" — intermittently, in about
    /// half of runs, and only ever on triggers long enough to make the burst big.
    /// Short single-word triggers never showed it, which is why it only appeared
    /// once phrase triggers existed. Waiting longer afterwards does not help: by
    /// then the keys are already gone.
    ///
    /// Same answer as Ctrl+V above: pace it. One key per injection, with a gap.
    /// </summary>
    private static void SendBackspaces(int count, int gapMs)
    {
        var gap = Math.Clamp(gapMs / 4, 2, 10);

        for (var i = 0; i < count; i++)
        {
            Send([
                KeyInput(NativeMethods.VkBack, 0, 0),
                KeyInput(NativeMethods.VkBack, 0, NativeMethods.KeyeventfKeyup),
            ]);

            if (i < count - 1) Thread.Sleep(gap);
        }
    }

    /// <summary>
    /// Ctrl+V, paced.
    ///
    /// The obvious implementation puts all four events in one SendInput array.
    /// Measured across 49 consecutive expansions, that failed 14 times: sometimes a
    /// bare "v" was left in the document because the target saw V with no Ctrl,
    /// sometimes nothing arrived at all. SendInput reported success every time —
    /// the events were injected, but the target thread can read its keyboard state
    /// before the Ctrl key-down has been applied to it, and a burst of backspaces
    /// queued ahead of the paste makes that far more likely.
    ///
    /// So: Ctrl down, pause, V, pause, Ctrl up — three separate injections.
    /// </summary>
    private static void SendCtrlV(int gapMs)
    {
        var gap = Math.Clamp(gapMs, 12, 60);

        Send([KeyInput(NativeMethods.VkControl, 0, 0)]);
        Thread.Sleep(gap);

        Send([
            KeyInput(NativeMethods.VkV, 0, 0),
            KeyInput(NativeMethods.VkV, 0, NativeMethods.KeyeventfKeyup),
        ]);
        Thread.Sleep(gap);

        Send([KeyInput(NativeMethods.VkControl, 0, NativeMethods.KeyeventfKeyup)]);
    }

    /// <summary>
    /// Puts the caret where {cursor} asked for it, by walking left over what was
    /// just inserted. Left arrow rather than a click: it needs no coordinates and
    /// behaves the same in every control.
    /// </summary>
    private static void MoveCaretBack(Job job)
    {
        if (job.CaretFromEnd <= 0) return;

        if (job.TrailingVirtualKey != 0)
        {
            // Return or Tab is about to follow. Moving the caret into the middle of
            // the text first would send or tab from there, which is never the point.
            Log.Write("text-replace: {cursor} ignored — that trigger ends with Return or Tab");
            return;
        }

        Thread.Sleep(Math.Max(job.PasteDelayMs, 15));

        // Paced, for the same reason the backspaces are: a burst of key events is
        // dropped by targets that cannot drain it in time.
        for (var i = 0; i < job.CaretFromEnd; i++)
        {
            TapVirtualKey(NativeMethods.VkLeft);
            if (i < job.CaretFromEnd - 1) Thread.Sleep(2);
        }
    }

    /// <summary>
    /// The clipboard as text, for {clipboard}. Safe to call here and nowhere else:
    /// this thread is STA, and this runs before any of our own text goes on it.
    ///
    /// The contents are never logged. People keep passwords and account numbers on
    /// the clipboard, and this module's whole promise is that what it handles does
    /// not end up in a file.
    /// </summary>
    private static string ClipboardText()
    {
        var text = string.Empty;

        try
        {
            // The same brief retry every other clipboard call in this file uses.
            // Reading collides just as readily as writing — another process holding
            // the clipboard open for a few milliseconds is routine — and without
            // this a single collision turned {clipboard} into nothing at all, with
            // no sign that anything had gone wrong.
            Retry(() => text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty);
        }
        catch (ExternalException ex)
        {
            Log.Write("text-replace: could not read the clipboard for the placeholder: " + ex.Message);
            return string.Empty;
        }

        return text;
    }

    private static void TapVirtualKey(int virtualKey) =>
        Send([
            KeyInput(virtualKey, 0, 0),
            KeyInput(virtualKey, 0, NativeMethods.KeyeventfKeyup),
        ]);

    private static void ReleaseHeldModifiers()
    {
        int[] modifiers =
        [
            NativeMethods.VkShift, NativeMethods.VkControl, NativeMethods.VkMenu,
            NativeMethods.VkLwin, NativeMethods.VkRwin,
        ];

        var inputs = new List<NativeMethods.Input>(modifiers.Length);

        foreach (var virtualKey in modifiers)
        {
            if ((NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0)
                inputs.Add(KeyInput(virtualKey, 0, NativeMethods.KeyeventfKeyup));
        }

        Send(inputs);
    }

    /// <summary>
    /// Keystroke injection: one synthetic event per UTF-16 code unit.
    ///
    /// Note what happens to newlines. There is no "insert a line break" key event —
    /// a newline can only be VK_RETURN, which SENDS the message in every chat app.
    /// That is exactly why clipboard paste is the default and this is the fallback.
    /// </summary>
    private static void TypeUnicode(string text)
    {
        var inputs = new List<NativeMethods.Input>(Math.Min(text.Length * 2, 400));

        foreach (var c in text)
        {
            switch (c)
            {
                case '\r':
                    continue;

                case '\n':
                    inputs.Add(KeyInput(NativeMethods.VkReturn, 0, 0));
                    inputs.Add(KeyInput(NativeMethods.VkReturn, 0, NativeMethods.KeyeventfKeyup));
                    break;

                case '\t':
                    inputs.Add(KeyInput(NativeMethods.VkTab, 0, 0));
                    inputs.Add(KeyInput(NativeMethods.VkTab, 0, NativeMethods.KeyeventfKeyup));
                    break;

                default:
                    // Surrogate halves each go as their own event; Windows
                    // reassembles them on the far side.
                    inputs.Add(KeyInput(0, c, NativeMethods.KeyeventfUnicode));
                    inputs.Add(KeyInput(0, c, NativeMethods.KeyeventfUnicode | NativeMethods.KeyeventfKeyup));
                    break;
            }

            // SendInput takes one array, but a very long payload is safer split, so
            // a transient failure does not lose all of it.
            if (inputs.Count >= 400)
            {
                Send(inputs);
                inputs.Clear();
                Thread.Sleep(2);
            }
        }

        Send(inputs);
    }
}
