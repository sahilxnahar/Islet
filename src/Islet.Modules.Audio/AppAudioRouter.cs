// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Threading;
using Islet.Core;
using Islet.Core.Audio;

namespace Islet.Modules.Audio;

/// <summary>
/// Sending one application's sound to a device of its own.
///
/// <para>This is the undocumented half of the module, and it is a good deal
/// further off the map than <c>IPolicyConfig</c> next door. Windows has shipped
/// this capability to users since Windows 10 1803 — Settings, System, Sound,
/// "App volume and device preferences" — and has never shipped an API for it.
/// There is no header, no IDL and no documentation page. The interface has to be
/// declared by hand and reached through
/// <c>RoGetActivationFactory("Windows.Media.Internal.AudioPolicyConfig")</c>.</para>
///
/// <para><b>Everything below was established on real hardware before any of it
/// was written</b>, by a probe that is still in <c>probe\</c> so the next person
/// can re-run it rather than take this on trust. Each paragraph says what was
/// observed rather than what is believed.</para>
///
/// <list type="number">
/// <item><description><b>The factory activates unelevated.</b>
/// <c>RoGetActivationFactory</c> returned <c>S_OK</c> on Windows 11 build 26300
/// from an ordinary user process.</description></item>
///
/// <item><description><b>The interface id was read off the object, not guessed.</b>
/// <c>IInspectable::GetIids</c> on the factory returns exactly two:
/// <c>IActivationFactory</c> and <c>{ab3d4648-e242-459f-b02f-541c70306324}</c>.
/// The older <c>{2a59116d-…}</c> is tried as a fallback for machines that offer
/// that one instead, and costs a <c>QueryInterface</c> to find out.</description></item>
///
/// <item><description><b>.NET cannot marshal IInspectable.</b>
/// <c>ComInterfaceType.InterfaceIsIInspectable</c> throws
/// <c>PlatformNotSupportedException</c> on .NET Core and later. So the interface
/// is declared as <c>IUnknown</c> and the three <c>IInspectable</c> slots are
/// written out by hand. They are never called; they are there so the slots after
/// them land in the right place.</description></item>
///
/// <item><description><b>The process must have asked Windows for the default
/// endpoint first.</b> This one cost an hour. Without it, every call — including
/// a plain read of our own process — returns <c>E_INVALIDARG</c>, which looks
/// exactly like a wrong vtable slot and sends you hunting in the wrong place.
/// One <c>GetDefaultAudioEndpoint</c> anywhere in the process is enough; merely
/// enumerating endpoints is not. See <see cref="WarmUp"/>.</description></item>
///
/// <item><description><b>The device is named by its interface path, not its
/// endpoint id.</b> See <see cref="EndpointPath"/>. A bare endpoint id is
/// refused with <c>E_INVALIDARG</c>.</description></item>
///
/// <item><description><b>Windows does the remembering.</b> One process set an
/// override for itself and exited without clearing it; a new process from the
/// same executable read it straight back. The override is keyed by the
/// executable and lives in
/// <c>HKCU\Software\Microsoft\Multimedia\Audio\DefaultEndpoint</c>, which is
/// where the Settings app keeps its own. Clearing removed the two role values
/// and left the application's row empty — a real clear, not a re-pin.</description></item>
/// </list>
///
/// <para><b>What it does when it does not work.</b> Every call returns its
/// HRESULT and nothing throws. If the factory cannot be had at all,
/// <see cref="Available"/> is false, <see cref="Unavailable"/> says so in a
/// sentence, and the settings page shows that sentence instead of a row of
/// switches that would do nothing. A feature that silently does nothing is worse
/// than one that admits it is missing.</para>
/// </summary>
internal static partial class AppAudioRouter
{
    private const int SOk = 0;
    private const int EInvalidArg = unchecked((int)0x80070057);

    private const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";

    /// <summary>eRender. This routes outputs; microphones are left alone.</summary>
    private const int Render = 0;

