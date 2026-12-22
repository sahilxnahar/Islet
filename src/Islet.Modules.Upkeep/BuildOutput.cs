// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>One build-output folder, with the file that proves what it is.</summary>
/// <param name="Path">The folder itself.</param>
/// <param name="Kind">What produced it: npm, .NET, Cargo, Maven.</param>
/// <param name="Evidence">
/// The manifest sitting beside it. This is the whole reason the folder is on the
/// list: not its name, but the file next to it that says a build tool made it.
/// </param>
internal sealed record BuildFolder(string Path, string Kind, string Evidence, long Bytes, int Files);

/// <summary>
/// Finding build output under somebody's own folders, and refusing to delete any
/// of it.
///
/// This exists to answer a question, not to free space. "Where did forty gigabytes
/// go" is very often answered by three hundred <c>node_modules</c> folders, and a
/// disk survey that cannot say so is not a survey. But build output lives inside
/// working trees, mixed in with work, and Islet's allowlist refuses every folder
/// people keep code in — deliberately, and it is not going to be widened for this.
/// So every row here is reported and none is removable, with the command on the
/// row for somebody who wants to run it themselves in a directory they chose.
///
/// A folder gets on the list only when something beside it proves what it is:
///
///   * <c>node_modules</c> next to a <c>package.json</c>.
///   * <c>bin</c> or <c>obj</c> next to a project or solution file.
///   * <c>target</c> next to a <c>Cargo.toml</c> or a <c>pom.xml</c>.
///
/// The names alone would be a guess, and two of them are words people use for
/// their own folders. <c>bin</c> especially: on a machine with a <c>~\bin</c> full
/// of scripts, a cleaner that matched on the name would report somebody's tools as
/// build output. The sibling file is what makes it a fact.
/// </summary>
internal static class BuildOutput
{
    /// <summary>How deep below the profile the walk goes before giving up.</summary>
    private const int MaxDepth = 8;

    /// <summary>
    /// Folders the walk does not enter. AppData has its own rows on this page and
    /// walking it twice would double every number; OneDrive and the other cloud
    /// folders hold files that are not on this disk until something opens them,
    /// and a survey that fills the drive up while measuring it would be a poor
    /// joke; the rest are either Windows' or enormous and never hold a project.
    /// </summary>
    private static readonly HashSet<string> NeverEnter = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppData", "Application Data", "Local Settings", "OneDrive", "Dropbox",
        "Google Drive", "iCloudDrive", "Creative Cloud Files", "Box", "Nextcloud",
        ".git", ".hg", ".svn", "node_modules", "$Recycle.Bin", "Recovery",
        "NTUSER.DAT", "Searches", "Links", "Contacts", "3D Objects",
    };

    /// <summary>
    /// Walks the user's own folders and reports what it can prove is build output.
    ///
    /// Slow on a machine with a lot of code on it, so it takes a cancellation token
    /// and reports as it goes rather than at the end.
    /// </summary>
    internal static IReadOnlyList<BuildFolder> Find(
        string? profile = null,
        Action<string>? onFolder = null,
        CancellationToken cancel = default)
    {
        var root = profile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var found = new List<BuildFolder>();

        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return found;

        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (pending.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();

            var (folder, depth) = pending.Pop();
            if (!seen.Add(folder)) continue;

            List<DirectoryInfo> children;
            List<string> fileNames;

            try
            {
                var info = new DirectoryInfo(folder);
                if (!info.Exists) continue;

                children = [.. info.EnumerateDirectories()];
                fileNames = [.. info.EnumerateFiles().Select(f => f.Name)];
            }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }
            catch (System.Security.SecurityException) { continue; }

            foreach (var child in children)
            {
                cancel.ThrowIfCancellationRequested();

                string name;
                FileAttributes attributes;

                try
                {
                    name = child.Name;
                    attributes = child.Attributes;
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                // A junction here would be walked as if it were a folder, and a
                // junction pointing back up the tree would be walked for ever.
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                if ((attributes & FileAttributes.System) != 0) continue;

                var kind = KindOf(name, fileNames);
                if (kind is not null)
                {
                    onFolder?.Invoke(child.FullName);

                    var facts = FolderSize.Inspect(child.FullName, cancel);
                    if (facts.Bytes > 0)
                    {
                        found.Add(new BuildFolder(
                            child.FullName, kind.Value.Kind, kind.Value.Evidence, facts.Bytes, facts.Files));
                    }

                    // Not descended into. What is inside build output is build
                    // output, and a node_modules holding another node_modules
                    // would otherwise be counted twice.
                    continue;
                }

                if (depth + 1 > MaxDepth) continue;
                if (NeverEnter.Contains(name)) continue;

                pending.Push((child.FullName, depth + 1));
            }
        }

        found.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        return found;
    }

    /// <summary>
    /// What a folder of this name, sitting beside these files, is — or null when
    /// the name alone is all there is, which is not enough.
    /// </summary>
    internal static (string Kind, string Evidence)? KindOf(string folderName, IReadOnlyList<string> siblingFiles)
    {
        ArgumentNullException.ThrowIfNull(siblingFiles);

        if (string.IsNullOrEmpty(folderName)) return null;

        if (folderName.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
        {
            var manifest = Beside(siblingFiles, "package.json");
            return manifest is null ? null : ("npm", manifest);
        }

        if (folderName.Equals("bin", StringComparison.OrdinalIgnoreCase)
            || folderName.Equals("obj", StringComparison.OrdinalIgnoreCase))
        {
            var project = BesideByExtension(siblingFiles, ".csproj", ".fsproj", ".vbproj", ".sln", ".slnx")
                          ?? Beside(siblingFiles, "Directory.Build.props");

            return project is null ? null : (".NET", project);
        }

        if (folderName.Equals("target", StringComparison.OrdinalIgnoreCase))
        {
            var cargo = Beside(siblingFiles, "Cargo.toml");
            if (cargo is not null) return ("Cargo", cargo);

            var maven = Beside(siblingFiles, "pom.xml");
            return maven is null ? null : ("Maven", maven);
        }

        return null;
    }

    private static string? Beside(IReadOnlyList<string> files, string name)
    {
        foreach (var file in files)
        {
            if (file.Equals(name, StringComparison.OrdinalIgnoreCase)) return name;
        }

        return null;
    }

    private static string? BesideByExtension(IReadOnlyList<string> files, params string[] extensions)
    {
        foreach (var file in files)
        {
            foreach (var extension in extensions)
            {
                if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return file;
            }
        }

        return null;
    }
}
