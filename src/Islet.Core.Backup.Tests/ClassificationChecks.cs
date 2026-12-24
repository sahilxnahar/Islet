// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text;
using System.Text.RegularExpressions;

namespace Islet.Core.Backup.Tests;

/// <summary>
/// Reads the source of every module for the names it uses in Islet's data folder, and
/// fails when one of them is not in <see cref="DataFiles"/>.
///
/// Source rather than a running module, because most files appear only once somebody
/// has used the feature: a check that looked at a folder would pass on a machine where
/// nobody had.
/// </summary>
internal static partial class ClassificationChecks
{
    /// <summary>One use of the data folder: the name it leads to, or null if the source does not say.</summary>
    private sealed record Use(string File, string? Name, string Code);

    /// <summary>
    /// Places that take the folder itself rather than naming something in it, each
    /// with what they do with it. A new one has to be read by a person and added.
    /// </summary>
    private static readonly Dictionary<string, string> TakesTheFolder = new(StringComparer.Ordinal)
    {
        ["Islet.App/GeneralSettingsView.cs"] = "opens it in File Explorer",
        ["Islet.App/BackupView.cs"] = "opens it in File Explorer",
        ["Islet.Core/SettingsBackup.cs"] = "every name comes from DataFiles",
        ["Islet.Core/Diagnostics.cs"] = "reads the log",
        ["Islet.App/App.xaml.cs"] = "tells the user where the log is",
        ["Islet.App/UpdateController.cs"] = "tells the user where the log is",
        ["Islet.Modules.Palette/Commands.cs"] = "opens it in File Explorer",
        ["Islet.Modules.Shelf/ShelfStore.cs"] = "shelf.json",
        ["Islet.FanProbe/FanRestore.cs"] = "fan-restore.json and fan-floor.json",
        ["Islet.Core/Log.cs"] = "defines it",
    };

    internal static void Run()
    {
        Checks.Section("Every file in the data folder is classified");

        TheReaderSees();

        var root = SourceRoot();
        Checks.Check("the source is here to be read", root is not null, AppContext.BaseDirectory);
        if (root is null) return;

        var uses = new List<Use>();
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (NotShipped().IsMatch(name)) continue;
            uses.AddRange(UsesIn(name, File.ReadAllText(path)));
        }

        Checks.Check("the reader found a plausible number of them", uses.Count > 40, $"{uses.Count}");

        foreach (var use in uses)
        {
            if (use.Name is null)
            {
                Checks.Check($"{use.File} is known to take the data folder itself", TakesTheFolder.ContainsKey(use.File),
                    $"{use.Code}  — name the file in Path.Combine, or read what it does and add it to TakesTheFolder");
                continue;
            }

            Checks.Check($"{use.Name} is classified", DataFiles.Find(use.Name) is not null,
                $"{use.File} uses it. Add it to DataFiles.InBackup or DataFiles.NotInBackup.");
        }

