// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Islet.Core;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace Islet.Modules.Preview;

/// <summary>What is known of a film or a sound that is being shown.</summary>
internal readonly record struct Playing(bool Ready, bool IsPlaying, bool Ended, bool HasPicture, TimeSpan At, TimeSpan Length, string Problem)
{
    internal static Playing NotYet { get; } = new(false, false, false, false, default, default, "");
}

internal static class Media
{
    internal static Content Load(Facts facts, bool isVideo, CancellationToken stop)
    {
        using var stream = new LetGoStream(facts.Path, stop);
        var start = new byte[64];
        var got = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);

        // Some of these names can hold a list of addresses instead of sound. Windows would go and
        // fetch what is in the list, and nothing here goes near the network.
        if (IsAList(start.AsSpan(0, got))) throw new NotShownException(Tr("This is a list of addresses and not a recording. Islet does not fetch them."));

        return new MediaContent(facts.Path, isVideo) { Icon = isVideo ? null : Disk.IconOf(facts) };
    }

    internal static bool IsAList(ReadOnlySpan<byte> start)
    {
        var text = Encoding.UTF8.GetString(start).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        return text.StartsWith('#') || text.StartsWith('<') || text.StartsWith('[') || text.Contains("://", StringComparison.Ordinal);
    }
}

/// <summary>
/// Plays one file with Media Foundation, which is part of Windows. WPF's own player is Windows
/// Media Player underneath: it keeps the file open, and is not on every Windows.
///
/// Everything asked of the engine is asked on one queue away from the thread that draws. It can
/// take half a second to make up its mind about a file.
/// </summary>
internal sealed partial class Player : IDisposable
{
    private readonly LetGoStream _stream;
    private readonly Action _changed;
    private readonly Lock _queue = new();
    private Task _last = Task.CompletedTask;
    private IMFMediaEngine? _engine;
    private bool _started, _closed;

    /// <param name="screen">Where a film is drawn. Zero for sound alone.</param>
    /// <param name="changed">Something is different. On another thread, and as often as the engine likes.</param>
    internal Player(string path, IntPtr screen, Action changed)
    {
        _stream = new LetGoStream(path, CancellationToken.None);
        _changed = changed;
        Do(() => Open(path, screen));
    }

    /// <summary>As of the last time anything was asked or heard.</summary>
    internal Playing Now { get; private set; } = Playing.NotYet;

    internal void Play() => Do(() =>
    {
        if (Now.Ended) _engine?.SetCurrentTime(0);
        _ = _engine?.Play();
    });

    internal void Pause() => Do(() => _engine?.Pause());

    internal void GoTo(TimeSpan at) => Do(() => _engine?.SetCurrentTime(at.TotalSeconds));

    internal void SetVolume(double volume) => Do(() => _engine?.SetVolume(Math.Clamp(volume, 0, 1)));

    /// <summary>Reads where it has got to. The answer is in <see cref="Now"/>, and <c>changed</c> is called.</summary>
    internal void Look() => Do(static () => { });

    /// <summary>The place it is drawn in has another size.</summary>
    internal void Fit(int width, int height) => Do(() =>
    {
        var to = new Rect { Right = Math.Max(1, width), Bottom = Math.Max(1, height) };
        var black = 0xFF000000u;
        _ = (_engine as IMFMediaEngineEx)?.UpdateVideoStream(IntPtr.Zero, ref to, ref black);
    });

