// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.Startup;

/// <summary>
/// Reading the five places a program can be registered to start at sign-in.
///
/// Every reader fails on its own. A source that cannot be read adds a sentence to
/// <see cref="Problems"/> and the rest of the list still appears, because a short list
/// that does not say it is short is the one wrong answer here.
/// </summary>
internal sealed partial class StartupReader
{
    private const string Current = @"Software\Microsoft\Windows\CurrentVersion\";
    private const string Policies = Current + @"Policies\Explorer\Run";
    private const string PackageStates =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    private readonly CommandLine _commands = new(Environment.ExpandEnvironmentVariables, Probe, SearchFolders());

    internal List<string> Problems { get; } = [];

    internal static string UserSid
    {
        get
        {
            using var me = WindowsIdentity.GetCurrent();
            return me.User?.Value ?? "";
        }
    }

    internal List<StartupEntry> Read(CancellationToken cancel)
    {
        var entries = new List<StartupEntry>();

        Try("the Run entries in the registry", () => ReadRunKeys(entries));
        cancel.ThrowIfCancellationRequested();
        Try("the Startup folders", () => ReadFolders(entries));
        cancel.ThrowIfCancellationRequested();
        Try("the apps installed from the Store", () => ReadPackages(entries));
        cancel.ThrowIfCancellationRequested();
        Try("the scheduled tasks", () => ReadTasks(entries));
        cancel.ThrowIfCancellationRequested();

        return entries;
    }