    /// <summary>
    /// eConsole and eMultimedia, which are set separately and both have to be
    /// set. Which one an application asks for is up to the application: a media
    /// player usually opens eMultimedia, a game or a notification sound usually
    /// opens eConsole, and plenty of programs use whichever their audio library
    /// defaults to. Setting one and not the other gives a feature that works for
    /// some applications and not others, with nothing on screen to explain it.
    ///
    /// <para><b>eCommunications is deliberately not set.</b> That role is the one
    /// Windows itself swings to the headset when a call starts, and it is chosen
    /// in the Sound control panel as a separate "default communications device".
    /// Pinning it per application would quietly overrule that choice — and the
    /// example everybody wants from this feature, music on the speakers while a
    /// call holds the headset, is the communications role doing its job. This is
    /// reasoning rather than a measurement, and it is the one judgement here that
    /// is not backed by the probe.</para>
    /// </summary>
    private static readonly int[] Roles = [0, 1];

    private static readonly Lock Gate = new();

    private static IAudioPolicyConfigFactory? _factory;
    private static bool _asked;
    private static bool _warm;
    private static string? _why;

    /// <summary>
    /// Whether per-application routing can be done on this machine. Worked out
    /// once, by really getting the factory and really reading this process's own
    /// setting back — not by looking at a build number.
    /// </summary>
    internal static bool Available
    {
        get
        {
            lock (Gate) return Factory() is not null;
        }
    }

    /// <summary>Why it is not available, in a sentence for the settings page. Null when it is.</summary>
    internal static string? Unavailable
    {
        get
        {
            lock (Gate)
            {
                Factory();
                return _why;
            }
        }
    }

    /// <summary>
    /// The endpoint id this process is currently pinned to, or null for "no
    /// override — it follows the default". Reads the eConsole role, because the
    /// two are always written together.
    /// </summary>
    internal static string? Current(uint processId)
    {
        lock (Gate)
        {
            var factory = Factory();
            if (factory is null) return null;

            var hr = Read(factory, processId, Roles[0], out var path);

            // One retry after a re-warm. The warm-up is per process and survives,
            // but a COM apartment that went away and came back has been known to
            // need it again, and the symptom is this exact HRESULT.
            if (hr == EInvalidArg && Rewarm())
                hr = Read(factory, processId, Roles[0], out path);

            return hr == SOk ? EndpointPath.DeviceId(path) : null;
        }
    }

    /// <summary>
    /// Pins an application to an output, for both roles. Returns <c>S_OK</c>, or
    /// the HRESULT Windows gave — <c>E_INVALIDARG</c> for a process that has gone
    /// or cannot be opened, and for a device that is not plugged in.
    /// </summary>
    internal static int Set(uint processId, string endpointId)
    {
        var path = EndpointPath.For(endpointId);
        if (path is null)
        {
            Log.Write($"audio: {AudioEndpoints.Brief(endpointId ?? "")} is not an endpoint id to route to");
            return EInvalidArg;
        }

        return Write(processId, path);
    }

    /// <summary>
    /// Takes the override off, so the application follows whatever the default is
    /// from now on. A null string is what does it; passing today's default
    /// instead would pin the application to that device forever, which is the
    /// failure this whole feature exists to avoid.
    /// </summary>
    internal static int Clear(uint processId) => Write(processId, null);

    private static int Write(uint processId, string? path)
    {
        lock (Gate)
        {
            var factory = Factory();
            if (factory is null) return EInvalidArg;

            var hr = WriteRoles(factory, processId, path);
            if (hr == EInvalidArg && Rewarm()) hr = WriteRoles(factory, processId, path);
            return hr;
        }
    }

    private static int WriteRoles(IAudioPolicyConfigFactory factory, uint processId, string? path)
    {
        var worst = SOk;

        foreach (var role in Roles)
        {
            var handle = IntPtr.Zero;

            try
            {
                if (path is not null && WindowsCreateString(path, path.Length, out handle) != SOk)
                    return EInvalidArg;

                var hr = factory.SetPersistedDefaultAudioEndpoint(processId, Render, role, handle);

                // Both roles are attempted even if the first fails, so an
                // application is never left pinned for one role and not the other.
                if (hr != SOk && worst == SOk) worst = hr;
            }
            finally
            {
                if (handle != IntPtr.Zero) WindowsDeleteString(handle);
            }
        }

        return worst;
    }

