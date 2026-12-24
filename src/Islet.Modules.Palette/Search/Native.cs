// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Palette.Search;

/// <summary>The few parts of the Windows shell and of Windows Search that the search uses.</summary>
internal static partial class Native
{
    /// <summary>The Start menu's own list: installed programs and Store apps together.</summary>
    public static readonly Guid AppsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58");

    public static readonly Guid EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");

    /// <summary>System.Link.TargetParsingPath: what a shortcut starts.</summary>
    public static readonly PropertyKey LinkTarget = new(new Guid("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), 2);

    /// <summary>System.AppUserModel.HostEnvironment: 2 for a desktop program that came as a package.</summary>
    public static readonly PropertyKey HostEnvironment = new(new Guid("9f4c2855-9f79-4b39-a8d0-e1d42de1d5f3"), 14);

    public const uint PackagedDesktop = 2;

    public const uint ParentRelativeParsing = 0x80018001, NormalDisplay = 0;

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct PropertyKey(Guid set, uint id)
    {
        public readonly Guid Set = set;
        public readonly uint Id = id;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Size
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short Bits;
        public int Compression;
        public int ImageSize;
        public int XPerMetre;
        public int YPerMetre;
        public int Used;
        public int Important;
    }

    // ---- shell items ----
    //
    // Methods that are not called are declared all the same, as Unused1 and on, because
    // COM finds a method by its place in the table and not by its name.

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem2
    {
        [PreserveSig]
        int BindToHandler(IntPtr context, in Guid handler, in Guid wanted, [MarshalAs(UnmanagedType.Interface)] out object? found);

        void Unused1();

        [PreserveSig]
        int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string? name);

        void Unused2();
        void Unused3();
        void Unused4();
        void Unused5();
        void Unused6();
        void Unused7();
        void Unused8();
        void Unused9();
        void Unused10();
        void Unused11();
        void Unused12();

        [PreserveSig]
        int GetString(in PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);

        [PreserveSig]
        int GetUInt32(in PropertyKey key, out uint value);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEnumShellItems
    {
        [PreserveSig]
        int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IShellItem2? item, out uint fetched);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(Size size, int flags, out IntPtr bitmap);
    }

    // ---- what Windows Search covers ----

    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF69"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISearchManager
    {
        void Unused1();
        void Unused2();
        void Unused3();
        void Unused4();
        void Unused5();
        void Unused6();
        void Unused7();

        [PreserveSig]
        int GetCatalog([MarshalAs(UnmanagedType.LPWStr)] string name, out ISearchCatalogManager? catalog);
    }

    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF50"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISearchCatalogManager
    {
        void Unused1();
        void Unused2();
        void Unused3();

        [PreserveSig]
        int GetCatalogStatus(out int status, out int whyPaused);

        void Unused4();
        void Unused5();
        void Unused6();
        void Unused7();
        void Unused8();
        void Unused9();
        void Unused10();
        void Unused11();
        void Unused12();
        void Unused13();
        void Unused14();
        void Unused15();
        void Unused16();
        void Unused17();
        void Unused18();
        void Unused19();
        void Unused20();
        void Unused21();
        void Unused22();
        void Unused23();
        void Unused24();

        [PreserveSig]
        int GetCrawlScopeManager(out ISearchCrawlScopeManager? scopes);
    }

    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF55"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISearchCrawlScopeManager
    {
        void Unused1();
        void Unused2();
        void Unused3();
        void Unused4();
        void Unused5();
        void Unused6();
        void Unused7();
        void Unused8();
        void Unused9();
        void Unused10();

        [PreserveSig]
        int IncludedInCrawlScope([MarshalAs(UnmanagedType.LPWStr)] string url, out int included);
    }

    public static readonly Guid SearchManager = new("7D096C5F-AC08-4F1F-BEB7-5C22C517CE39");

    // DllImport for these three: the source generator does not marshal ComImport interfaces.

    [DllImport("shell32.dll")]
    public static extern int SHGetKnownFolderItem(in Guid folder, uint flags, IntPtr token, in Guid wanted, out IShellItem2? item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHCreateItemFromParsingName(string name, IntPtr context, in Guid wanted, out IShellItem2? item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr list, uint asked, out uint given);

    [LibraryImport("shell32.dll")]
    public static partial int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);

    [LibraryImport("ole32.dll")]
    public static partial void CoTaskMemFree(IntPtr memory);

    /// <summary>Windows' own list of the kinds of file that can do harm by being opened.</summary>
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AssocIsDangerous(string extension);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetDC(IntPtr window);

    [LibraryImport("user32.dll")]
    public static partial int ReleaseDC(IntPtr window, IntPtr context);

    [LibraryImport("gdi32.dll")]
    public static partial int GetDIBits(IntPtr context, IntPtr bitmap, uint first, uint lines, [Out] byte[] pixels, ref BitmapHeader header, uint usage);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(IntPtr thing);
}
