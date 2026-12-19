// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using System.Text;

namespace Islet.Modules.Convert;

/// <summary>One codec, exactly as the Windows Imaging Component describes it.</summary>
/// <param name="ContainerFormat">
/// The GUID WPF wants back when you ask it for an encoder. Carrying the GUID rather
/// than a name is what lets a codec Islet has never heard of still work.
/// </param>
internal sealed record WicCodec(
    Guid ContainerFormat,
    string FriendlyName,
    IReadOnlyList<string> Extensions,
    bool Lossless);

/// <summary>
/// Asks WIC which image codecs this machine actually has.
///
/// The alternative — a hard-coded list of formats — is wrong on every Windows box
/// that differs from the developer's. HEIC only decodes once the free HEIF Image
/// Extensions are installed from the Store, WEBP the same, and a camera maker's RAW
/// plug-in can add formats nobody anticipated. So the format list in the UI is built
/// from this, and the user is never offered a conversion that cannot work.
///
/// WIC has no managed API for this, hence the COM interop below. It is read-only:
/// enumerate, read names and GUIDs, release.
/// </summary>
internal static partial class WicComponents
{
    private const uint ComponentTypeDecoder = 0x1;
    private const uint ComponentTypeEncoder = 0x2;

    /// <summary>CLSID_WICImagingFactory.</summary>
    private static readonly Guid FactoryClsid = new("cacaf262-9370-4615-a13b-9f5539da4c0a");

    /// <summary>IID_IWICImagingFactory.</summary>
    private static readonly Guid FactoryIid = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");

    private const uint ClsctxInprocServer = 0x1;

    public static IReadOnlyList<WicCodec> Decoders() => Enumerate(ComponentTypeDecoder);

    public static IReadOnlyList<WicCodec> Encoders() => Enumerate(ComponentTypeEncoder);

    private static List<WicCodec> Enumerate(uint componentType)
    {
        var found = new List<WicCodec>();
        IntPtr factoryPtr = IntPtr.Zero;
        object? factoryObject = null;

        try
        {
            var clsid = FactoryClsid;
            var iid = FactoryIid;
            var hr = CoCreateInstance(in clsid, IntPtr.Zero, ClsctxInprocServer, in iid, out factoryPtr);
            if (hr < 0 || factoryPtr == IntPtr.Zero)
            {
                Core.Log.Write($"convert: WIC factory unavailable (0x{hr:X8})");
                return found;
            }

            factoryObject = Marshal.GetObjectForIUnknown(factoryPtr);
            var factory = (IWICImagingFactory)factoryObject;

            // Option 0 is "everything installed and signed", which is the honest
            // answer to "what can this machine do" — it includes Store extensions
            // and excludes codecs the user has disabled.
            factory.CreateComponentEnumerator(componentType, 0, out var enumerator);

            var slot = new IntPtr[1];
            while (enumerator.Next(1, slot, out var fetched) == 0 && fetched == 1)
            {
                try
                {
                    var info = Marshal.GetObjectForIUnknown(slot[0]);
                    try
                    {
                        if (info is IWICBitmapCodecInfo codec)
                        {
                            found.Add(Describe(codec));
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(info);
                    }
                }
                catch (Exception ex)
                {
                    // One broken third-party codec must not hide every working one.
                    Core.Log.Write($"convert: skipped a WIC component ({ex.GetType().Name})");
                }
                finally
                {
                    Marshal.Release(slot[0]);
                }
            }

            Marshal.ReleaseComObject(enumerator);
        }
        catch (Exception ex)
        {
            Core.Log.Write($"convert: WIC enumeration failed: {ex.Message}");
        }
        finally
        {
            if (factoryObject is not null) Marshal.ReleaseComObject(factoryObject);
            if (factoryPtr != IntPtr.Zero) Marshal.Release(factoryPtr);
        }

        return found;
    }

    private static WicCodec Describe(IWICBitmapCodecInfo codec)
    {
        codec.GetContainerFormat(out var container);

        var lossless = false;
        try
        {
            codec.DoesSupportLossless(out lossless);
        }
        catch (COMException)
        {
            // Older codecs do not answer this. Treating silence as "lossy" only
            // means the quality slider is offered where it does nothing.
        }

        var extensions = ReadString(codec.GetFileExtensions)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.StartsWith('.') ? e.ToUpperInvariant() : "." + e.ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new WicCodec(container, ReadString(codec.GetFriendlyName), extensions, lossless);
    }

    /// <summary>
    /// WIC's string getters follow the usual two-call COM shape: ask with a zero-length
    /// buffer to learn the size, then ask again with a buffer that fits.
    /// </summary>
    private static string ReadString(WicStringGetter get)
    {
        get(0, null, out var needed);
        if (needed == 0) return string.Empty;

        var buffer = new StringBuilder((int)needed);
        get(needed, buffer, out _);
        return buffer.ToString();
    }

    private delegate void WicStringGetter(uint capacity, StringBuilder? buffer, out uint actual);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid clsid, IntPtr outer, uint context, in Guid iid, out IntPtr instance);

    // The two interfaces below declare every vtable slot up to the one Islet calls,
    // because COM dispatches by position. The unused slots take no arguments on
    // purpose: they are never invoked, and a wrong signature only matters at a call.

    [ComImport]
    [Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICImagingFactory
    {
        void Slot01();
        void Slot02();
        void Slot03();
        void Slot04();
        void Slot05();
        void Slot06();
        void Slot07();
        void Slot08();
        void Slot09();
        void Slot10();
        void Slot11();
        void Slot12();
        void Slot13();
        void Slot14();
        void Slot15();
        void Slot16();
        void Slot17();
        void Slot18();
        void Slot19();
        void Slot20();

        void CreateComponentEnumerator(uint componentTypes, uint options, out IEnumUnknown enumerator);
    }

    [ComImport]
    [Guid("00000100-0000-0000-c000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumUnknown
    {
        [PreserveSig]
        int Next(
            uint count,
            [Out][MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] items,
            out uint fetched);

        [PreserveSig]
        int Skip(uint count);

        void Reset();

        void Clone(out IEnumUnknown copy);
    }

    [ComImport]
    [Guid("e87a44c4-b76e-4c47-8b09-298eb12a2714")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapCodecInfo
    {
        // IWICComponentInfo
        void GetComponentType(out uint type);
        void GetCLSID(out Guid clsid);
        void GetSigningStatus(out uint status);
        void GetAuthor(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void GetVendorGUID(out Guid vendor);
        void GetVersion(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void GetSpecVersion(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void GetFriendlyName(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);

        // IWICBitmapCodecInfo
        void GetContainerFormat(out Guid container);
        void GetPixelFormats(uint count, [Out][MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] Guid[]? formats, out uint actual);
        void GetColorManagementVersion(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void GetDeviceManufacturer(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void GetDeviceModels(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void GetMimeTypes(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void GetFileExtensions(uint capacity, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder? buffer, out uint actual);
        void DoesSupportAnimation([MarshalAs(UnmanagedType.Bool)] out bool supported);
        void DoesSupportChromakey([MarshalAs(UnmanagedType.Bool)] out bool supported);
        void DoesSupportLossless([MarshalAs(UnmanagedType.Bool)] out bool supported);
        void DoesSupportMultiframe([MarshalAs(UnmanagedType.Bool)] out bool supported);
    }
}
