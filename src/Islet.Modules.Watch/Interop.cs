// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Watch;

/// <summary>
/// The Win32 and COM surface this module needs, and nothing else.
///
/// Two decisions worth stating, because both look like the wrong one until you know
/// why.
///
/// First, there are no <c>[ComImport]</c> interfaces here. Direct3D is reached by
/// reading the object's virtual table with <see cref="Marshal.ReadIntPtr(IntPtr)"/>
/// and binding one delegate per method. The alternative — declaring
/// <c>ID3D11DeviceContext</c> as a COM interface — means writing forty-five stub
/// methods in exactly the right order so that the three that are actually called
/// land on the right slots, with no compiler check of any kind and a memory-corrupting
/// crash if one is miscounted. Here the slot number is a named constant beside the
/// method it belongs to, and it can be checked against d3d11.h by eye. It also keeps
/// the module clear of the built-in COM interop layer, which is the layer that gets
/// trimmed away on publish.
///
/// Second, the window list is walked with GetTopWindow and GetWindow rather than
/// EnumWindows. A callback means a managed delegate held across a native call; a
/// walk means a loop. The walk also comes back in z-order, which is the order a
/// person expects their windows listed in.
/// </summary>
internal static partial class Interop
{
    // ---- windows ----

    internal const int GwHwndNext = 2;
    internal const int GwlStyle = -16;
    internal const int GwlExStyle = -20;
    internal const int WsVisible = 0x10000000;
    internal const int WsChild = 0x40000000;
    internal const int WsExToolWindow = 0x00000080;
    internal const int WsExNoRedirectionBitmap = 0x00200000;
    internal const int DwmwaCloaked = 14;
    internal const uint ProcessQueryLimitedInformation = 0x1000;

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetTopWindow(IntPtr parent);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetWindow(IntPtr window, uint command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GetWindowText(IntPtr window, [Out] char[] text, int count);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    internal static partial int GetWindowTextLength(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    internal static partial int GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [LibraryImport("kernel32.dll")]
    internal static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref int size);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentProcessId();

    // ---- Direct3D 11 ----

    internal const uint D3D11SdkVersion = 7;
    internal const uint DriverTypeHardware = 1;
    internal const uint DriverTypeWarp = 5;
    internal const uint CreateDeviceBgraSupport = 0x20;
    internal const uint UsageStaging = 3;
    internal const uint CpuAccessRead = 0x20000;
    internal const uint MapRead = 1;
    internal const uint FormatB8G8R8A8Unorm = 87;

    [LibraryImport("d3d11.dll")]
    internal static partial int D3D11CreateDevice(
        IntPtr adapter,
        uint driverType,
        IntPtr software,
        uint flags,
        IntPtr featureLevels,
        uint featureLevelCount,
        uint sdkVersion,
        out IntPtr device,
        out uint featureLevel,
        out IntPtr immediateContext);

    [LibraryImport("d3d11.dll")]
    internal static partial int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Texture2DDesc
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CpuAccessFlags;
        public uint MiscFlags;
    }

    /// <summary>d3d11.h's D3D11_BOX. The field order is left, top, front, right, bottom, back.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Box
    {
        public uint Left;
        public uint Top;
        public uint Front;
        public uint Right;
        public uint Bottom;
        public uint Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MappedSubresource
    {
        public IntPtr Data;
        public uint RowPitch;
        public uint DepthPitch;
    }

    // ---- interface identifiers ----

    internal static readonly Guid IidDxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    internal static readonly Guid IidD3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    internal static readonly Guid IidDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    internal static readonly Guid IidCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    internal static readonly Guid IidGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    internal static readonly Guid IidCaptureSession3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");

    // ---- virtual table slots ----
    //
    // Every COM virtual table begins with IUnknown: QueryInterface, AddRef, Release.
    // So the first method an interface declares itself is always slot 3, and an
    // interface deriving from IInspectable adds GetIids, GetRuntimeClassName and
    // GetTrustLevel before its own, putting its first method at slot 6.

    /// <summary>IGraphicsCaptureItemInterop::CreateForWindow — its first method.</summary>
    internal const int SlotCreateForWindow = 3;

    /// <summary>IDirect3DDxgiInterfaceAccess::GetInterface — its first method.</summary>
    internal const int SlotGetInterface = 3;

    /// <summary>ID3D11Device::CreateTexture2D, after CreateBuffer and CreateTexture1D.</summary>
    internal const int SlotCreateTexture2D = 5;

    /// <summary>
    /// ID3D11DeviceContext::Map. The vtable runs IUnknown (3), then ID3D11DeviceChild's
    /// four, then the context's own: VSSetConstantBuffers, PSSetShaderResources,
    /// PSSetShader, PSSetSamplers, VSSetShader, DrawIndexed, Draw, Map.
    /// </summary>
    internal const int SlotMap = 14;

    /// <summary>ID3D11DeviceContext::Unmap, immediately after Map.</summary>
    internal const int SlotUnmap = 15;

    /// <summary>
    /// ID3D11DeviceContext::CopySubresourceRegion, the fortieth of the context's own
    /// methods and therefore 3 + 4 + 40 - 1.
    /// </summary>
    internal const int SlotCopySubresourceRegion = 46;

    /// <summary>IGraphicsCaptureSession3::put_IsBorderRequired, after the getter, after IInspectable.</summary>
    internal const int SlotPutIsBorderRequired = 7;

    // ---- the calls themselves ----

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int CreateForWindowFn(IntPtr self, IntPtr window, in Guid iid, out IntPtr item);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int GetInterfaceFn(IntPtr self, in Guid iid, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int CreateTexture2DFn(IntPtr self, in Texture2DDesc desc, IntPtr initialData, out IntPtr texture);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int MapFn(IntPtr self, IntPtr resource, uint subresource, uint mapType, uint flags, out MappedSubresource mapped);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate void UnmapFn(IntPtr self, IntPtr resource, uint subresource);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate void CopySubresourceRegionFn(
        IntPtr self, IntPtr destination, uint destinationSubresource, uint x, uint y, uint z,
        IntPtr source, uint sourceSubresource, in Box box);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int PutBoolFn(IntPtr self, byte value);

    /// <summary>
    /// Binds one method of a COM object's virtual table to a delegate. Bind once and
    /// keep it: this allocates, and a watch running at four frames a second for a
    /// working day would otherwise allocate a hundred thousand delegates.
    /// </summary>
    internal static T Bind<T>(IntPtr comObject, int slot) where T : Delegate
    {
        var table = Marshal.ReadIntPtr(comObject);
        var method = Marshal.ReadIntPtr(table, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(method);
    }

    /// <summary>
    /// QueryInterface, by hand, so a pointer can be asked for another interface
    /// without a managed wrapper ever existing for it.
    /// </summary>
    internal static IntPtr QueryInterface(IntPtr comObject, in Guid iid)
    {
        var hr = Marshal.QueryInterface(comObject, in iid, out var result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    /// <summary>Releases a pointer and nulls the field, in the one order that is safe to repeat.</summary>
    internal static void Release(ref IntPtr comObject)
    {
        var pointer = comObject;
        comObject = IntPtr.Zero;
        if (pointer != IntPtr.Zero) Marshal.Release(pointer);
    }
}