    private void Try(string what, Action read)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Write($"startup: could not read {what}: {ex}");
            Problems.Add($"Islet could not read {what}, so anything registered there is missing from this list.");
        }
    }

    // ---- Run keys ------------------------------------------------------------

    private static (RegistryHive Hive, RegistryView View, string Path)? RunKey(StartupSource source) => source switch
    {
        StartupSource.UserRun => (RegistryHive.CurrentUser, RegistryView.Registry64, Current + "Run"),
        // The user's half is shared between 32 and 64 bit, so a 32-bit key exists only
        // where a program wrote to it by its full name.
        StartupSource.UserRun32 => (RegistryHive.CurrentUser, RegistryView.Registry64,
            @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
        StartupSource.UserRunOnce => (RegistryHive.CurrentUser, RegistryView.Registry64, Current + "RunOnce"),
        StartupSource.MachineRun => (RegistryHive.LocalMachine, RegistryView.Registry64, Current + "Run"),
        StartupSource.MachineRun32 => (RegistryHive.LocalMachine, RegistryView.Registry32, Current + "Run"),
        StartupSource.MachineRunOnce => (RegistryHive.LocalMachine, RegistryView.Registry64, Current + "RunOnce"),
        StartupSource.UserPolicyRun => (RegistryHive.CurrentUser, RegistryView.Registry64, Policies),
        StartupSource.MachinePolicyRun => (RegistryHive.LocalMachine, RegistryView.Registry64, Policies),
        _ => null,
    };

    private void ReadRunKeys(List<StartupEntry> entries)
    {
        foreach (var source in Enum.GetValues<StartupSource>())
        {
            if (RunKey(source) is not { } where) continue;

            using var root = RegistryKey.OpenBaseKey(where.Hive, where.View);
            using var key = root.OpenSubKey(where.Path);
            if (key is null) continue;

            using var records = OpenRecords(source);

            foreach (var name in key.GetValueNames())
            {
                // The unnamed value is the key's default, which Windows does not run.
                if (name.Length == 0 || key.GetValue(name) is not string command || command.Trim().Length == 0) continue;

                entries.Add(FromCommand(source, name, command, records?.GetValue(name) as byte[], null));
            }
        }
    }

    private static RegistryKey? OpenRecords(StartupSource source)
    {
        if (StartupSwitch.RecordKey(source) is not { } path) return null;

        var hive = source is StartupSource.UserRun or StartupSource.UserRun32 or StartupSource.UserFolder
            ? RegistryHive.CurrentUser
            : RegistryHive.LocalMachine;

        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        return root.OpenSubKey(path);
    }

    private StartupEntry FromCommand(StartupSource source, string key, string command, byte[]? record, string? name)
    {
        var expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        var parsed = _commands.Parse(expanded);

        if (source is StartupSource.MachineRun32 or StartupSource.UserRun32 && parsed.Presence == FilePresence.Missing)
        {
            // To a 32-bit program, System32 means SysWOW64.
            var other = _commands.Parse(expanded.Replace(@"\System32\", @"\SysWOW64\", StringComparison.OrdinalIgnoreCase));
            if (other.Presence == FilePresence.Present) parsed = other;
        }

        var (says, publisher) = Describe(parsed.Subject);
        var shown = name ?? (parsed.IsHosted ? null : says) ?? key;

        return new StartupEntry
        {
            Source = source,
            Key = key,
            Name = shown,
            Publisher = publisher,
            Command = expanded,
            Parsed = parsed,
            IsOn = ApprovalRecord.IsOn(record),
            SwitchedOffAt = ApprovalRecord.SwitchedOffAt(record),
            Caution = StartupCaution.Of(shown, publisher, key, parsed.Subject),
            Note = source is StartupSource.UserPolicyRun or StartupSource.MachinePolicyRun
                ? "An administrator's policy starts this one, so it has no switch in Windows either."
                : null,
        };
    }

    // ---- Startup folders -----------------------------------------------------

    private static string? Folder(StartupSource source) => source switch
    {
        StartupSource.UserFolder => Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        StartupSource.CommonFolder => Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
        _ => null,
    };

    private void ReadFolders(List<StartupEntry> entries)
    {
        foreach (var source in new[] { StartupSource.UserFolder, StartupSource.CommonFolder })
        {
            var folder = Folder(source);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;

            using var records = OpenRecords(source);

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

                var isLink = name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
                var command = isLink ? ReadShortcut(file) : $"\"{file}\"";
                var entry = FromCommand(source, name, command, records?.GetValue(name) as byte[],
                    Path.GetFileNameWithoutExtension(name));

                entries.Add(command.Length > 0 ? entry : entry with
                {
                    Note = "The shortcut does not name a file, so Islet cannot say what it opens.",
                });
            }
        }
    }

    /// <summary>The target and its arguments, through the same late-bound object StartupShortcut uses in Core.</summary>
    private static string ReadShortcut(string file)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type is null) return "";

        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(file);
            string target = link.TargetPath;
            string arguments = link.Arguments;
            Marshal.FinalReleaseComObject(link);
            return target.Length == 0 ? "" : $"\"{target}\" {arguments}".Trim();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    // ---- packaged apps -------------------------------------------------------

    /// <summary>
    /// Store apps declare a startup task in their manifest, and Windows keeps whether
    /// it is on under the user's own registry, one key per app and task.
    /// </summary>
    private static void ReadPackages(List<StartupEntry> entries)
    {
        using var states = Registry.CurrentUser.OpenSubKey(PackageStates);
        if (states is null) return;

        Windows.Management.Deployment.PackageManager? manager = null;

        foreach (var family in states.GetSubKeyNames())
        {
            using var package = states.OpenSubKey(family);
            if (package is null) continue;

            foreach (var task in package.GetSubKeyNames())
            {
                using var key = package.OpenSubKey(task);
                if (key?.GetValue("State") is not int state) continue;

                manager ??= new Windows.Management.Deployment.PackageManager();
                if (FromPackage(manager, family, task, state, key.GetValue("ShowNotification") is 1) is { } entry) entries.Add(entry);
            }
        }
    }

    private static StartupEntry? FromPackage(
        Windows.Management.Deployment.PackageManager manager, string family, string task, int state, bool waiting)
    {
        var package = manager.FindPackagesForUser("", family).FirstOrDefault();

        // Uninstalled, with its state left behind. It cannot start, so it is not listed.
        if (package is null) return null;

        var folder = package.InstalledLocation.Path;
        var declared = PackageTask.Find(ReadText(Path.Combine(folder, "AppxManifest.xml")), task);
        if (declared is null) return null;

        // Some packages are only a manifest, and keep their program where an ordinary
        // installer put it. Copilot is one, and looks uninstalled to anybody who does not ask.
        var folders = new List<string> { folder };
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && package.EffectiveExternalPath is { Length: > 0 } outside)
            folders.Add(outside);

        var program = declared.Executable is { Length: > 0 } file
            ? folders.Select(f => Path.Combine(f, file)).FirstOrDefault(f => Probe(f) == FilePresence.Present)
              ?? Path.Combine(folder, file)
            : null;
        var name = declared.DisplayName is { Length: > 0 } said
                   && !said.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)
            ? said
            : package.DisplayName;

        return new StartupEntry
        {
            Source = StartupSource.PackagedApp,
            Key = $@"{family}\{task}",
            Name = name,
            Publisher = package.PublisherDisplayName,
            Command = program ?? package.DisplayName,
            // Never called missing: Windows looks after an app's files, and this module's
            // idea of where they are is the more likely of the two to be wrong.
            Parsed = program is null
                ? null
                : new ParsedCommand(program, "", program,
                    Probe(program) == FilePresence.Present ? FilePresence.Present : FilePresence.Unknown, false),
            PackageFolders = folders,
            IsOn = PackageTask.IsOn(state, waiting),
            Caution = StartupCaution.Of(name, package.PublisherDisplayName, family, program ?? ""),
            Note = PackageTask.Note(state, waiting),
        };
    }

    private static string ReadText(string file) => File.Exists(file) ? File.ReadAllText(file) : "";

    // ---- scheduled tasks -----------------------------------------------------

    private void ReadTasks(List<StartupEntry> entries)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service")
                   ?? throw new InvalidOperationException("the Task Scheduler is not available");

        using var me = WindowsIdentity.GetCurrent();
        var sid = me.User?.Value ?? "";
        var account = me.Name;
        Func<string, bool> isMe = who =>
            who.Equals(sid, StringComparison.OrdinalIgnoreCase)
            || who.Equals(account, StringComparison.OrdinalIgnoreCase)
            || who.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase);

        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            ReadTaskFolder(service.GetFolder(@"\"), isMe, entries);
        }
        finally
        {
            Marshal.FinalReleaseComObject(service);
        }
    }

    private void ReadTaskFolder(dynamic folder, Func<string, bool> isMe, List<StartupEntry> entries)
    {
        const int IncludeHidden = 1;

        foreach (dynamic task in folder.GetTasks(IncludeHidden))
        {
            string path = task.Path;
            string xml = task.Xml;

            // Two hundred tasks, a tenth of them of interest: the cheap look first.
            if (!xml.Contains("<LogonTrigger", StringComparison.Ordinal)) continue;
            if (TaskFile.Parse(xml, isMe) is not { StartsAtSignIn: true } file) continue;

            entries.Add(FromTask(path, (bool)task.Enabled, file));
        }

        foreach (dynamic child in folder.GetFolders(0))
        {
            try
            {
                ReadTaskFolder(child, isMe, entries);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or COMException or FileNotFoundException)
            {
                // Some folders are closed to an unelevated program. The page says so once.
                Log.Write($"startup: a task folder could not be read: {ex.Message}");
            }
        }
    }

    private StartupEntry FromTask(string path, bool on, TaskFile file)
    {
        var command = Environment.ExpandEnvironmentVariables(file.Command ?? "");
        var parsed = command.Length > 0 ? _commands.Parse(command) : null;
        var (says, publisher) = parsed is null ? (null, null) : Describe(parsed.Subject);
        var windows = path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase);

        var leaf = TaskName(path);
        // Microsoft's tasks have names; everybody else's tend to be "Autorun for sahil".
        var name = path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) || parsed is null or { IsHosted: true }
            ? leaf
            : says ?? leaf;

        return new StartupEntry
        {
            Source = StartupSource.ScheduledTask,
            Key = path,
            Name = name,
            Publisher = publisher ?? (windows ? "Microsoft Corporation" : null),
            Command = command.Length > 0 ? command : "A part of Windows with no program of its own",
            Parsed = parsed,
            IsOn = on,
            Delay = file.Delay,
            IsPartOfWindows = windows,
            Caution = StartupCaution.Of(name, publisher, path, parsed?.Subject ?? ""),
            Note = file switch
            {
                { AsAnotherAccount: true } => "It runs under one of Windows' own accounts, not yours.",
                { AsAdministrator: true } => "It runs as administrator.",
                _ => null,
            },
        };
    }

    /// <summary>The last part of the path, without the account number some makers append.</summary>
    internal static string TaskName(string path)
    {
        var leaf = CommandLine.FileName(path);
        var clean = AccountNumber().Replace(leaf, "").Trim(' ', '-', '_');
        return clean.Length > 0 ? clean : leaf;
    }

    [GeneratedRegex(@"[-_ ]*(sid)?[-_ ]*\{?S-1-5-21(-\d+)+\}?", RegexOptions.IgnoreCase)]
    private static partial Regex AccountNumber();

    // ---- small pieces --------------------------------------------------------

    internal static bool IsStillRegistered(StartupEntry entry)
    {
        if (Folder(entry.Source) is { } folder) return File.Exists(Path.Combine(folder, entry.Key));
        if (RunKey(entry.Source) is not { } where) return false;

        try
        {
            using var root = RegistryKey.OpenBaseKey(where.Hive, where.View);
            using var key = root.OpenSubKey(where.Path);
            return key?.GetValue(entry.Key) is string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return false;
        }
    }

    private static (string? Name, string? Publisher) Describe(string file)
    {
        if (Probe(file) != FilePresence.Present) return (null, null);

        try
        {
            var version = FileVersionInfo.GetVersionInfo(file);
            return (Said(version.FileDescription) ?? Said(version.ProductName), Said(version.CompanyName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, null);
        }
    }

    private static string? Said(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// Whether a file is there, keeping "no" apart from "could not tell".
    /// <c>File.Exists</c> answers false to both, and calling a program a leftover
    /// because its drive is unplugged would be a wrong accusation with a switch beside it.
    /// </summary>
    internal static FilePresence Probe(string path)
    {
        const uint Invalid = 0xFFFFFFFF;
        const uint IsDirectory = 0x10;
        const int FileNotFound = 2;
        const int PathNotFound = 3;
        const int InvalidName = 123;

        if (string.IsNullOrWhiteSpace(path)) return FilePresence.Unknown;

        var attributes = GetFileAttributes(path);
        if (attributes != Invalid)
            return (attributes & IsDirectory) != 0 ? FilePresence.Missing : FilePresence.Present;

        var error = Marshal.GetLastPInvokeError();
        if (error is not (FileNotFound or PathNotFound or InvalidName)) return FilePresence.Unknown;

        // Everything on an absent drive is "path not found" too.
        var root = Path.GetPathRoot(path);
        return string.IsNullOrEmpty(root) || GetFileAttributes(root) != Invalid ? FilePresence.Missing : FilePresence.Unknown;
    }

    /// <summary>Where Windows looks for a program named without a folder.</summary>
    private static List<string> SearchFolders()
    {
        var folders = new List<string>
        {
            Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };

        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            var trimmed = folder.Trim().Trim('"');
            if (trimmed.Length > 0 && Path.IsPathRooted(trimmed)) folders.Add(trimmed);
        }

        return folders;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetFileAttributes(string path);
}

/// <summary>A startup task as an app's manifest declares it, and what its state number means.</summary>
internal sealed record PackageTask(string? Executable, string? DisplayName)
{
    internal static PackageTask? Find(string manifest, string task)
    {
        if (manifest.Length == 0) return null;

        try
        {
            foreach (var element in XDocument.Parse(manifest).Descendants())
            {
                if (element.Name.LocalName != "StartupTask"
                    || !string.Equals((string?)element.Attribute("TaskId"), task, StringComparison.OrdinalIgnoreCase)) continue;

                return new PackageTask((string?)element.Parent?.Attribute("Executable"), (string?)element.Attribute("DisplayName"));
            }
        }
        catch (XmlException ex)
        {
            Log.Write($"startup: an app manifest could not be read: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// The numbers are Windows' own StartupTaskState: 2 is on, 4 is held on by policy.
    ///
    /// <paramref name="waiting"/> is the ShowNotification value beside it. Nothing documents
    /// that one. Of six apps with state 2 on one laptop, the Settings app showed the four
    /// without it as on and the two with it as off, and neither of those two was running.
    /// Settings is what people will compare this page with, so this agrees with Settings.
    /// </summary>
    internal static bool IsOn(int state, bool waiting) => state == 4 || (state == 2 && !waiting);

    internal static string? Note(int state, bool waiting) => state switch
    {
        3 or 4 => $"An administrator's policy holds this one {(state == 4 ? "on" : "off")}.",
        2 when waiting => "The app asked to start at sign-in, but Windows' own startup page shows it as off. " +
                          "Windows usually waits until an app has been opened once.",
        _ => null,
    };
}
