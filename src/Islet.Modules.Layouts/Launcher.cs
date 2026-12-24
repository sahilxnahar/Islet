// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Layouts;

/// <summary>One thing the Start menu can start.</summary>
/// <param name="Id">Its name in the shell's AppsFolder, which is what starts it.</param>
/// <param name="Program">Full path of the program behind it, or empty for a Store app.</param>
/// <param name="HasArguments">Its Start menu entry adds something: two entries can share one program.</param>
internal sealed record InstalledApp(string Id, string Name, string Program, bool HasArguments);

/// <summary>What opening a set needs besides the windows. An interface so the checks can be one.</summary>
internal interface ILauncher
{
    IReadOnlyList<InstalledApp> Apps();

    /// <summary>The folders File Explorer has open, on any desktop.</summary>
    IReadOnlyList<string> OpenFolders();

    /// <summary>The program that opens this kind of file, or empty.</summary>
    string OpensWith(string extension);

    /// <summary>Memory nothing is using, in bytes.</summary>
    ulong FreeMemory();

    /// <summary>Opens one thing. Null when Windows took it, otherwise why not, to follow "because".</summary>
    string? Open(SetItem item, InstalledApp? app);
}

/// <summary>
/// The real one. Everything here can wait on a disk, a share or another program, so none
/// of it belongs on the UI thread.
/// </summary>
/// <param name="start">What does the starting. The checks pass one that only listens.</param>
internal sealed partial class Launcher(Action<ProcessStartInfo>? start = null) : ILauncher
{
    private const int NotFound = 2, NoPath = 3, Denied = 5, NoProgram = 1155, Cancelled = 1223;

    private readonly Action<ProcessStartInfo> _start = start ?? (info => Process.Start(info)?.Dispose());

    // ---- opening ----