    private static int Read(IAudioPolicyConfigFactory factory, uint processId, int role, out string? path)
    {
        path = null;

        var hr = factory.GetPersistedDefaultAudioEndpoint(processId, Render, role, out var handle);
        if (hr != SOk) return hr;

        // A null handle is WinRT's empty string, and here it means "no override".
        if (handle == IntPtr.Zero) return SOk;

        try
        {
            var buffer = WindowsGetStringRawBuffer(handle, out var length);
            if (length > 0 && buffer != IntPtr.Zero) path = Marshal.PtrToStringUni(buffer, (int)length);
        }
        finally
        {
            WindowsDeleteString(handle);
        }

        return SOk;
    }

    /// <summary>
    /// Gets the factory, once, and remembers either it or why not. Called under
    /// <see cref="Gate"/>.
    /// </summary>
    private static IAudioPolicyConfigFactory? Factory()
    {
        if (_asked) return _factory;
        _asked = true;

        try
        {
            if (WindowsCreateString(ClassName, ClassName.Length, out var classId) != SOk)
            {
                _why = "Windows would not name the audio policy class.";
                return null;
            }

            try
            {
                // The modern id first, then the older one. Both have been seen in
                // the wild; which a machine offers is not predictable from its
                // build number, so it is asked rather than assumed.
                foreach (var iid in (ReadOnlySpan<string>)[
                    "ab3d4648-e242-459f-b02f-541c70306324",
                    "2a59116d-6c4f-45e0-a74f-707e3fef9258"])
                {
                    var id = new Guid(iid);
                    var hr = RoGetActivationFactory(classId, ref id, out var raw);
                    if (hr != SOk || raw == IntPtr.Zero) continue;

                    try
                    {
                        if (Marshal.GetObjectForIUnknown(raw) is not IAudioPolicyConfigFactory factory) continue;

                        _factory = factory;
                    }
                    finally
                    {
                        Marshal.Release(raw);
                    }

                    if (_factory is null) continue;

                    // Prove it, rather than assume it: warm the process up and
                    // read this process's own setting back. A factory that hands
                    // out E_INVALIDARG for that is no use to anybody, and finding
                    // out now means the settings page can say so instead of
                    // showing switches that quietly do nothing.
                    WarmUp();
                    if (Read(_factory, (uint)Environment.ProcessId, Roles[0], out _) == SOk)
                    {
                        Log.Write($"audio: per-application routing is available ({iid})");
                        return _factory;
                    }

                    _factory = null;
                }

                _why = "Windows did not offer the per-application audio interface on this build.";
                return null;
            }
            finally
            {
                WindowsDeleteString(classId);
            }
        }
        catch (COMException ex)
        {
            _why = $"Windows refused the per-application audio interface (0x{ex.HResult:X8}).";
            Log.Write("audio: " + _why);
            return null;
        }
        catch (InvalidCastException ex)
        {
            _why = "The per-application audio interface is not the shape this build of Islet expects.";
            Log.Write($"audio: {_why} ({ex.Message})");
            return null;
        }
        catch (PlatformNotSupportedException ex)
        {
            _why = "This runtime cannot talk to the per-application audio interface.";
            Log.Write($"audio: {_why} ({ex.Message})");
            return null;
        }
    }

    /// <summary>
    /// Asks Windows for the default output once, which is what makes the policy
    /// calls work.
    ///
    /// <para>This is not a guess about COM initialisation. It was measured: with
    /// no warm-up every call returns <c>E_INVALIDARG</c>; after creating an
    /// <c>IMMDeviceEnumerator</c> alone it still does; after one
    /// <c>GetDefaultAudioEndpoint</c> it works, and nothing further is needed.
    /// Presumably that call is what joins the process to the audio engine so the
    /// engine can resolve a process id to an application. Whatever the reason,
    /// the measurement is the thing: a module that skipped this would work on the
    /// developer's machine — where something else has usually asked for the
    /// default already — and fail on a clean start.</para>
    /// </summary>
    private static void WarmUp()
    {
        if (_warm) return;
        _warm = true;
        AudioEndpoints.DefaultId(AudioDirection.Output);
    }

