// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;

namespace Islet.Core.Audio;

/// <summary>Which way sound is going through a device.</summary>
public enum AudioDirection
{
    /// <summary>Speakers, headphones, HDMI — anything that makes sound.</summary>
    Output = 0,

    /// <summary>Microphones — anything that captures it.</summary>
    Input = 1,
}

/// <summary>
/// One sound device, as Windows lists it.
/// </summary>
/// <param name="Id">
/// The endpoint id — a long string beginning <c>{0.0.0.00000000}</c>. Stable
/// across reboots and across unplugging and replugging the same hardware, which
/// is what makes a saved priority list worth anything. The friendly name is not:
/// two identical headsets have the same name and different ids.
/// </param>
/// <param name="Name">What the Sound control panel calls it.</param>
/// <param name="Direction">Output or input.</param>
/// <param name="IsDefault">True when this is the default for the console role.</param>
/// <param name="IsDefaultCommunications">True when it is the default for calls.</param>
public sealed record AudioEndpoint(
    string Id,
    string Name,
    AudioDirection Direction,
    bool IsDefault,
    bool IsDefaultCommunications);

/// <summary>
/// Whole sound devices: list them, pick the default one, mute them.
///
/// This is the endpoint half of Core Audio. The session half — one slider per
/// running app — is <see cref="AudioMixer"/>, and both sit on the interfaces in
/// <see cref="CoreAudio"/>. The extra interfaces that only endpoint work needs
/// are declared at the bottom of this file rather than in a second copy
/// somewhere else.
///
/// <para><b>On changing the default device.</b> There is no documented API for
/// it. Windows exposes picking a default to the user and to nobody else; the
/// Sound control panel does it through <c>IPolicyConfig</c>, an undocumented
/// interface on an undocumented coclass that has nevertheless been present and
/// unchanged from Windows Vista through Windows 11. Every tool that switches
/// audio devices — NirCmd, SoundSwitch, AudioSwitcher — uses it, because there
/// is nothing else. It is wrapped here so that the one unsupported call in the
/// suite is in one place, is checked for failure, and degrades to "could not
/// switch" rather than to a crash.</para>
/// </summary>
public static partial class AudioEndpoints
{
    private const int DeviceStateActive = 0x1;
    private const int ClsCtxInprocServer = 1;

    private static Guid _noEvent = Guid.Empty;

