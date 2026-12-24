// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Modules.Layouts;

/// <summary>
/// The id Windows groups a window under on the task bar, and what that id is called.
///
/// Asked of the window first, because one program can own windows with several ids: an
/// installed web app is the browser's, and every older Store app's window belongs to the
/// same host program. Neither can be told apart by its path.
/// </summary>
internal static class AppIdentity
{
    private static readonly PropertyKey UserModelId =
        new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    private static readonly Guid PropertyStoreId = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid ShellItemId = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    internal static string OfWindow(IntPtr hwnd)
    {
        IPropertyStore? store = null;

        try
        {
            var wanted = PropertyStoreId;
            if (SHGetPropertyStoreForWindow(hwnd, ref wanted, out store) != 0 || store is null) return string.Empty;

            var key = UserModelId;
            if (store.GetValue(ref key, out var value) != 0) return string.Empty;

            try
            {
                const ushort VtLpwstr = 31;
                return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) ?? string.Empty : string.Empty;
            }
            finally
            {
                _ = PropVariantClear(ref value);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return string.Empty;
        }
        finally
        {
            if (store is not null) Marshal.ReleaseComObject(store);
        }
    }

    /// <summary>The id a packaged program was started with, or empty for any other sort.</summary>
    internal static string OfProcess(IntPtr process)
    {
        var buffer = new char[256];
        var length = (uint)buffer.Length;

        // The length comes back with the terminating null counted.
        return NativeMethods.GetApplicationUserModelId(process, ref length, buffer) == 0 && length > 1
            ? new string(buffer, 0, (int)length - 1)
            : string.Empty;
    }

    /// <summary>What the Start menu calls an app, or empty.</summary>
    internal static string DisplayName(string appId)
    {
        IShellItem? item = null;

        try
        {
            var wanted = ShellItemId;
            if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + appId, IntPtr.Zero, ref wanted, out item) != 0 ||
                item is null || item.GetDisplayName(0, out var text) != 0)
            {
                return string.Empty;
            }

            try
            {
                return Marshal.PtrToStringUni(text) ?? string.Empty;
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return string.Empty;
        }
        finally
        {
            if (item is not null) Marshal.ReleaseComObject(item);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    /// <summary>PROPVARIANT, as far as a string needs it, at its full size.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr Pointer;
        public IntPtr More;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid wanted, out IntPtr result);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid wanted, out IPropertyStore? store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr context, ref Guid wanted, out IShellItem? item);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}