    private static bool Rewarm()
    {
        if (!_warm) return false;
        _warm = false;
        WarmUp();
        return true;
    }

    // ---- the interface, declared by hand --------------------------------

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, int length, out IntPtr hstring);

    /// <summary>
    /// Declared as returning nothing although it returns an HRESULT. It frees a
    /// string and is documented always to succeed, including for a null handle,
    /// and there is nothing a caller could usefully do about a failure while
    /// unwinding a <c>finally</c>.
    /// </summary>
    [LibraryImport("combase.dll")]
    private static partial void WindowsDeleteString(IntPtr hstring);

    [LibraryImport("combase.dll")]
    private static partial IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    /// <summary>
    /// <c>IAudioPolicyConfigFactory</c>, as the vtable actually lays it out.
    ///
    /// <para>Dispatch is by slot, so every method before the three that matter
    /// has to be present and in order. They are named rather than numbered
    /// because a declaration that is off by one calls a <i>different method</i>
    /// and may still return <c>S_OK</c>; a stack trace through
    /// <c>Slot10_SetVolumeGroupMuteForId</c> says what went wrong at a glance,
    /// and <c>Unknown10</c> does not. None of them is ever called.</para>
    ///
    /// <para>The first three are <c>IInspectable</c>, written out because .NET no
    /// longer marshals it. The layout matches the one EarTrumpet uses, and was
    /// confirmed here by behaviour rather than by reading: a round trip through
    /// slots 25 and 26 returns the exact string that was written, while a bare
    /// endpoint id, a device that is not present and a process id that does not
    /// exist are each refused with <c>E_INVALIDARG</c>. A wrong slot does not
    /// discriminate like that.</para>
    /// </summary>
    [ComImport]
    [Guid("ab3d4648-e242-459f-b02f-541c70306324")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioPolicyConfigFactory
    {
        // IInspectable.
        [PreserveSig] int GetIids(out int count, out IntPtr iids);
        [PreserveSig] int GetRuntimeClassName(out IntPtr name);
        [PreserveSig] int GetTrustLevel(out int level);

        // Nineteen methods this module has no business calling, kept so the
        // three below land on the right slots.
        [PreserveSig] int Slot01AddCtxVolumeChange();
        [PreserveSig] int Slot02RemoveCtxVolumeChanged();
        [PreserveSig] int Slot03AddRingerVibrateStateChanged();
        [PreserveSig] int Slot04RemoveRingerVibrateStateChange();
        [PreserveSig] int Slot05SetVolumeGroupGainForId();
        [PreserveSig] int Slot06GetVolumeGroupGainForId();
        [PreserveSig] int Slot07GetActiveVolumeGroupForEndpointId();
        [PreserveSig] int Slot08GetVolumeGroupsForEndpoint();
        [PreserveSig] int Slot09GetCurrentVolumeContext();
        [PreserveSig] int Slot10SetVolumeGroupMuteForId();
        [PreserveSig] int Slot11GetVolumeGroupMuteForId();
        [PreserveSig] int Slot12SetRingerVibrateState();
        [PreserveSig] int Slot13GetRingerVibrateState();
        [PreserveSig] int Slot14SetPreferredChatApplication();
        [PreserveSig] int Slot15ResetPreferredChatApplication();
        [PreserveSig] int Slot16GetPreferredChatApplication();
        [PreserveSig] int Slot17GetCurrentChatApplications();
        [PreserveSig] int Slot18AddChatContextChanged();
        [PreserveSig] int Slot19RemoveChatContextChanged();

        /// <summary><paramref name="deviceId"/> is an HSTRING, or null to clear.</summary>
        [PreserveSig]
        int SetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, IntPtr deviceId);

        [PreserveSig]
        int GetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, out IntPtr deviceId);

        /// <summary>
        /// Wipes every application's setting at once, including ones set in the
        /// Settings app that Islet knows nothing about. Declared because the slot
        /// has to exist; never called, and it should stay that way.
        /// </summary>
        [PreserveSig]
        int ClearAllPersistedApplicationDefaultEndpoints();
    }
}
