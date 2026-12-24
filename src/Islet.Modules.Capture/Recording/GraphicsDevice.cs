// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;
using Windows.Graphics.DirectX.Direct3D11;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// The Direct3D device a recording is made with, for as long as it lasts.
///
/// The graphics card's, where the Watch module prefers the software one. Watch copies a few
/// small pictures and has no use for a driver. This hands every frame to the encoder on the
/// card without it ever passing through the processor.
/// </summary>
internal sealed partial class GraphicsDevice : IDisposable
{
    private const uint Hardware = 1;
    private const uint Software = 5;
    private const uint BgraSupport = 0x20;
    private const uint VideoSupport = 0x800;
    private const uint Bgra = 87;

    private static readonly Guid IidDxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IidMultithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");

    private readonly CreateTextureFn _createTexture;
    private readonly CopyRegionFn _copyRegion;
    private readonly CopyResourceFn _copyResource;
    private readonly MapFn _map;
    private readonly UnmapFn _unmap;

    private IntPtr _device;
    private IntPtr _context;

    private GraphicsDevice(IntPtr device, IntPtr context, IDirect3DDevice winRt, bool isHardware)
    {
        _device = device;
        _context = context;
        WinRt = winRt;
        IsHardware = isHardware;

        // The first method of any COM interface is number 3, after the three they all have.
        _createTexture = Method<CreateTextureFn>(device, 5);
        _map = Method<MapFn>(context, 14);
        _unmap = Method<UnmapFn>(context, 15);
        _copyRegion = Method<CopyRegionFn>(context, 46);
        _copyResource = Method<CopyResourceFn>(context, 47);
    }

    /// <summary>The same device as the capture service wants to see it.</summary>
    internal IDirect3DDevice WinRt { get; }

    internal bool IsHardware { get; }

    internal IntPtr Pointer => _device;

    /// <summary>Null, with the reason in the log, when Windows will not make one at all.</summary>
    internal static GraphicsDevice? Create()
    {
        var made = TryCreate(Hardware, BgraSupport | VideoSupport) ?? TryCreate(Hardware, BgraSupport) ?? TryCreate(Software, BgraSupport);
        if (made is null) Log.Write("capture: no Direct3D device could be made, so nothing can be recorded");
        return made;
    }

    private static GraphicsDevice? TryCreate(uint driver, uint flags)
    {
        var result = D3D11CreateDevice(IntPtr.Zero, driver, IntPtr.Zero, flags, IntPtr.Zero, 0, 7, out var device, out _, out var context);
        if (result < 0) return null;

        IntPtr dxgi = IntPtr.Zero, inspectable = IntPtr.Zero;
        try
        {
            // The encoder uses the device from threads of its own.
            if (Marshal.QueryInterface(context, in IidMultithread, out var multithread) >= 0)
            {
                _ = Method<ProtectFn>(multithread, 5)(multithread, 1);
                Marshal.Release(multithread);
            }

            if (Marshal.QueryInterface(device, in IidDxgiDevice, out dxgi) < 0 ||
                CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable) < 0)
            {
                return null;
            }

            var made = new GraphicsDevice(device, context, WinRT.MarshalInspectable<IDirect3DDevice>.FromAbi(inspectable), driver == Hardware);
            device = context = IntPtr.Zero;
            return made;
        }
        finally
        {
            if (inspectable != IntPtr.Zero) Marshal.Release(inspectable);
            if (dxgi != IntPtr.Zero) Marshal.Release(dxgi);
            if (context != IntPtr.Zero) Marshal.Release(context);
            if (device != IntPtr.Zero) Marshal.Release(device);
        }
    }

    /// <summary>A black picture on the card.</summary>
    internal IntPtr CreateBlack(int width, int height)
    {
        var empty = Marshal.AllocHGlobal(width * height * 4);
        try
        {
            for (var at = 0; at < width * height; at++) Marshal.WriteInt32(empty, at * 4, unchecked((int)0xFF000000));

            var data = new InitialData { Data = empty, RowPitch = (uint)(width * 4) };
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                return Create(width, height, usage: 0, bind: 8, cpu: 0, handle.AddrOfPinnedObject());
            }
            finally
            {
                handle.Free();
            }
        }
        finally
        {
            Marshal.FreeHGlobal(empty);
        }
    }

    /// <summary>A picture the processor can read.</summary>
    internal IntPtr CreateReadable(int width, int height) => Create(width, height, usage: 3, bind: 0, cpu: 0x20000, IntPtr.Zero);

    private IntPtr Create(int width, int height, uint usage, uint bind, uint cpu, IntPtr initial)
    {
        var description = new TextureDescription
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = Bgra,
            SampleCount = 1, Usage = usage, BindFlags = bind, CpuAccess = cpu,
        };
        Marshal.ThrowExceptionForHR(_createTexture(_device, in description, initial, out var texture));
        return texture;
    }

    internal void CopyAll(IntPtr from, IntPtr to) => _copyResource(_context, to, from);

    /// <summary>Copies a rectangle to the top left corner of another picture.</summary>
    internal void Copy(IntPtr from, ScreenRect area, IntPtr to, uint toIndex)
    {
        var box = new Box { Left = (uint)area.Left, Top = (uint)area.Top, Right = (uint)area.Right, Bottom = (uint)area.Bottom, Back = 1 };
        _copyRegion(_context, to, toIndex, 0, 0, 0, from, 0, in box);
    }

    /// <summary>Hands over the rows of a readable picture, which are rarely next to each other.</summary>
    internal void Read(IntPtr readable, Action<IntPtr, int> rows)
    {
        Marshal.ThrowExceptionForHR(_map(_context, readable, 0, 1, 0, out var mapped));
        try
        {
            rows(mapped.Data, (int)mapped.RowPitch);
        }
        finally
        {
            _unmap(_context, readable, 0);
        }
    }

    public void Dispose()
    {
        if (_device == IntPtr.Zero) return;
        WinRt.Dispose();
        Marshal.Release(_context);
        Marshal.Release(_device);
        _device = _context = IntPtr.Zero;
    }

    internal static T Method<T>(IntPtr thing, int number) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(thing), number * IntPtr.Size));

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(
        IntPtr adapter, uint driver, IntPtr software, uint flags, IntPtr levels, uint levelCount, uint sdk,
        out IntPtr device, out uint level, out IntPtr context);

    [LibraryImport("d3d11.dll")]
    private static partial int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);

    private delegate int CreateTextureFn(IntPtr self, in TextureDescription description, IntPtr initial, out IntPtr texture);

    private delegate void CopyRegionFn(IntPtr self, IntPtr to, uint toIndex, uint x, uint y, uint z, IntPtr from, uint fromIndex, in Box box);

    private delegate void CopyResourceFn(IntPtr self, IntPtr to, IntPtr from);

    private delegate int MapFn(IntPtr self, IntPtr resource, uint index, uint kind, uint flags, out Mapped mapped);

    private delegate void UnmapFn(IntPtr self, IntPtr resource, uint index);

    private delegate int ProtectFn(IntPtr self, int on);

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDescription
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InitialData
    {
        public IntPtr Data;
        public uint RowPitch, SlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public uint Left, Top, Front, Right, Bottom, Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public IntPtr Data;
        public uint RowPitch, DepthPitch;
    }
}
