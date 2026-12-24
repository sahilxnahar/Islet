// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Capture.Recording;

/// <summary>
/// The part of Media Foundation that is used, by hand. There is no projection of it in .NET
/// and a package for it would be larger than the module.
///
/// The methods of an interface are found by counting, so every one before the last that is
/// used has to be here. The ones nobody calls are called Unused.
/// </summary>
internal static partial class MediaFoundation
{
    internal const uint Version = 0x00020070;
    internal const uint Lite = 1;

    /// <summary>All the pictures in the pool are with the encoder.</summary>
    internal const int NoSampleFree = unchecked((int)0xC00D4A3E);

    internal const uint FirstVideoStream = 0xFFFFFFFC;
    internal const uint AnyStream = 0xFFFFFFFE;
    internal const uint AllStreams = 0xFFFFFFFE;
    internal const uint MediaSource = 0xFFFFFFFF;
    internal const uint ReadFailed = 1;
    internal const uint EndOfStream = 2;

    // ---- attributes ----

    internal static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    internal static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    internal static readonly Guid AverageBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    internal static readonly Guid InterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    internal static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    internal static readonly Guid FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    internal static readonly Guid PixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    internal static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    internal static readonly Guid SamplesIndependent = new("c9173739-5e56-461c-b713-46fb995cb95f");
    internal static readonly Guid Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    internal static readonly Guid KeyFrameSpacing = new("c16eb52b-73a1-476f-8d62-839d6a020652");
    internal static readonly Guid YuvMatrix = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    internal static readonly Guid Primaries = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
    internal static readonly Guid Transfer = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
    internal static readonly Guid NominalRange = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    internal static readonly Guid Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    internal static readonly Guid SamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    internal static readonly Guid AverageBytes = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    internal static readonly Guid BlockAlignment = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    internal static readonly Guid BitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

    internal static readonly Guid D3DManager = new("ec822da2-e1e9-4b29-a0d8-563c719f5269");
    internal static readonly Guid DisableThrottling = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
    internal static readonly Guid HardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0");
    internal static readonly Guid ContainerType = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");
    internal static readonly Guid FragmentedMp4 = new("9ba876f1-419f-4b77-a1e0-35959d9d4004");
    internal static readonly Guid OrdinaryMp4 = new("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
    internal static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    internal static readonly Guid AdvancedVideoProcessing = new("0f81da2c-b537-4672-a8b2-a681b17307a3");
    internal static readonly Guid PicturesPerGroup = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    internal static readonly Guid CleanPoint = new("9cdf01d8-a0f0-43ba-b077-eaa06cbd728a");
    internal static readonly Guid Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

    // ---- formats ----

    internal static readonly Guid Video = new("73646976-0000-0010-8000-00AA00389B71");
    internal static readonly Guid Audio = new("73647561-0000-0010-8000-00AA00389B71");
    internal static readonly Guid H264 = new("34363248-0000-0010-8000-00AA00389B71");
    internal static readonly Guid Rgb32 = new("00000016-0000-0010-8000-00AA00389B71");
    internal static readonly Guid Grey12 = new("3231564e-0000-0010-8000-00AA00389B71");
    internal static readonly Guid Argb32 = new("00000015-0000-0010-8000-00AA00389B71");
    internal static readonly Guid Pcm = new("00000001-0000-0010-8000-00AA00389B71");
    internal static readonly Guid Aac = new("00001610-0000-0010-8000-00AA00389B71");

    internal static readonly Guid IidTexture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    internal static readonly Guid IidAllocatorEx = new("545b3a48-3283-4f62-866f-a62d8f598f9f");

    // ---- functions ----

    [LibraryImport("mfplat.dll")]
    internal static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFShutdown();

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateAttributes(out IAttributes attributes, uint size);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateMediaType(out IAttributes type);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateSample(out ISample sample);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateMemoryBuffer(uint size, out IMediaBuffer buffer);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateDXGIDeviceManager(out uint token, out IDeviceManager manager);

    [DllImport("mfplat.dll")]
    internal static extern int MFCreateVideoSampleAllocatorEx(in Guid iid, out ISampleAllocator allocator);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    internal static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IAttributes attributes, out ISinkWriter writer);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    internal static extern int MFCreateSourceReaderFromURL(string url, IAttributes attributes, out ISourceReader reader);

    // ---- interfaces ----

