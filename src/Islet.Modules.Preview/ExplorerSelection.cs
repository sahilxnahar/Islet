// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Preview;

/// <param name="Path">The file or folder, or null when nothing is selected or it is not on a disk.</param>
/// <param name="Count">How many are selected.</param>
internal readonly record struct Selected(string? Path, int Count);

/// <summary>What is selected in a list of files. A seam: the checks have a list of their own.</summary>
internal interface ISelection
{
    Selected Read(FileList list);

    /// <summary>Selects the next file or the one before, as the arrow keys do, and says which it is now.</summary>
    Selected Move(FileList list, int by);
}

/// <summary>
/// Asks File Explorer itself, which is another program and can take its time. Never called on
/// the thread that draws, nor on the one that hears the keys.
/// </summary>
internal sealed class ExplorerSelection : ISelection
{
    private const uint FileSystemPath = 0x80058000;
    private const uint AllItems = 2;

    public Selected Read(FileList list) => With(list, Read);

    public Selected Move(FileList list, int by) => With(list, view =>
    {
        const uint Select = 1, DeselectOthers = 4, EnsureVisible = 8, Focused = 16;

        if (view.GetFocusedItem(out var at) == 0 && view.ItemCount(AllItems, out var count) == 0)
        {
            var to = at + by;
            if (to >= 0 && to < count) _ = view.SelectItem(to, Select | DeselectOthers | EnsureVisible | Focused);
        }

        return Read(view);
    });

    private static Selected Read(IFolderView2 view)
    {
        // S_FALSE and nothing, when nothing is selected.
        if (view.GetSelection(false, out var items) != 0 || items is null) return default;

        try
        {
            if (items.GetCount(out var count) != 0 || count == 0) return default;

            string? path = null;
            if (count > 1 && view.GetFocusedItem(out var at) == 0 && at >= 0 && view.GetItem(at, typeof(IShellItem).GUID, out var focused) == 0)
            {
                // The one the keyboard is on, if it is one of them. Only looked for among the
                // first hundred: somebody may have pressed Ctrl+A in a folder of thousands.
                var name = PathOf(focused);
                for (uint i = 0; name is not null && i < Math.Min(count, 100); i++)
                {
                    if (items.GetItemAt(i, out var one) != 0 || PathOf(one) != name) continue;
                    path = name;
                    break;
                }
            }

            if (path is null && items.GetItemAt(0, out var first) == 0) path = PathOf(first);
            return new Selected(path, (int)Math.Min(count, int.MaxValue));
        }
        finally
        {
            Marshal.ReleaseComObject(items);
        }
    }

    /// <summary>Null for things that are not files: Control Panel, a phone, what is inside a zip.</summary>
    private static string? PathOf(IShellItem item)
    {
        try
        {
            return item.GetDisplayName(FileSystemPath, out var name) == 0 && name.Length > 0 ? name : null;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static Selected With(FileList list, Func<IFolderView2, Selected> what)
    {
        IShellWindows? windows = null;
        try
        {
            windows = AllWindows();

            if (Where.IsDesktop(list.Top))
            {
                const int DesktopClass = 8, NeedDispatch = 1;
                object desktop = 0, none = null!;
                return windows.FindWindowSW(ref desktop, ref none, DesktopClass, out _, NeedDispatch, out var found) == 0 && found is not null
                    ? In(found, list, what) ?? default
                    : default;
            }

            // One for each tab of each window. Going by the list and not by the window is what
            // picks out the tab in front.
            if (windows.GetCount(out var count) != 0) return default;
            for (var i = 0; i < count; i++)
            {
                if (windows.Item(i, out var window) != 0 || window is null) continue;
                if (In(window, list, what) is { } selected) return selected;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException or UnauthorizedAccessException)
        {
            // The window was closed in between, or Explorer is starting again.
            Log.Write($"preview: File Explorer did not say what is selected ({ex.GetType().Name})");
        }
        finally
        {
            if (windows is not null) Marshal.ReleaseComObject(windows);
        }

        return default;
    }

    /// <summary>Null when this is another window.</summary>
    private static Selected? In(object window, FileList list, Func<IFolderView2, Selected> what)
    {
        object? browser = null;
        IShellView? view = null;
        try
        {
            var topLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            if (window is not IServiceProvider services || services.QueryService(topLevelBrowser, typeof(IShellBrowser).GUID, out browser) != 0) return null;
            if (browser is not IShellBrowser shell || shell.QueryActiveShellView(out view) != 0) return null;
            if (view.GetWindow(out var handle) != 0 || handle != list.View) return null;
            return view is IFolderView2 folder ? what(folder) : default(Selected);
        }
        finally
        {
            if (view is not null) Marshal.ReleaseComObject(view);
            if (browser is not null) Marshal.ReleaseComObject(browser);
            Marshal.ReleaseComObject(window);
        }
    }

    /// <summary>For the checks: whether the desktop's own list can be found. It does not look at what is in it.</summary>
    internal static bool FindsTheDesktop()
    {
        var windows = AllWindows();
        object desktop = 0, none = null!;
        if (windows.FindWindowSW(ref desktop, ref none, 8, out var handle, 1, out var found) != 0 || found is not IServiceProvider services) return false;
        return services.QueryService(new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), typeof(IShellBrowser).GUID, out var browser) == 0
            && browser is IShellBrowser shell && shell.QueryActiveShellView(out var view) == 0
            && view.GetWindow(out var list) == 0 && list != IntPtr.Zero && Where.IsDesktop(handle) && view is IFolderView2;
    }

    /// <summary>
    /// Made by its number and not with <c>new</c>. There is one for the whole process, and when
    /// another module has it already .NET hands out that one, which is not of a class of ours.
    /// </summary>
    private static IShellWindows AllWindows() =>
        (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), throwOnError: true)!)!;