        // The other direction, so a renamed file does not leave a line behind that
        // looks as though it is still being backed up.
        var used = uses.Select(static u => u.Name).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var file in DataFiles.InBackup)
            Checks.Check($"{file.Name} is still used by something", used.Contains(file.Name));

        PropertiesExist(root, uses);
        ModulesExist(root);
        TheListItself();
    }

    /// <summary>The reader is tried on source written to be awkward, or its silence means nothing.</summary>
    private static void TheReaderSees()
    {
        Sees("a plain module", "Path.Combine(Log.Directory, \"desk-notes.json\")", "desk-notes.json");
        Sees("one spread over lines",
            "Path.Combine(\n  Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),\n  \"Islet\",\n  \"far.json\")",
            "far.json");
        Sees("one that takes a folder first", "Path.Combine(directory ?? Log.Directory, \"a.txt\")", "a.txt");
        Sees("one with no extension", "Path.Combine(Log.Directory, \"marker\")", "marker");
        Sees("a folder with more inside", "Path.Combine(Core.Log.Directory, \"kept\", $\"{x}.json\")", "kept");
        Sees("one built from a variable", "Path.Combine(roaming, \"Islet\", \"sneaky.json\")", "sneaky.json");
        Sees("one written inside a string", "$\"{Log.Directory}\\\\inside.json\"", null);
        Sees("one glued together", "Log.Directory + \"\\\\glued.json\"", null);
        Sees("one handed to a variable", "var d = Log.Directory;", null);
        Sees("one named by a variable", "Path.Combine(Log.Directory, name)", null);
        Sees("one that goes by way of the log", "Path.GetDirectoryName(Log.FilePath)", null);

        Checks.Check("a comment is not a use",
            !UsesIn("x.cs", "// Path.Combine(Log.Directory, \"no.json\")\n/* Log.Directory */ var s = \"Log.Directory\";").Any());
        Checks.Check("making the folder is not a use", !UsesIn("x.cs", "Directory.CreateDirectory(Log.Directory);").Any());

        static void Sees(string what, string code, string? name)
        {
            var uses = UsesIn("x.cs", "class A { void B() { " + code + "; } }").ToList();
            Checks.Check($"the reader sees {what}", uses.Count == 1 && uses[0].Name == name,
                string.Join(", ", uses.Select(static u => u.Name ?? "<null>")));
        }
    }

    /// <summary>
    /// A misspelt property in StaysHere would do nothing, silently, and send the old
    /// computer's pointer speed to the new one.
    /// </summary>
    private static void PropertiesExist(string root, List<Use> uses)
    {
        foreach (var file in DataFiles.InBackup)
        {
            var sources = uses.Where(u => u.Name == file.Name && u.File != "Islet.Core/SettingsBackup.cs")
                .Select(u => File.ReadAllText(Path.Combine(root, u.File))).ToList();

            foreach (var property in file.StaysHere.Concat(file.Paths))
            {
                Checks.Check($"{file.Name} has a property called {property}",
                    sources.Exists(s => Regex.IsMatch(s, @"\bpublic [^\n;(]*\b" + property.Split('.')[0] + @" \{ get;", RegexOptions.IgnoreCase)));
            }
        }
    }

    /// <summary>The part after the dot is a module's id, which is only in the module.</summary>
    private static void ModulesExist(string root)
    {
        var modules = Directory.GetDirectories(root, "Islet.Modules.*")
            .SelectMany(static d => Directory.GetFiles(d, "*Module.cs")).Select(File.ReadAllText).ToList();

        foreach (var name in DataFiles.Find("settings.json")!.StaysHere.Where(static n => n.Contains('.', StringComparison.Ordinal)))
        {
            var id = name.Split('.')[1];
            Checks.Check($"there is a module called {id}",
                modules.Exists(m => m.Contains($"public string Id => \"{id}\";", StringComparison.Ordinal)));
        }
    }

    private static void TheListItself()
    {
        var all = DataFiles.InBackup.Concat(DataFiles.NotInBackup).ToList();
        Checks.Check("no name is listed twice",
            all.Select(static f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == all.Count);
        Checks.Check("every entry says what it is", all.TrueForAll(static f => f.What.Length > 3));
        Checks.Check("the two lists agree with their own flags",
            DataFiles.InBackup.All(static f => f.InBackup) && DataFiles.NotInBackup.All(static f => !f.InBackup));
        Checks.Check("every carried name is one the restore accepts",
            DataFiles.InBackup.All(static f => SettingsBackup.IsPlainName(f.Name)));

        foreach (var secret in new[] { "clipboard.dat", "clipboard.json", "clipboard-images", "scratchpad.txt", "shelf.json", "log.txt" })
            Checks.Check($"{secret} stays out", DataFiles.Find(secret) is { InBackup: false });
    }

    // ------------------------------------------------------------------

    private static IEnumerable<Use> UsesIn(string file, string source)
    {
        // Same length as the source, with comments and the insides of strings blanked,
        // so that a position in one is a position in the other.
        var code = Blank(source);

        foreach (Match match in FolderItself().Matches(code))
        {
            var call = CallAround(code, match.Index);
            if (call.Name == "CreateDirectory") continue;

            var name = call.Name == "Combine" ? FirstStringAfter(source, code, match.Index + match.Length, call.End) : null;
            yield return new Use(file, name, LineAt(source, match.Index));
        }

        // Blanked out above, because it is inside a string.
        foreach (Match match in InsideAString().Matches(source))
        {
            if (code[match.Index] == ' ' && source.LastIndexOf("//", match.Index, StringComparison.Ordinal) <= source.LastIndexOf('\n', match.Index))
                yield return new Use(file, null, LineAt(source, match.Index));
        }

        // Built from %APPDATA% by hand, whatever the variable is called.
        foreach (Match match in Combine().Matches(code))
        {
            var open = match.Index + match.Length - 1;
            var end = Closing(code, open);
            var strings = StringsIn(source, code, open, end);
            var islet = strings.IndexOf("Islet");
            if (islet < 0) continue;

            // "…, "Islet")" with nothing after it is somebody taking the folder. Under
            // Programs it is where Islet is installed, which holds no settings.
            if (islet > 0 && strings[islet - 1] == "Programs") continue;
            yield return new Use(file, islet + 1 < strings.Count ? strings[islet + 1] : null, LineAt(source, match.Index));
        }
    }

    /// <summary>The next argument, if it is a string and nothing but a comma comes before it.</summary>
    private static string? FirstStringAfter(string source, string code, int from, int end)
    {
        var at = from;
        while (at < end && (char.IsWhiteSpace(code[at]) || code[at] == ',')) at++;
        return at < end && code[at] == '"' ? Literal(source, code, at) : null;
    }

    private static List<string> StringsIn(string source, string code, int from, int end)
    {
        var found = new List<string>();
        for (var i = from; i < end; i++)
        {
            if (code[i] != '"') continue;
            var literal = Literal(source, code, i);
            found.Add(literal);
            i += literal.Length + 1;
        }

        return found;
    }

    private static string Literal(string source, string code, int quote) =>
        source[(quote + 1)..code.IndexOf('"', quote + 1)];

    private static (string Name, int End) CallAround(string code, int from)
    {
        var depth = 0;
        for (var i = from - 1; i >= 0; i--)
        {
            if (code[i] == ')') depth++;
            else if (code[i] is ';' or '{' or '}') break;
            else if (code[i] == '(' && depth-- == 0)
            {
                var start = i;
                while (start > 0 && char.IsLetterOrDigit(code[start - 1])) start--;
                return (code[start..i], Closing(code, i));
            }
        }

        return ("", from);
    }

    private static int Closing(string code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '(') depth++;
            else if (code[i] == ')' && --depth == 0) return i;
        }

        return code.Length;
    }

    private static string LineAt(string source, int at)
    {
        var start = source.LastIndexOf('\n', at) + 1;
        var end = source.IndexOf('\n', at);
        return source[start..(end < 0 ? source.Length : end)].Trim();
    }

    /// <summary>Spaces over comments and the insides of strings, keeping the quotes and every position.</summary>
    private static string Blank(string source)
    {
        var code = new StringBuilder(source);

        for (var i = 0; i < source.Length; i++)
        {
            if (Starts("//")) { while (i < source.Length && source[i] != '\n') code[i++] = ' '; }
            else if (Starts("/*"))
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? source.Length : end + 2;
                for (; i < end; i++) code[i] = ' ';
                i--;
            }
            else if (Starts("\"\"\""))
            {
                var end = source.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                end = end < 0 ? source.Length : end + 3;
                for (; i < end; i++) code[i] = ' ';
                i--;
            }
            else if (Starts("'\"'")) { code[i + 1] = ' '; i += 2; }
            else if (Starts("'\\\"'")) { code[i + 1] = code[i + 2] = ' '; i += 3; }
            else if (source[i] == '"')
            {
                var verbatim = i > 0 && (source[i - 1] == '@' || (i > 1 && source[i - 1] == '$' && source[i - 2] == '@'));
                for (i++; i < source.Length; i++)
                {
                    if (!verbatim && source[i] == '\\') { code[i++] = ' '; if (i < source.Length) code[i] = ' '; continue; }
                    if (source[i] == '"')
                    {
                        if (!verbatim || i + 1 >= source.Length || source[i + 1] != '"') break;
                        code[i++] = ' ';
                    }

                    code[i] = ' ';
                }
            }

            bool Starts(string what) => string.CompareOrdinal(source, i, what, 0, what.Length) == 0;
        }

        return code.ToString();
    }

    private static string? SourceRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Islet.slnx"))) return Path.Combine(folder.FullName, "src");
        }

        return null;
    }

    [GeneratedRegex(@"\bLog\.(?:Directory|FilePath)\b")]
    private static partial Regex FolderItself();

    [GeneratedRegex(@"\{(?:Core\.)?Log\.(?:Directory|FilePath)\b")]
    private static partial Regex InsideAString();

    [GeneratedRegex(@"\bCombine\(")]
    private static partial Regex Combine();

    /// <summary>Checks and test programs, which are never on a user's machine.</summary>
    [GeneratedRegex(@"(^|/)(obj|bin|tests|harness|probe|preview|update-tests|update-harness|Shared)/|^[^/]*\.(Harness|Tests)/")]
    private static partial Regex NotShipped();
}