    private void Do(Action what)
    {
        lock (_queue)
        {
            if (_closed) return;
            _last = _last.ContinueWith(_ => Safely(what), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void Safely(Action what)
    {
        try
        {
            what();
            if (_engine is { } engine && Now.Problem.Length == 0) Now = Read(engine);
        }
        catch (Exception ex)
        {
            Log.Write($"preview: a recording could not be played ({ex.GetType().Name}, 0x{ex.HResult:X8})");
            Now = Now with { Problem = CannotPlay };
        }

        _changed();
    }

    private static string CannotPlay => Tr("Windows cannot play this file. It may need a codec that is not installed, or be damaged.");

    private static Playing Read(IMFMediaEngine engine)
    {
        const int HasCurrentData = 2;
        var length = engine.GetDuration();
        return new Playing(
            engine.GetReadyState() >= HasCurrentData, engine.IsPaused() == 0 && engine.IsEnded() == 0, engine.IsEnded() != 0, engine.HasVideo() != 0,
            Time(engine.GetCurrentTime()), Time(length), "");

        // Not a number until it is known, and endless for a broadcast.
        static TimeSpan Time(double seconds) => seconds is > 0 and < 1e6 ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
    }

    private void Open(string path, IntPtr screen)
    {
        const int Version = 0x00020070, AudioOnly = 1;

        Marshal.ThrowExceptionForHR(MFStartup(Version, 0));
        _started = true;

        Marshal.ThrowExceptionForHR(MFCreateAttributes(out var attributes, 2));
        Marshal.ThrowExceptionForHR(attributes.SetUnknown(new Guid("c60381b8-83a4-41f8-a3d0-de05076849a9"), new Listener(this)));
        if (screen != IntPtr.Zero) Marshal.ThrowExceptionForHR(attributes.SetUINT64(new Guid("d988879b-67c9-4d92-baa7-6eadd446039d"), screen));

        var factory = (IMFMediaEngineClassFactory)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("B44392DA-499B-446b-A4CB-005FEAD0E6D5"), throwOnError: true)!)!;
        Marshal.ThrowExceptionForHR(factory.CreateInstance(screen == IntPtr.Zero ? AudioOnly : 0, attributes, out _engine));
        Marshal.ReleaseComObject(factory);
        Marshal.ReleaseComObject(attributes);

        _ = _engine.SetAutoPlay(0);
        Marshal.ThrowExceptionForHR(MFCreateMFByteStreamOnStream(new ComStream(_stream), out var bytes));

        // The name is only looked at for its ending.
        Marshal.ThrowExceptionForHR(((IMFMediaEngineEx)_engine).SetSourceFromByteStream(bytes, "preview" + Path.GetExtension(path)));
        Marshal.ReleaseComObject(bytes);
    }

    private void Heard(int what)
    {
        const int Error = 5;
        if (what == Error) Do(() => Now = Now with { Problem = CannotPlay, IsPlaying = false });
        else Look();
    }

    public void Dispose()
    {
        lock (_queue)
        {
            if (_closed) return;
            _closed = true;
            _last = _last.ContinueWith(_ => Close(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            lock (Closing)
            {
                Closing.RemoveAll(static t => t.IsCompleted);
                Closing.Add(_last);
            }
        }
    }

    private static readonly List<Task> Closing = [];

    /// <summary>
    /// Gives players that are being closed a moment to finish. A process that ends while the engine
    /// is in the middle of something can be left spinning, with nobody able to stop it.
    /// </summary>
    internal static void LetThemFinish()
    {
        Task[] closing;
        lock (Closing) closing = [.. Closing];
        if (closing.Length > 0 && !Task.WhenAll(closing).Wait(TimeSpan.FromSeconds(2))) Log.Write("preview: a player was still closing after two seconds");
    }

    /// <summary>For the checks: done when everything asked so far is.</summary>
    internal Task Finished { get { lock (_queue) return _last; } }

    private void Close()
    {
        try
        {
            // Told to stop first. What it reads from goes last, or it would complain on the way out.
            if (_engine is not null)
            {
                _ = _engine.Shutdown();
                Marshal.FinalReleaseComObject(_engine);
                _engine = null;
            }

            if (_started) _ = MFShutdown();
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException)
        {
            Log.Write($"preview: the player did not close cleanly ({ex.GetType().Name})");
        }
        finally
        {
            _stream.Dispose();
        }
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Listener(Player player) : IMFMediaEngineNotify
    {
        public int EventNotify(int what, nint first, int second)
        {
            player.Heard(what);
            return 0;
        }
    }

    // ---- Media Foundation's own interfaces. Methods nobody calls are here because the order counts. ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(int version, int flags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    private static extern int MFCreateAttributes(out IMFAttributes attributes, int size);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMFByteStreamOnStream(ComTypes.IStream stream, out IMFByteStream bytes);

    /// <summary>Only ever handed on. It must have a type all the same, or the engine is given another part of the object.</summary>
    [ComImport, Guid("ad4c1b00-4bf7-422f-9175-756693d9130d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFByteStream;

    [ComImport, Guid("4D645ACE-26AA-4688-9BE1-DF3516990B93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaEngineClassFactory
    {
        [PreserveSig] int CreateInstance(int flags, IMFAttributes attributes, out IMFMediaEngine engine);
    }

    [ComImport, Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaEngineNotify
    {
        [PreserveSig] int EventNotify(int what, nint first, int second);
    }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        void GetItem();
        void GetItemType();
        void CompareItem();
        void Compare();
        void GetUINT32();
        void GetUINT64();
        void GetDouble();
        void GetGUID();
        void GetStringLength();
        void GetString();
        void GetAllocatedString();
        void GetBlobSize();
        void GetBlob();
        void GetAllocatedBlob();
        void GetUnknown();
        void SetItem();
        void DeleteItem();
        void DeleteAllItems();
        void SetUINT32();
        [PreserveSig] int SetUINT64(in Guid key, long value);
        void SetDouble();
        void SetGUID();
        void SetString();
        void SetBlob();
        [PreserveSig] int SetUnknown(in Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
    }

    [ComImport, Guid("98a1b0bb-03eb-4935-ae7c-93c1fa0e1c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaEngine
    {
        void GetError();
        void SetErrorCode();
        void SetSourceElements();
        void SetSource();
        void GetCurrentSource();
        [PreserveSig] ushort GetNetworkState();
        [PreserveSig] int GetPreload();
        [PreserveSig] int SetPreload(int how);
        void GetBuffered();
        [PreserveSig] int Load();
        void CanPlayType();
        [PreserveSig] ushort GetReadyState();
        [PreserveSig] int IsSeeking();
        [PreserveSig] double GetCurrentTime();
        [PreserveSig] int SetCurrentTime(double seconds);
        [PreserveSig] double GetStartTime();
        [PreserveSig] double GetDuration();
        [PreserveSig] int IsPaused();
        [PreserveSig] double GetDefaultPlaybackRate();
        [PreserveSig] int SetDefaultPlaybackRate(double rate);
        [PreserveSig] double GetPlaybackRate();
        [PreserveSig] int SetPlaybackRate(double rate);
        void GetPlayed();
        void GetSeekable();
        [PreserveSig] int IsEnded();
        [PreserveSig] int GetAutoPlay();
        [PreserveSig] int SetAutoPlay(int on);
        [PreserveSig] int GetLoop();
        [PreserveSig] int SetLoop(int on);
        [PreserveSig] int Play();
        [PreserveSig] int Pause();
        [PreserveSig] int GetMuted();
        [PreserveSig] int SetMuted(int on);
        [PreserveSig] double GetVolume();
        [PreserveSig] int SetVolume(double volume);
        [PreserveSig] int HasVideo();
        [PreserveSig] int HasAudio();
        [PreserveSig] int GetNativeVideoSize(out int width, out int height);
        [PreserveSig] int GetVideoAspectRatio(out int width, out int height);
        [PreserveSig] int Shutdown();
    }

    [ComImport, Guid("83015ead-b1e6-40d0-a98a-37145ffe1ad1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaEngineEx
    {
        void GetError();
        void SetErrorCode();
        void SetSourceElements();
        void SetSource();
        void GetCurrentSource();
        void GetNetworkState();
        void GetPreload();
        void SetPreload();
        void GetBuffered();
        void Load();
        void CanPlayType();
        void GetReadyState();
        void IsSeeking();
        void GetCurrentTime();
        void SetCurrentTime();
        void GetStartTime();
        void GetDuration();
        void IsPaused();
        void GetDefaultPlaybackRate();
        void SetDefaultPlaybackRate();
        void GetPlaybackRate();
        void SetPlaybackRate();
        void GetPlayed();
        void GetSeekable();
        void IsEnded();
        void GetAutoPlay();
        void SetAutoPlay();
        void GetLoop();
        void SetLoop();
        void Play();
        void Pause();
        void GetMuted();
        void SetMuted();
        void GetVolume();
        void SetVolume();
        void HasVideo();
        void HasAudio();
        void GetNativeVideoSize();
        void GetVideoAspectRatio();
        void Shutdown();
        void TransferVideoFrame();
        void OnVideoStreamTick();
        [PreserveSig] int SetSourceFromByteStream(IMFByteStream bytes, [MarshalAs(UnmanagedType.BStr)] string name);
        void GetStatistics();
        [PreserveSig] int UpdateVideoStream(IntPtr from, ref Rect to, ref uint border);
    }
}