    // ---- the shell's own interfaces. Methods nobody calls are here because the order counts. ----

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item([MarshalAs(UnmanagedType.Struct)] object index, [MarshalAs(UnmanagedType.IDispatch)] out object? window);
        [PreserveSig] int NewEnum(out IntPtr all);
        [PreserveSig] int Register(IntPtr window, int handle, int kind, out int cookie);
        [PreserveSig] int RegisterPending(int thread, IntPtr place, IntPtr root, int kind, out int cookie);
        [PreserveSig] int Revoke(int cookie);
        [PreserveSig] int OnNavigate(int cookie, IntPtr place);
        [PreserveSig] int OnActivated(int cookie, short active);
        [PreserveSig] int FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object place, [MarshalAs(UnmanagedType.Struct)] ref object root,
            int kind, out int handle, int options, [MarshalAs(UnmanagedType.IDispatch)] out object? window);
    }

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(in Guid service, in Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr window);
        [PreserveSig] int ContextSensitiveHelp(int on);
        [PreserveSig] int InsertMenus(IntPtr menu, IntPtr widths);
        [PreserveSig] int SetMenu(IntPtr menu, IntPtr shared, IntPtr window);
        [PreserveSig] int RemoveMenus(IntPtr menu);
        [PreserveSig] int SetStatusText(IntPtr text);
        [PreserveSig] int EnableModeless(int on);
        [PreserveSig] int TranslateAccelerator(IntPtr message, ushort id);
        [PreserveSig] int BrowseObject(IntPtr item, uint flags);
        [PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);
        [PreserveSig] int GetControlWindow(uint id, out IntPtr window);
        [PreserveSig] int SendControlMsg(uint id, uint message, IntPtr w, IntPtr l, IntPtr result);
        [PreserveSig] int QueryActiveShellView(out IShellView view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out IntPtr window);
    }

    [ComImport, Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView2
    {
        [PreserveSig] int GetCurrentViewMode(out uint mode);
        [PreserveSig] int SetCurrentViewMode(uint mode);
        [PreserveSig] int GetFolder(in Guid kind, out IntPtr folder);
        [PreserveSig] int Item(int index, out IntPtr item);
        [PreserveSig] int ItemCount(uint which, out int count);
        [PreserveSig] int Items(uint which, in Guid kind, out IntPtr items);
        [PreserveSig] int GetSelectionMarkedItem(out int index);
        [PreserveSig] int GetFocusedItem(out int index);
        [PreserveSig] int GetItemPosition(IntPtr item, out long point);
        [PreserveSig] int GetSpacing(IntPtr point);
        [PreserveSig] int GetDefaultSpacing(out long point);
        [PreserveSig] int GetAutoArrange();
        [PreserveSig] int SelectItem(int index, uint flags);
        [PreserveSig] int SelectAndPositionItems(uint count, IntPtr items, IntPtr points, uint flags);
        [PreserveSig] int SetGroupBy(IntPtr key, int ascending);
        [PreserveSig] int GetGroupBy(IntPtr key, IntPtr ascending);
        [PreserveSig] int SetViewProperty(IntPtr item, IntPtr key, IntPtr value);
        [PreserveSig] int GetViewProperty(IntPtr item, IntPtr key, IntPtr value);
        [PreserveSig] int SetTileViewProperties(IntPtr item, IntPtr properties);
        [PreserveSig] int SetExtendedTileViewProperties(IntPtr item, IntPtr properties);
        [PreserveSig] int SetText(int kind, IntPtr text);
        [PreserveSig] int SetCurrentFolderFlags(uint mask, uint flags);
        [PreserveSig] int GetCurrentFolderFlags(out uint flags);
        [PreserveSig] int GetSortColumnCount(out int count);
        [PreserveSig] int SetSortColumns(IntPtr columns, int count);
        [PreserveSig] int GetSortColumns(IntPtr columns, int count);
        [PreserveSig] int GetItem(int index, in Guid kind, out IShellItem item);
        [PreserveSig] int GetVisibleItem(int start, int previous, out int index);
        [PreserveSig] int GetSelectedItem(int start, out int index);
        [PreserveSig] int GetSelection([MarshalAs(UnmanagedType.Bool)] bool noneMeansFolder, out IShellItemArray? items);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr context, in Guid handler, in Guid kind, out IntPtr result);
        [PreserveSig] int GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(IntPtr context, in Guid handler, in Guid kind, out IntPtr result);
        [PreserveSig] int GetPropertyStore(int flags, in Guid kind, out IntPtr store);
        [PreserveSig] int GetPropertyDescriptionList(IntPtr key, in Guid kind, out IntPtr list);
        [PreserveSig] int GetAttributes(int how, uint mask, out uint attributes);
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemAt(uint index, out IShellItem item);
    }
}