    public string? Open(SetItem item, InstalledApp? app)
    {
        if (SetItems.Problem(item) is { } problem) return problem;

        var path = SetItems.PathOf(item);

        switch (item.Kind)
        {
            case SetItemKind.App:
                if (app is null) return "it is not installed on this computer";
                if (app.Program.Length > 0 && (Elevation.IsWanted(app.Program) || Elevation.IsTicked(app.Name))) return Elevation.Refused;
                return Go(@"shell:AppsFolder\" + app.Id, "");

            case SetItemKind.Folder:
                // The backslash matters. Without it Windows takes "Reports" for
                // "Reports.exe" when both are there.
                return Directory.Exists(path) ? Go(path.TrimEnd('\\') + '\\', "") : Gone;

            case SetItemKind.File:
                if (!File.Exists(path)) return Gone;
                if (IsProgram(path) && Elevation.IsWanted(path)) return Elevation.Refused;
                return Go(path, Path.GetDirectoryName(path) ?? "");

            default:
                return Go(new Uri(item.Target).AbsoluteUri, "");
        }
    }

    private const string Gone = "it is no longer there";

    internal static bool IsProgram(string path) =>
        Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    private string? Go(string what, string folder)
    {
        try
        {
            // By the shell, so that Windows still warns about a program that was
            // downloaded. No verb, and nothing ever goes in Arguments.
            _start(new ProcessStartInfo(what) { UseShellExecute = true, WorkingDirectory = folder });
            return null;
        }
        catch (Win32Exception ex)
        {
            Log.Write($"layouts: Windows would not open part of a set (error {ex.NativeErrorCode})");
            return ex.NativeErrorCode switch
            {
                NotFound or NoPath => Gone,
                Denied => "Windows would not allow it",
                NoProgram => "no program is set to open that kind of file",
                Cancelled => "it was cancelled",
                _ => $"Windows could not open it (error {ex.NativeErrorCode})",
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.Write($"layouts: part of a set could not be opened ({ex.GetType().Name})");
            return "Windows could not open it";
        }
    }

    // ---- what is there ----

    public IReadOnlyList<InstalledApp> Apps() => OnShellThread(StartMenu.Read);

    public IReadOnlyList<string> OpenFolders() => OnShellThread(ExplorerFolders);

    public ulong FreeMemory()
    {
        var status = new NativeMethods.MemoryStatus { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatus>() };
        return NativeMethods.GlobalMemoryStatusEx(ref status) ? status.AvailablePhysical : ulong.MaxValue;
    }

    public string OpensWith(string extension)
    {
        const uint Executable = 2;
        var buffer = new char[1024];
        var length = (uint)buffer.Length;

        return AssocQueryString(0, Executable, extension, null, buffer, ref length) == 0 && length > 1
            ? new string(buffer, 0, (int)length - 1)
            : string.Empty;
    }

    private static List<string> ExplorerFolders()
    {
        var folders = new List<string>();
        object? shell = null, windows = null;

        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return folders;
            shell = Activator.CreateInstance(type);
            windows = ((dynamic)shell!).Windows();

            foreach (var window in (dynamic)windows)
            {
                if (window is null) continue;
                try
                {
                    if (Uri.TryCreate((string?)window.LocationURL, UriKind.Absolute, out Uri? at) && at.IsFile)
                        folders.Add(at.LocalPath);
                }
                catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    // Closed while it was being asked.
                }
                finally
                {
                    Marshal.ReleaseComObject((object)window);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Log.Write($"layouts: File Explorer did not say what it has open ({ex.GetType().Name})");
        }
        finally
        {
            if (windows is not null) Marshal.ReleaseComObject(windows);
            if (shell is not null) Marshal.ReleaseComObject(shell);
        }

        return folders;
    }

    /// <summary>The shell's objects want a thread of a kind the thread pool does not have.</summary>
    private static T OnShellThread<T>(Func<T> read)
    {
        var done = new TaskCompletionSource<T>();
        var thread = new Thread(() =>
        {
            try { done.SetResult(read()); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Layouts: shell" };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.GetAwaiter().GetResult();
    }

    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryString(
        uint flags, uint what, string association, string? extra, [Out] char[] found, ref uint length);
}

/// <summary>
/// Whether starting a program would ask for administrator.
///
/// Asked first, because by the time Windows asks the user the question is on the screen,
/// and a list of things to open is no place for it to come from.
/// </summary>
internal static partial class Elevation
{
    internal const string Refused = "it asks to run as administrator, and a set never starts anything that way";

    private const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

    internal static bool IsWanted(string program)
    {
        if (!File.Exists(program)) return false;
        if (IsSetIn(Registry.CurrentUser, program) || IsSetIn(Registry.LocalMachine, program)) return true;

        // With no manifest Windows goes by the name, and takes these for installers.
        return ManifestOf(program) is { } manifest
            ? WantsMore(manifest)
            : InstallerName().IsMatch(Path.GetFileNameWithoutExtension(program));
    }

    /// <summary>"highestAvailable" too: for anyone who is an administrator it is the same question.</summary>
    internal static bool WantsMore(string manifest) => Level().IsMatch(manifest);

    /// <summary>"Run this program as an administrator", ticked in the program's properties.</summary>
    private static bool IsSetIn(RegistryKey root, string program)
    {
        try
        {
            using var key = root.OpenSubKey(Layers);
            return key?.GetValue(program) is string how && how.Contains("RUNASADMIN", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>The same, ticked in the properties of its Start menu shortcut. One bit in the file's header.</summary>
    internal static bool IsTicked(string name, IEnumerable<string>? folders = null)
    {
        folders ??=
        [
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
        ];

        var everywhere = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };

        Span<byte> header = stackalloc byte[24];

        try
        {
            foreach (var folder in folders.Where(Directory.Exists))
            {
                foreach (var link in Directory.EnumerateFiles(folder, "*.lnk", everywhere))
                {
                    if (!Path.GetFileNameWithoutExtension(link).Equals(name, StringComparison.OrdinalIgnoreCase)) continue;

                    using var file = new FileStream(link, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    const int Flags = 20, RunAsUser = 0x2000;
                    if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
                        (BitConverter.ToInt32(header[Flags..]) & RunAsUser) != 0)
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows still asks, and the answer there is the user's.
        }

        return false;
    }

    /// <summary>The manifest inside a program. Its code is not loaded.</summary>
    private static string? ManifestOf(string program)
    {
        const uint AsDataFile = 0x02, AsImageResource = 0x20;
        const int First = 1, Manifest = 24;

        var module = LoadLibraryEx(program, IntPtr.Zero, AsDataFile | AsImageResource);
        if (module == IntPtr.Zero) return null;

        try
        {
            var found = FindResource(module, First, Manifest);
            if (found == IntPtr.Zero) return null;

            var size = SizeofResource(module, found);
            var data = LockResource(LoadResource(module, found));
            if (data == IntPtr.Zero || size == 0) return null;

            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            return (bytes.Length > 1 && (bytes[1] == 0 || bytes[0] == 0xFF) ? Encoding.Unicode : Encoding.UTF8).GetString(bytes);
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    [GeneratedRegex(@"level\s*=\s*[""'](requireAdministrator|highestAvailable)[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Level();

    [GeneratedRegex("install|setup|update|patch", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstallerName();

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeLibrary(IntPtr module);

    [LibraryImport("kernel32.dll", EntryPoint = "FindResourceW")]
    private static partial IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [LibraryImport("kernel32.dll")]
    private static partial uint SizeofResource(IntPtr module, IntPtr resource);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LoadResource(IntPtr module, IntPtr resource);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LockResource(IntPtr resource);
}

/// <summary>
/// The installed apps, as the Start menu has them: programs and Store apps together.
/// The palette reads the same list for itself. Neither module depends on the other.
/// </summary>
internal static class StartMenu
{
    private static readonly Guid AppsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
    private static readonly Guid EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");

    /// <summary>System.Link.TargetParsingPath and System.Link.Arguments.</summary>
    private static readonly PropertyKey LinkTarget = new(new Guid("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), 2);
    private static readonly PropertyKey LinkArguments = new(new Guid("436f2667-14e2-4feb-b30a-146c53b5b674"), 100);

    private const uint ParentRelativeParsing = 0x80018001, NormalDisplay = 0;

    internal static List<InstalledApp> Read()
    {
        var apps = new List<InstalledApp>();
        if (SHGetKnownFolderItem(AppsFolder, 0, IntPtr.Zero, typeof(IShellItem2).GUID, out var folder) != 0 || folder is null)
            return apps;

        var opened = folder.BindToHandler(IntPtr.Zero, EnumItems, typeof(IEnumShellItems).GUID, out var items);
        Marshal.ReleaseComObject(folder);
        if (opened != 0 || items is not IEnumShellItems each) return apps;

        while (each.Next(1, out var item, out _) == 0 && item is not null)
        {
            if (item.GetDisplayName(NormalDisplay, out var name) == 0 && item.GetDisplayName(ParentRelativeParsing, out var id) == 0)
            {
                var target = item.GetString(LinkTarget, out var path) == 0 ? path : null;
                var arguments = item.GetString(LinkArguments, out var more) == 0 ? more : null;
                if (Described(id, name, target, arguments) is { } app) apps.Add(app);
            }

            Marshal.ReleaseComObject(item);
        }

        Marshal.ReleaseComObject(each);
        return apps;
    }

    /// <summary>Null for the manuals, scripts and links to web pages that are in there as well.</summary>
    internal static InstalledApp? Described(string? id, string? name, string? target, string? arguments)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || id.Contains("://", StringComparison.Ordinal))
            return null;

        // File Explorer and Control Panel are places in the shell and not programs.
        // Explorer's windows give no id of their own, so they are known by the program.
        if (target?.StartsWith("::{", StringComparison.Ordinal) == true)
        {
            target = id == "Microsoft.Windows.Explorer"
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")
                : null;
        }

        return string.IsNullOrEmpty(target) || Launcher.IsProgram(target)
            ? new InstalledApp(id, name.Trim(), target ?? string.Empty, !string.IsNullOrWhiteSpace(arguments))
            : null;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid set, uint id)
    {
        public readonly Guid Set = set;
        public readonly uint Id = id;
    }

    // Methods that are not called are declared all the same, because COM finds a method
    // by its place in the table and not by its name.

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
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
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig]
        int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IShellItem2? item, out uint fetched);
    }

    // DllImport: the source generator does not marshal ComImport interfaces.
    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderItem(in Guid folder, uint flags, IntPtr token, in Guid wanted, out IShellItem2? item);
}
