// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Xml.Linq;

namespace Islet.Languages.Tool;

/// <summary>What a piece of text in the source turned out to be.</summary>
internal enum Kind
{
    /// <summary>Goes through Tr or Plural, or is on a page that is translated.</summary>
    Wrapped,

    /// <summary>Somebody will read or hear it, and it is in English whatever they chose.</summary>
    Shown,

    /// <summary>Could be either. A single capitalised word nobody's name gives away.</summary>
    Unsure,

    /// <summary>Goes in the log, which stays in English.</summary>
    Logged,

    /// <summary>The message of an exception. English, unless something shows it.</summary>
    Thrown,
}

/// <summary>One piece of text, and where it is.</summary>
internal sealed record Text(Kind Kind, string File, int Line, string English)
{
    public string? Plural { get; init; }

    public string? Meaning { get; init; }

    /// <summary>It is in a page rather than in code.</summary>
    public bool InPage { get; init; }

    /// <summary>It has values in it.</summary>
    public bool HasValues { get; init; }

    /// <summary>It is joined to other text with +, or is a word dropped into a sentence.</summary>
    public bool InPieces { get; init; }

    /// <summary>"minute{(n == 1 ? "" : "s")}".</summary>
    public bool HandMadePlural { get; init; }

    /// <summary>Words people search by.</summary>
    public bool Keywords { get; init; }
}

/// <summary>Something that has to be put right, and says how.</summary>
internal sealed record Problem(string File, int Line, string What);

/// <summary>What was found in one project.</summary>
internal sealed class Findings
{
    public List<Text> Texts { get; } = [];

    public List<Problem> Problems { get; } = [];
}

/// <summary>A project, or one of the two folders of source that are not one.</summary>
internal sealed class Unit
{
    /// <summary>The language system's own sentences: the setting, which goes with the app.</summary>
    internal const string LanguagesName = "Islet.Languages";

    private Unit(string root, string name, string folder, bool isConverted, IReadOnlyList<string> files) =>
        (Root, Name, Folder, IsConverted, Files) = (root, name, folder, isConverted, files);

    public string Root { get; }

    /// <summary>The name of the project, and of its translation files.</summary>
    public string Name { get; }

    public string Folder { get; }

    /// <summary>It imports Languages.targets, which is a promise that all of its text is done.</summary>
    public bool IsConverted { get; }

    public IReadOnlyList<string> Files { get; }

    /// <summary>
    /// Source that stays in English as a whole, and why. A file can also say so itself, with
    /// "Not translated" in the comment at its top.
    /// </summary>
    private static readonly string[] English =
    [
        // The problem report, and the list of log lines that may go in it.
        "src/Islet.Core/Diagnostics.cs",

        // A console program that is run to find something out about a laptop, and its report.
        "src/Islet.FanProbe/",
    ];

    public bool StaysEnglish(string file) =>
        Array.Exists(English, e => Relative(file).StartsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The names of the theme's styles and colours: "Hint", "Card". They are passed about by
    /// name and look just like the word on a button.
    /// </summary>
    public static HashSet<string> ThemeNames(string root) =>
    [
        .. Directory.EnumerateFiles(Path.Combine(root, "src", "Islet.App"), "Theme*.xaml")
            .SelectMany(static file => XDocument.Load(file).Descendants().Attributes())
            .Where(static a => a.Name.LocalName == "Key" && a.Name.NamespaceName.Length > 0)
            .Select(static a => a.Value),
    ];

    public string Relative(string file) => Path.GetRelativePath(Root, file).Replace('\\', '/');

    public static string LanguagesFolder(string root) => Path.Combine(root, "src", "Islet.Core", "Languages");

    public static List<Unit> All(string root)
    {
        var src = Path.Combine(root, "src");
        var languages = LanguagesFolder(root);

        var projects = Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories)
            // A build of a WPF project puts a second one beside it for as long as it runs.
            .Where(static p => !IsLeftOut(p) && !p.EndsWith("_wpftmp.csproj", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(static p => Path.GetDirectoryName(p)!, StringComparer.OrdinalIgnoreCase);

        var units = new List<Unit>
        {
            new(root, LanguagesName, languages, isConverted: true, Sources(languages, [])),
            new(root, "Shared", Path.Combine(src, "Shared"), isConverted: false, Sources(Path.Combine(src, "Shared"), [])),
        };

        foreach (var (folder, project) in projects)
        {
            // A project inside another's folder has its own text, and so has Languages.
            var others = projects.Keys.Where(f => f != folder).Append(languages)
                .Where(f => f.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)).ToArray();

            units.Add(new Unit(root, Path.GetFileNameWithoutExtension(project), folder,
                Imports(project), Sources(folder, others)));
        }

        return [.. units.OrderBy(static u => u.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static bool Imports(string project) => IsConvertedBy(XDocument.Load(project));

    /// <summary>
    /// The app imports it for the sake of the setting, before its own text is done, and says
    /// so with IsletTextIsEnglish.
    /// </summary>
    internal static bool IsConvertedBy(XDocument project) =>
        project.Descendants("Import")
            .Any(static i => ((string?)i.Attribute("Project"))?.EndsWith("Languages.targets", StringComparison.OrdinalIgnoreCase) == true) &&
        !project.Descendants("IsletTextIsEnglish").Any(static e => e.Value.Trim() == "true");

    private static List<string> Sources(string folder, string[] others) =>
        !Directory.Exists(folder)
            ? []
            :
            [
                .. Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                    .Where(static f => Path.GetExtension(f) is ".cs" or ".xaml")
                    .Where(f => !IsLeftOut(f) && !Array.Exists(others, o => f.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase)))
                    .Order(StringComparer.OrdinalIgnoreCase),
            ];

    /// <summary>What the build makes, and the programs that check Islet rather than being it.</summary>
    private static bool IsLeftOut(string path) =>
        path.Split('\\').Any(static part => part is "obj" or "bin" or "tests" or "harness" or "probe" or "preview" or "Islet.Languages"
            or "update-tests" or "update-harness"
            || part.EndsWith(".Tests", StringComparison.Ordinal) || part.EndsWith(".Harness", StringComparison.Ordinal));
}
