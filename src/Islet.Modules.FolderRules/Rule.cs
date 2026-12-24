// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Frozen;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Serialization;

namespace Islet.Modules.FolderRules;

internal enum Group
{
    Pictures,
    Videos,
    Sound,
    Documents,
    Archives,
    Installers,
}

internal enum Deed
{
    Move,
    Rename,
    Recycle,
}

internal enum SubFolder
{
    None,
    Month,
    Type,
}

/// <summary>One rule: files in this folder, that are like this, have this done to them.</summary>
internal sealed record FolderRule
{
    internal const int MostRules = 50, LongestName = 60, MostDays = 3650;

    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public bool On { get; init; }

    public string Folder { get; init; } = "";

    /// <summary>Also in the folders inside it.</summary>
    public bool Below { get; init; }

    // ---- which files. Everything that is set has to be true ----

    /// <summary>Of one of these groups or with one of these endings. Neither means any type.</summary>
    public IReadOnlyList<Group> Groups { get; init; } = [];

    public IReadOnlyList<string> Endings { get; init; } = [];

    /// <summary>With any one of these in the name.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    public long LeastBytes { get; init; }
    public long MostBytes { get; init; }

    /// <summary>In the folder, and not changed, for this many days.</summary>
    public int Days { get; init; }

    /// <summary>Downloaded from one of these sites, if Windows wrote that down.</summary>
    public IReadOnlyList<string> Sites { get; init; } = [];

    // ---- what happens to them ----

    public Deed Do { get; init; }
    public string To { get; init; } = "";
    public SubFolder Sub { get; init; }
    public string Pattern { get; init; } = "";

    /// <summary>
    /// Everything that decides what happens to which file, as one text. The name is not in it and
    /// neither is the switch. What was agreed to on this PC is remembered by this.
    /// </summary>
    [JsonIgnore]
    internal string Substance
    {
        get
        {
            var text = new StringBuilder();
            foreach (var part in new[]
                {
                    Folder, Below ? "1" : "0", string.Join('|', Groups), string.Join('|', Endings), string.Join('|', Words), Number(LeastBytes), Number(MostBytes),
                    Number(Days), string.Join('|', Sites), Do.ToString(), To, Sub.ToString(), Pattern,
                })
            {
                text.Append(part.Length).Append(':').Append(part);
            }

            return text.ToString();

            static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>As it is kept: nothing twice, nothing left over from another choice, nothing missing.</summary>
    internal FolderRule Tidied() => this with
    {
        Name = Short((Name ?? "").Trim(), LongestName),
        Folder = Place(Folder),
        Groups = [.. (Groups ?? []).Where(Enum.IsDefined).Distinct().Order()],
        Endings = [.. (Endings ?? []).Select(static e => (e ?? "").Trim().TrimStart('*', '.').ToLowerInvariant()).Where(static e => e.Length is > 0 and <= 20).Distinct().Take(50)],
        Words = [.. (Words ?? []).Select(static w => (w ?? "").Trim()).Where(static w => w.Length is > 0 and <= 100).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(50)],
        Sites = [.. (Sites ?? []).Select(SiteOf).Where(static s => s.Length > 0).Distinct().Take(50)],
        LeastBytes = Math.Max(0, LeastBytes),
        MostBytes = Math.Max(0, MostBytes),
        Days = Math.Clamp(Days, 0, MostDays),
        Do = Enum.IsDefined(Do) ? Do : Deed.Move,
        To = Do == Deed.Move ? Place(To) : "",
        Sub = Do == Deed.Move && Enum.IsDefined(Sub) ? Sub : SubFolder.None,
        Pattern = Do == Deed.Rename ? Short((Pattern ?? "").Trim(), 150) : "",
    };

    private static string Short(string text, int most) => text.Length > most ? text[..most] : text;

    private static string Place(string? path)
    {
        path = (path ?? "").Trim().Trim('"').Replace('/', '\\');
        return path.Length > 3 ? path.TrimEnd('\\') : path;
    }

    /// <summary>"https://www.example.com/files" is example.com.</summary>
    internal static string SiteOf(string? text)
    {
        text = (text ?? "").Trim().ToLowerInvariant();
        if (text.IndexOf("://", StringComparison.Ordinal) is >= 0 and var at) text = text[(at + 3)..];
        text = text.Split('/', '?', '#')[0];
        if (text.LastIndexOf('@') is >= 0 and var user) text = text[(user + 1)..];
        text = text.Split(':')[0].Trim('.');
        return text.StartsWith("www.", StringComparison.Ordinal) ? text[4..] : text;
    }

    /// <summary>What still has to be filled in, or null.</summary>
    internal string? Missing() =>
        Folder.Length == 0 ? Tr("Choose the folder to tidy.")
        : MostBytes > 0 && LeastBytes > MostBytes ? Tr("The smallest size is larger than the largest one, so no file would ever fit.")
        : Do == Deed.Move && To.Length == 0 ? Tr("Choose the folder to move the files to.")
        : Do == Deed.Rename && Pattern.Length == 0 ? Tr("Write what the files are to be called.")
        : Do == Deed.Rename && Naming.Problem(Pattern) is { } problem ? problem
        : Do == Deed.Recycle && Days == 0 ? Tr("Say after how many days. A rule that uses the Recycle Bin always waits.")
        : null;
}

/// <summary>Which endings belong to which group.</summary>
internal static class Groups
{
    // Not translated: endings of file names.
    private static readonly (Group Group, string Endings)[] Lists =
    [
        (Group.Pictures, "jpg jpeg jpe jfif png gif bmp tif tiff webp heic heif avif ico svg raw cr2 cr3 nef arw dng orf rw2 psd"),
        (Group.Videos, "mp4 m4v mov avi wmv mkv webm mpg mpeg m2ts mts 3gp flv"),
        (Group.Sound, "mp3 wav flac m4a aac wma ogg oga opus aif aiff mka"),
        (Group.Documents, "pdf doc docx docm odt rtf txt md xls xlsx xlsm ods csv ppt pptx pptm odp epub pages numbers key"),
        (Group.Archives, "zip 7z rar tar gz tgz bz2 xz zst cab"),
        (Group.Installers, "exe msi msix msixbundle appx appxbundle appinstaller"),
    ];

    private static readonly FrozenDictionary<string, Group> ByEnding =
        Lists.SelectMany(static l => l.Endings.Split(' ').Select(e => (Ending: e, l.Group))).ToFrozenDictionary(static p => p.Ending, static p => p.Group, StringComparer.OrdinalIgnoreCase);

    internal static string EndingOf(string name) => Path.GetExtension(name).TrimStart('.').ToLowerInvariant();

    internal static Group? Of(string name) => ByEnding.TryGetValue(EndingOf(name), out var group) ? group : null;

    /// <summary>
    /// What the folder for a type is called on the disk. Not translated: whoever changes the
    /// language would get a second set of folders beside the first.
    /// </summary>
    internal static string FolderFor(string name) => Of(name) is { } group ? group.ToString() : "Other";
}
