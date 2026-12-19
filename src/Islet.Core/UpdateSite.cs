// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using Microsoft.Win32;

namespace Islet.Core;

/// <summary>How this copy of Islet got onto the machine, which decides how it is replaced.</summary>
public enum InstallKind
{
    /// <summary>
    /// Cannot tell, so do not write anything. The caller opens the release page in a
    /// browser and lets the user decide. This is the default, not the exception:
    /// every rule below has to actively prove itself before Islet touches a file.
    /// </summary>
    Unknown = 0,

    /// <summary>Setup put it here. The new Setup is run over the top.</summary>
    Installer = 1,

    /// <summary>Someone unzipped it. The folder is swapped for a new one.</summary>
    Portable = 2,
}

/// <param name="Kind">What to do, or <see cref="InstallKind.Unknown"/> for "do not".</param>
/// <param name="Directory">The folder Islet.exe is running from.</param>
/// <param name="Reason">
/// One sentence, written for the user rather than for the log. When the kind is
/// Unknown this is the only explanation they get for why the button opens a browser
/// instead of updating, so it has to say something true and specific.
/// </param>
public sealed record InstallSite(InstallKind Kind, string Directory, string Reason);

/// <summary>
/// Works out, at runtime, which of the two downloads applies to this copy — and
/// refuses to decide when it cannot tell.
///
/// <para>
/// Guessing here is the expensive mistake. Guess "installer" for an unzipped copy and
/// Setup silently installs a second Islet somewhere else while the one the user is
/// looking at stays old. Guess "portable" for an installed copy and the swap fights
/// the uninstaller's file list, leaving an Add/Remove Programs entry pointing at
/// files that have been replaced underneath it. So both answers have to be earned,
/// and anything else falls through to opening the release page, which writes nothing.
/// </para>
/// <para>
/// One case deserves naming because it is the only one that exists today: Islet is
/// being run straight out of <c>bin\Release\net10.0-windows…\</c> during development.
/// That is a build directory — the next <c>dotnet build</c> overwrites it, and a
/// successful "update" there would be undone by a rebuild and would delete a
/// developer's working output in the meantime. It is detected and refused by name.
/// The accident of where this copy currently runs is not allowed to shape anything
/// else in this file.
/// </para>
/// </summary>
public static class UpdateSite
{
    /// <summary>
    /// Inno Setup writes its uninstall entry under this key, which is the AppId from
    /// packaging\installer\Islet.iss with "_is1" appended. The two must match: change
    /// one without the other and Islet stops recognising its own installation.
    /// </summary>
    internal const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{4D4EBC71-D8C5-4753-ACBF-1A7D95C98783}_is1";

    /// <summary>The files that have to be present before a folder is treated as an Islet payload.</summary>
    private static readonly string[] Payload = ["Islet.exe", "Islet.Core.dll"];

    public static InstallSite Detect() => Detect(Path.GetDirectoryName(Environment.ProcessPath));

    internal static InstallSite Detect(string? exeDirectory)
    {
        if (string.IsNullOrWhiteSpace(exeDirectory))
        {
            return new InstallSite(InstallKind.Unknown, "",
                "Islet could not work out which folder it is running from.");
        }

        var here = Normalise(exeDirectory);

        return Classify(
            here,
            RegisteredInstallLocation(),
            looksLikeIslet: Payload.All(f => File.Exists(Path.Combine(here, f))),
            directoryWritable: IsWritable(here),
            parentWritable: IsWritable(Path.GetDirectoryName(here)));
    }

    /// <summary>
    /// The decision itself, with every fact about the machine passed in so the checks
    /// can walk it through cases this machine does not happen to be in.
    /// </summary>
    internal static InstallSite Classify(
        string directory,
        string? registeredInstallLocation,
        bool looksLikeIslet,
        bool directoryWritable,
        bool parentWritable)
    {
        if (IsBuildOutput(directory))
        {
            return new InstallSite(InstallKind.Unknown, directory,
                "This copy is running from a build folder, which the next build overwrites. " +
                "Islet will not replace files there.");
        }

        var installed = registeredInstallLocation is null ? null : Normalise(registeredInstallLocation);

        // Both halves matter. The registry key says an installed Islet exists;
        // comparing its folder with our own says that *we* are it. Without the second
        // check, someone running an unzipped copy out of their downloads folder, who
        // also has Islet installed, would have Setup quietly update the other one.
        if (installed is not null && string.Equals(installed, directory, StringComparison.OrdinalIgnoreCase))
        {
            return new InstallSite(InstallKind.Installer, directory,
                "Islet was installed by Setup and can update itself in place.");
        }

        if (!looksLikeIslet)
        {
            return new InstallSite(InstallKind.Unknown, directory,
                "This folder does not look like a complete copy of Islet.");
        }

        // The swap renames this folder aside and moves a new one into its place, so
        // the parent has to be writable as well as the folder itself. A copy under
        // Program Files, or on a read-only share, fails this and gets the browser.
        if (!directoryWritable || !parentWritable)
        {
            return new InstallSite(InstallKind.Unknown, directory,
                "Islet cannot write to the folder it is running from, or to the folder above it.");
        }

        return new InstallSite(InstallKind.Portable, directory,
            "This is a portable copy; Islet can swap the folder for a newer one.");
    }

    /// <summary>
    /// A path with a "bin" or "obj" segment in it is a build output, by the convention
    /// every .NET project on this machine follows. It is a convention rather than a
    /// certainty — someone could genuinely unzip Islet into a folder called bin — and
    /// the cost of being wrong is asymmetric: a false positive here means the user
    /// gets a browser instead of a one-click update, and a false negative means
    /// Islet deletes a developer's build output and then has it reappear, changed,
    /// on the next build.
    /// </summary>
    internal static bool IsBuildOutput(string directory)
    {
        var segments = directory.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        return segments.Any(s =>
            s.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    private static string? RegisteredInstallLocation()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception ex)
        {
            Log.Write($"Could not read the install location: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Asks the file system rather than reasoning about the path. Permissions on
    /// Windows are the sum of an ACL, inherited entries, a possible read-only
    /// attribute and whatever the drive itself allows, and the only reliable way to
    /// know whether a folder can be written to is to write to it.
    /// </summary>
    internal static bool IsWritable(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return false;

        var probe = Path.Combine(directory, $".islet-write-probe-{Guid.NewGuid():N}");
        try
        {
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Inno writes InstallLocation with a trailing separator; Environment.ProcessPath
    /// never has one. Comparing them without this is a bug that only shows up on an
    /// installed copy, which is exactly the copy nobody tests on.
    /// </summary>
    internal static string Normalise(string directory) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
}