    /// <summary>
    /// Every device Windows currently has switched on and present, in no
    /// particular order.
    ///
    /// Only <c>DEVICE_STATE_ACTIVE</c>: a disabled device, or one whose hardware
    /// is unplugged, is not somewhere sound can go, and a priority list that
    /// could select one would switch the machine to silence.
    /// </summary>
    public static IReadOnlyList<AudioEndpoint> List(AudioDirection direction)
    {
        var found = new List<AudioEndpoint>();

        try
        {
            var enumerator = Enumerator();
            if (enumerator is null) return found;

            var flow = direction == AudioDirection.Output ? CoreAudio.DataFlow.Render : CoreAudio.DataFlow.Capture;

            var defaultId = DefaultIdFrom(enumerator, flow, CoreAudio.Role.Console);
            var commsId = DefaultIdFrom(enumerator, flow, CoreAudio.Role.Communications);

            if (enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out var collection) != CoreAudio.SOk ||
                collection is null)
            {
                return found;
            }

            try
            {
                if (collection.GetCount(out var count) != CoreAudio.SOk) return found;

                for (var i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var device) != CoreAudio.SOk || device is null) continue;

                    try
                    {
                        if (device.GetId(out var id) != CoreAudio.SOk || string.IsNullOrEmpty(id)) continue;

                        found.Add(new AudioEndpoint(
                            id,
                            NameOf(device, id),
                            direction,
                            string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase),
                            string.Equals(id, commsId, StringComparison.OrdinalIgnoreCase)));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(collection);
            }
        }
        catch (COMException ex)
        {
            Log.Write($"audio: could not list {direction} devices: 0x{ex.HResult:X8}");
        }
        catch (InvalidCastException ex)
        {
            Log.Write($"audio: endpoint interface mismatch: {ex.Message}");
        }

        return found;
    }

    /// <summary>The id of the current default, or null when there is not one.</summary>
    public static string? DefaultId(AudioDirection direction, bool communications = false)
    {
        try
        {
            var enumerator = Enumerator();
            if (enumerator is null) return null;

            var flow = direction == AudioDirection.Output ? CoreAudio.DataFlow.Render : CoreAudio.DataFlow.Capture;
            return DefaultIdFrom(
                enumerator, flow, communications ? CoreAudio.Role.Communications : CoreAudio.Role.Console);
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes <paramref name="deviceId"/> the default, for all three roles.
    ///
    /// All three on purpose. Windows keeps a separate default for calls, and
    /// setting only the console one leaves a video call still on the device the
    /// user has just moved away from — which looks exactly like the switch not
    /// having worked.
    /// </summary>
    /// <returns>False when the device is gone or Windows refused.</returns>
    public static bool SetDefault(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        object? raw = null;

        try
        {
            raw = Activator.CreateInstance(Type.GetTypeFromCLSID(PolicyConfigClsid)!);
            if (raw is null) return false;

            if (raw is IPolicyConfig policy)
            {
                var ok = true;
                foreach (var role in Roles)
                {
                    var hr = policy.SetDefaultEndpoint(deviceId, role);
                    if (hr != CoreAudio.SOk)
                    {
                        Log.Write($"audio: could not make {Brief(deviceId)} the default for {role}: 0x{hr:X8}");
                        ok = false;
                    }
                }

                return ok;
            }

            if (raw is IPolicyConfigVista vista)
            {
                // Older shape, kept because the cost of trying it is one QueryInterface
                // and the cost of not having it is the feature silently not working.
                var ok = true;
                foreach (var role in Roles)
                {
                    if (vista.SetDefaultEndpoint(deviceId, role) != CoreAudio.SOk) ok = false;
                }

                return ok;
            }

            Log.Write("audio: the policy-config object does not offer an interface we know.");
            return false;
        }
        catch (COMException ex)
        {
            Log.Write($"audio: switching the default device failed: 0x{ex.HResult:X8}");
            return false;
        }
        catch (InvalidCastException ex)
        {
            Log.Write($"audio: policy-config interface mismatch: {ex.Message}");
            return false;
        }
        catch (ArgumentNullException)
        {
            // Type.GetTypeFromCLSID returned nothing: the coclass is not registered.
            Log.Write("audio: this machine has no policy-config object; cannot switch devices.");
            return false;
        }
        finally
        {
            if (raw is not null) Marshal.ReleaseComObject(raw);
        }
    }

    private static readonly CoreAudio.Role[] Roles =
        [CoreAudio.Role.Console, CoreAudio.Role.Multimedia, CoreAudio.Role.Communications];

    // ---- mute and volume, per device ------------------------------------

    /// <summary>Mutes or unmutes one device. False when it could not be reached.</summary>
    public static bool SetMute(string deviceId, bool mute)
    {
        var volume = VolumeOf(deviceId);
        if (volume is null) return false;

        try
        {
            return volume.SetMute(mute, ref _noEvent) == CoreAudio.SOk;
        }
        catch (COMException ex)
        {
            Log.Write($"audio: could not set mute on {Brief(deviceId)}: 0x{ex.HResult:X8}");
            return false;
        }
        finally
        {
            Marshal.ReleaseComObject(volume);
        }
    }

    /// <summary>
    /// Reads a device's mute state back from Windows. Null when the device could
    /// not be reached at all, which is different from "not muted" and must not be
    /// collapsed into it: a mic Islet cannot see is a mic Islet has not silenced.
    /// </summary>
    public static bool? IsMuted(string deviceId)
    {
        var volume = VolumeOf(deviceId);
        if (volume is null) return null;

        try
        {
            return volume.GetMute(out var muted) == CoreAudio.SOk ? muted : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(volume);
        }
    }

    /// <summary>A device's volume as 0.0 to 1.0, or null when it is out of reach.</summary>
    public static float? Volume(string deviceId)
    {
        var volume = VolumeOf(deviceId);
        if (volume is null) return null;

        try
        {
            return volume.GetMasterVolumeLevelScalar(out var level) == CoreAudio.SOk ? level : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(volume);
        }
    }

    /// <summary>Sets a device's volume. <paramref name="level"/> is 0.0 to 1.0.</summary>
    public static bool SetVolume(string deviceId, float level)
    {
        var volume = VolumeOf(deviceId);
        if (volume is null) return false;

        try
        {
            return volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), ref _noEvent) == CoreAudio.SOk;
        }
        catch (COMException ex)
        {
            Log.Write($"audio: could not set the volume on {Brief(deviceId)}: 0x{ex.HResult:X8}");
            return false;
        }
        finally
        {
            Marshal.ReleaseComObject(volume);
        }
    }

    private static CoreAudio.IAudioEndpointVolume? VolumeOf(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return null;

        try
        {
            var enumerator = Enumerator();
            if (enumerator is null) return null;

            if (enumerator.GetDevice(deviceId, out var device) != CoreAudio.SOk || device is null) return null;

            try
            {
                var iid = typeof(CoreAudio.IAudioEndpointVolume).GUID;
                return device.Activate(ref iid, ClsCtxInprocServer, IntPtr.Zero, out var raw) == CoreAudio.SOk
                    ? raw as CoreAudio.IAudioEndpointVolume
                    : null;
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        catch (COMException ex)
        {
            Log.Write($"audio: could not reach {Brief(deviceId)}: 0x{ex.HResult:X8}");
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
    }

    // ---- helpers ---------------------------------------------------------

    internal static IMMDeviceEnumeratorFull? Enumerator()
    {
        try
        {
            return new CoreAudio.MMDeviceEnumerator() as IMMDeviceEnumeratorFull;
        }
        catch (COMException ex)
        {
            Log.Write($"audio: no device enumerator: 0x{ex.HResult:X8}");
            return null;
        }
    }

    private static string? DefaultIdFrom(
        IMMDeviceEnumeratorFull enumerator, CoreAudio.DataFlow flow, CoreAudio.Role role)
    {
        // E_NOTFOUND when the machine has no device of that kind at all — a laptop
        // with the microphone disabled in firmware, say. Not an error.
        if (enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != CoreAudio.SOk || device is null)
            return null;

        try
        {
            return device.GetId(out var id) == CoreAudio.SOk ? id : null;
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    /// <summary>
    /// The device's friendly name — "Speakers (Realtek(R) Audio)". Falls back to
    /// the tail of the id, because a nameless row in the priority list is useless.
    /// </summary>
    private static string NameOf(CoreAudio.IMMDevice device, string id)
    {
        try
        {
            if (device.OpenPropertyStore(0 /* STGM_READ */, out var raw) != CoreAudio.SOk || raw == IntPtr.Zero)
                return Brief(id);

            var store = (IPropertyStore)Marshal.GetObjectForIUnknown(raw);
            Marshal.Release(raw);

            try
            {
                var key = PkeyDeviceFriendlyName;
                if (store.GetValue(ref key, out var value) != CoreAudio.SOk) return Brief(id);

                try
                {
                    // VT_LPWSTR. Anything else is a driver doing something strange and
                    // is not worth decoding.
                    if (value.Type == 31 && value.Pointer != IntPtr.Zero)
                    {
                        var text = Marshal.PtrToStringUni(value.Pointer);
                        if (!string.IsNullOrWhiteSpace(text)) return text;
                    }
                }
                finally
                {
                    PropVariantClear(ref value);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }
        catch (COMException)
        {
            // Fall through to the id.
        }
        catch (InvalidCastException)
        {
            // Likewise.
        }

        return Brief(id);
    }

    /// <summary>Enough of an endpoint id to tell two apart in a log line or a label.</summary>
    public static string Brief(string id)
    {
        if (string.IsNullOrEmpty(id)) return "(no id)";

        var tail = id.Length <= 12 ? id : id[^12..];
        return string.Create(CultureInfo.InvariantCulture, $"…{tail}");
    }

    // ---- the interfaces this file needs and CoreAudio.cs does not --------

    private static readonly Guid PolicyConfigClsid = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

    /// <summary>PKEY_Device_FriendlyName.</summary>
    private static readonly PropertyKey PkeyDeviceFriendlyName =
        new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PropertyKey(Guid formatId, int propertyId)
    {
        internal Guid FormatId = formatId;
        internal int PropertyId = propertyId;
    }

    /// <summary>
    /// Only the first union member is declared, and only as a pointer. Everything
    /// read here is a VT_LPWSTR; <see cref="PropVariantClear"/> frees whatever it
    /// actually was, so a type this does not understand leaks nothing.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        internal ushort Type;
        internal ushort Reserved1;
        internal ushort Reserved2;
        internal ushort Reserved3;
        internal IntPtr Pointer;
        internal IntPtr Pointer2;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out int count);

        [PreserveSig]
        int GetAt(int index, out PropertyKey key);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant value);

        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant value);

        [PreserveSig]
        int Commit();
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out int count);

        [PreserveSig]
        int Item(int index, out CoreAudio.IMMDevice device);
    }

    /// <summary>
    /// The whole of IMMDeviceEnumerator. <see cref="CoreAudio.IMMDeviceEnumerator"/>
    /// stops after the first two methods because the mixer only needs those; the
    /// notification callbacks are slots five and six, so reaching them means
    /// declaring the slots in between. Same coclass, same iid — a second view of
    /// one object, not a second object.
    /// </summary>
    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumeratorFull
    {
        [PreserveSig]
        int EnumAudioEndpoints(CoreAudio.DataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(CoreAudio.DataFlow dataFlow, CoreAudio.Role role, out CoreAudio.IMMDevice device);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out CoreAudio.IMMDevice device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IMMNotificationClient client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    /// <summary>
    /// What Windows calls when devices come and go.
    ///
    /// Every method runs on a thread belonging to the audio engine, not ours, and
    /// the engine is waiting while they do. Nothing in an implementation may
    /// block, open a window or take a lock anything slow also takes.
    /// </summary>
    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        [PreserveSig]
        int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int newState);

        [PreserveSig]
        int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);

        [PreserveSig]
        int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);

        [PreserveSig]
        int OnDefaultDeviceChanged(
            CoreAudio.DataFlow flow, CoreAudio.Role role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);

        [PreserveSig]
        int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
    }

    [ComImport]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        // Eleven methods before the one that matters. None is used; all must be
        // here, in order, or SetDefaultEndpoint dispatches to the wrong slot —
        // which on this interface means calling SetDeviceFormat with a device id
        // where a format pointer should be.
        [PreserveSig]
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr format);

        [PreserveSig]
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, out IntPtr format);

        [PreserveSig]
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);

        [PreserveSig]
        int SetDeviceFormat(
            [MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);

        [PreserveSig]
        int GetProcessingPeriod(
            [MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, out long defaultPeriod, out long minimumPeriod);

        [PreserveSig]
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, ref long period);

        [PreserveSig]
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr mode);

        [PreserveSig]
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);

        [PreserveSig]
        int GetPropertyValue(
            [MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, out PropVariant value);

        [PreserveSig]
        int SetPropertyValue(
            [MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, ref PropVariant value);

        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, CoreAudio.Role role);

        [PreserveSig]
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }

    /// <summary>
    /// The Vista-era shape, which has two fewer methods in front. Tried only if
    /// the modern one is not offered.
    /// </summary>
    [ComImport]
    [Guid("568B9108-44BF-40B4-9006-86AFE5B5A620")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfigVista
    {
        [PreserveSig]
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr format);

        [PreserveSig]
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, out IntPtr format);

        [PreserveSig]
        int SetDeviceFormat(
            [MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);

        [PreserveSig]
        int GetProcessingPeriod(
            [MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, out long defaultPeriod, out long minimumPeriod);

        [PreserveSig]
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, ref long period);

        [PreserveSig]
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr mode);

        [PreserveSig]
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);

        [PreserveSig]
        int GetPropertyValue(
            [MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, out PropVariant value);

        [PreserveSig]
        int SetPropertyValue(
            [MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, ref PropVariant value);

        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, CoreAudio.Role role);

        [PreserveSig]
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }
}
