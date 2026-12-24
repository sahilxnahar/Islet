// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.TextTools;

/// <summary>
/// Windows' own speech engine, on a thread that lives from the first sentence to the last.
///
/// Through its old interface, SAPI, and by hand. Windows' newer one is the same engine and
/// the same voices, and the library that .NET needs for it takes 24 MB that are never given
/// back. The newer voices are not in SAPI's own list, and it takes them when told where they are.
/// </summary>
internal sealed unsafe partial class Sapi : ISpeaker
{
    private static readonly Guid SpVoice = new("96749377-3391-11D2-9EE3-00C04F797396");
    private static readonly Guid IidVoice = new("6C44DF74-72B9-4992-A1EC-EF996E0422D4");
    private static readonly Guid SpObjectToken = new("EF411752-3736-4CB4-9C8C-8EF4CCB58EFE");
    private static readonly Guid IidToken = new("14056589-E16C-11D2-BB90-00C04F8EE6C0");

    // Where each function is in the two interfaces, counted from the start of IUnknown's three.
    private const int TokenSetId = 15, VoicePause = 16, VoiceResume = 17, VoiceSetVoice = 18, VoiceSpeak = 20, VoiceSetRate = 28, VoiceSetVolume = 30, VoiceWait = 32;

    private const uint Async = 1, Purge = 2, NotXml = 16;

    private readonly Queue<Action<IntPtr>> _work = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _gate = new();
    private readonly ushort _volume;
    private Action<bool>? _done;
    private bool _paused;
    private bool _over;

    /// <param name="volume">Out of a hundred. Nought for the harness, which has nobody listening.</param>
    internal Sapi(ushort volume = 100)
    {
        _volume = volume;
        // Not translated: the name is for a debugger.
        var thread = new Thread(Run) { IsBackground = true, Name = "Islet read aloud" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public void Say(string sentence, Voice voice, double speed, Action<bool> done) => Do(sapi =>
    {
        // Nobody is told about the sentence that this one interrupts.
        _done = null;
        var ok = Choose(sapi, voice.Id) && Call(sapi, VoiceSetRate, Rate(speed)) >= 0;
        fixed (char* text = sentence)
        {
            // Not as markup: "<b>" in somebody's text is read, and not obeyed.
            ok = ok && ((delegate* unmanaged<IntPtr, char*, uint, uint*, int>)Method(sapi, VoiceSpeak))(sapi, text, Async | Purge | NotXml, null) >= 0;
        }

        if (ok) _done = done;
        else done(false);
    });

    public void Pause() => Do(sapi =>
    {
        // It counts, so one too many would never be heard from again.
        if (!_paused) _ = Call(sapi, VoicePause);
        _paused = true;
    });

    public void Resume() => Do(sapi =>
    {
        if (_paused) _ = Call(sapi, VoiceResume);
        _paused = false;
    });

    public void Dispose()
    {
        lock (_gate)
        {
            // All of it in here: the thread lets the event go as soon as it has seen this.
            if (_over) return;
            _over = true;
            _work.Clear();
            _wake.Set();
        }
    }

    /// <summary>The engine counts from -10 to 10, and ten is three times as fast.</summary>
    internal static int Rate(double speed) => Math.Clamp((int)Math.Round(10 * Math.Log(speed, 3)), -10, 10);

    private void Do(Action<IntPtr> work)
    {
        lock (_gate)
        {
            if (_over) return;
            _work.Enqueue(work);
            _wake.Set();
        }
    }

    private void Run()
    {
        var sapi = IntPtr.Zero;
        try
        {
            if (CoCreateInstance(in SpVoice, IntPtr.Zero, 1, in IidVoice, out sapi) >= 0)
                _ = ((delegate* unmanaged<IntPtr, ushort, int>)Method(sapi, VoiceSetVolume))(sapi, _volume);

            while (true)
            {
                // It has an event for the end of a sentence and it is not set after a purge, so
                // it is asked. Only while something is being said.
                _wake.WaitOne(_done is null || _paused ? Timeout.Infinite : 25);

                // Without an engine every sentence fails, which is how the reader hears of it.
                while (Next() is { } work) work(sapi);

                lock (_gate)
                {
                    if (_over) break;
                }

                if (_done is null || _paused || Call(sapi, VoiceWait, 0) != 0) continue;
                var done = _done;
                _done = null;
                done(true);
            }
        }
        finally
        {
            if (sapi != IntPtr.Zero)
            {
                // Silent first, or going on in order to stop is heard as a syllable.
                _ = ((delegate* unmanaged<IntPtr, ushort, int>)Method(sapi, VoiceSetVolume))(sapi, 0);
                if (_paused) _ = Call(sapi, VoiceResume);
                _ = ((delegate* unmanaged<IntPtr, char*, uint, uint*, int>)Method(sapi, VoiceSpeak))(sapi, null, Async | Purge, null);
                Marshal.Release(sapi);

                // Otherwise the engine and its voice stay loaded until Windows gets round to it.
                CoFreeUnusedLibrariesEx(0, 0);
            }

            _wake.Dispose();
        }
    }

    private Action<IntPtr>? Next()
    {
        lock (_gate) return !_over && _work.TryDequeue(out var work) ? work : null;
    }

    private static bool Choose(IntPtr sapi, string id)
    {
        if (sapi == IntPtr.Zero || CoCreateInstance(in SpObjectToken, IntPtr.Zero, 1, in IidToken, out var token) < 0) return false;
        try
        {
            fixed (char* name = id)
            {
                return ((delegate* unmanaged<IntPtr, char*, char*, int, int>)Method(token, TokenSetId))(token, null, name, 0) >= 0
                    && ((delegate* unmanaged<IntPtr, IntPtr, int>)Method(sapi, VoiceSetVoice))(sapi, token) >= 0;
            }
        }
        finally
        {
            Marshal.Release(token);
        }
    }

    private static int Call(IntPtr self, int slot) => self == IntPtr.Zero ? -1 : ((delegate* unmanaged<IntPtr, int>)Method(self, slot))(self);

    private static int Call(IntPtr self, int slot, int value) => self == IntPtr.Zero ? -1 : ((delegate* unmanaged<IntPtr, int, int>)Method(self, slot))(self, value);

    private static void* Method(IntPtr self, int slot) => (*(void***)self)[slot];

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid kind, IntPtr outer, int context, in Guid iid, out IntPtr made);

    [LibraryImport("ole32.dll")]
    private static partial void CoFreeUnusedLibrariesEx(uint delay, uint reserved);
}