    [ComImport]
    [Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAttributes
    {
        void Unused01();
        void Unused02();
        void Unused03();
        void Unused04();
        void GetUInt32(in Guid key, out uint value);
        void GetUInt64(in Guid key, out ulong value);
        void Unused07();
        void GetGuid(in Guid key, out Guid value);
        void Unused09();
        void Unused10();
        void Unused11();
        void Unused12();
        void Unused13();
        void Unused14();
        void Unused15();
        void Unused16();
        void Unused17();
        void Unused18();
        void SetUInt32(in Guid key, uint value);
        void SetUInt64(in Guid key, ulong value);
        void Unused21();
        void SetGuid(in Guid key, in Guid value);
        void Unused23();
        void Unused24();
        void SetUnknown(in Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
    }

    [ComImport]
    [Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISample
    {
        void Unused01();
        void Unused02();
        void Unused03();
        void Unused04();
        void Unused05();
        void Unused06();
        void Unused07();
        void Unused08();
        void Unused09();
        void Unused10();
        void Unused11();
        void Unused12();
        void Unused13();
        void Unused14();
        void Unused15();
        void Unused16();
        void Unused17();
        void Unused18();
        void SetUInt32(in Guid key, uint value);
        void Unused20();
        void Unused21();
        void Unused22();
        void Unused23();
        void Unused24();
        void Unused25();
        void Unused26();
        void Unused27();
        void Unused28();
        void Unused29();
        void Unused30();
        void Unused31();
        void Unused32();
        void GetSampleTime(out long time);
        void SetSampleTime(long time);
        void GetSampleDuration(out long duration);
        void SetSampleDuration(long duration);
        void Unused37();
        void GetBufferByIndex(uint index, out IMediaBuffer buffer);
        void ConvertToContiguousBuffer(out IMediaBuffer buffer);
        void AddBuffer(IMediaBuffer buffer);
    }

    [ComImport]
    [Guid("045FA593-8799-42b8-BC8D-8968C6453507")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMediaBuffer
    {
        void Lock(out IntPtr data, out uint most, out uint length);
        void Unlock();
        void GetCurrentLength(out uint length);
        void SetCurrentLength(uint length);
        void GetMaxLength(out uint length);
    }

    /// <summary>A buffer that is a texture.</summary>
    [ComImport]
    [Guid("e7174cfa-1c9e-48b1-8866-626226bfc258")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDxgiBuffer
    {
        void GetResource(in Guid iid, out IntPtr resource);
        void GetSubresourceIndex(out uint index);
    }

    [ComImport]
    [Guid("eb533d5d-2db6-40f8-97a9-494692014f07")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDeviceManager
    {
        void Unused01();
        void Unused02();
        void Unused03();
        void Unused04();
        void ResetDevice(IntPtr device, uint token);
    }

    /// <summary>A pool of pictures. One goes back when the encoder has finished with it.</summary>
    [ComImport]
    [Guid("545b3a48-3283-4f62-866f-a62d8f598f9f")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISampleAllocator
    {
        void SetDirectXManager([MarshalAs(UnmanagedType.IUnknown)] object manager);
        void UninitializeSampleAllocator();
        void Unused03();

        [PreserveSig]
        int AllocateSample(out ISample sample);

        void InitializeSampleAllocatorEx(uint first, uint most, IAttributes? attributes, [MarshalAs(UnmanagedType.IUnknown)] object type);
    }

    [ComImport]
    [Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISinkWriter
    {
        [PreserveSig]
        int AddStream([MarshalAs(UnmanagedType.IUnknown)] object type, out uint stream);

        [PreserveSig]
        int SetInputMediaType(uint stream, [MarshalAs(UnmanagedType.IUnknown)] object type, IAttributes? encoding);

        [PreserveSig]
        int BeginWriting();

        [PreserveSig]
        int WriteSample(uint stream, ISample sample);

        void SendStreamTick(uint stream, long time);
        void PlaceMarker(uint stream, IntPtr context);
        void NotifyEndOfSegment(uint stream);
        void Flush(uint stream);

        [PreserveSig]
        int DoFinalize();

        void Unused10();

        [PreserveSig]
        int GetStatistics(uint stream, ref WriterStatistics statistics);
    }

    [ComImport]
    [Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISourceReader
    {
        void Unused01();
        void SetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        void GetNativeMediaType(uint stream, uint index, out IAttributes type);
        void GetCurrentMediaType(uint stream, out IAttributes type);

        [PreserveSig]
        int SetCurrentMediaType(uint stream, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] object type);

        void SetCurrentPosition(in Guid format, in PropVariant position);

        [PreserveSig]
        int ReadSample(uint stream, uint control, out uint actual, out uint flags, out long time, out ISample? sample);

        void Unused08();
        void Unused09();
        void GetPresentationAttribute(uint stream, in Guid key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WriterStatistics
    {
        internal uint Size;
        internal long LastReceived, LastEncoded, LastProcessed, LastTick, LastRequest;
        internal ulong Received, Encoded, Processed, Ticks;
        internal uint BytesQueued;
        internal ulong BytesProcessed;
        internal uint Requests, RateReceived, RateEncoded, RateProcessed;
    }

    /// <summary>Only ever a whole number here.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        internal ushort Type;
        internal ushort Reserved1;
        internal ushort Reserved2;
        internal ushort Reserved3;
        internal long Number;
        internal IntPtr More;

        internal static PropVariant Of(long number) => new() { Type = 20, Number = number };
    }

    // ---- small things ----

    internal static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    /// <summary>Two numbers in one, as sizes and rates are kept.</summary>
    internal static ulong Pair(int first, int second) => ((ulong)(uint)first << 32) | (uint)second;

    /// <summary>
    /// Now, and not when the collector gets to it: a picture that is not given back is one the
    /// pool has lost.
    /// </summary>
    internal static void Release(object? thing)
    {
        if (thing is not null && Marshal.IsComObject(thing)) Marshal.ReleaseComObject(thing);
    }
}
