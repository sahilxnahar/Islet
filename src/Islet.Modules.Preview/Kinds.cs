// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Frozen;

namespace Islet.Modules.Preview;

internal enum Kind
{
    /// <summary>Not known by its name. If it turns out to be text it is shown as text.</summary>
    Unknown,
    Picture,
    Pdf,
    Text,
    Code,
    Markdown,
    Table,
    Sound,
    Video,
    Zip,
    Folder,

    /// <summary>Known, and there is nothing here that shows it: a program, a disc image, a font.</summary>
    Other,
}

/// <summary>What a file is, going by the end of its name, and what would happen if it were opened.</summary>
internal static class Kinds
{
    private static readonly FrozenDictionary<string, Kind> ByEnding = Build();

    private static FrozenDictionary<string, Kind> Build()
    {
        // Not translated: endings of file names.
        (Kind Kind, string Endings)[] kinds =
        [
            (Kind.Picture, "jpg jpeg jpe jfif png gif bmp dib tif tiff ico cur webp heic heif hif avif jxr wdp hdp dds jxl"),
            (Kind.Pdf, "pdf"),
            (Kind.Markdown, "md markdown mdown mkd"),
            (Kind.Table, "csv tsv tab"),
            (Kind.Text, "txt text log nfo srt vtt sub lst dic asc me readme license url"),
            (Kind.Code,
                "cs vb fs fsx c h cpp cc cxx hpp hh ino java kt kts scala groovy gradle go rs swift m mm dart zig nim d pas " +
                "js mjs cjs jsx ts mts cts tsx vue svelte astro php py pyw pyi rb pl pm lua r jl ex exs erl hs clj lisp el ml " +
                "sh bash zsh fish bat cmd ps1 psm1 psd1 ahk vbs vba bas sql graphql gql proto " +
                "html htm xhtml xml xsd xsl xslt svg xaml axaml csproj fsproj vbproj vcxproj props targets slnx sln nuspec resx plist rss atom kml gpx " +
                "css scss sass less json jsonc json5 jsonl ndjson geojson webmanifest ipynb yml yaml toml ini cfg conf config properties env reg inf " +
                "gitignore gitattributes gitmodules editorconfig dockerignore dockerfile makefile cmake mk tf hcl tex bib rst adoc org diff patch po pot ics vcf eml ps glsl hlsl"),
            (Kind.Sound, "mp3 wav flac m4a aac wma ogg oga opus aif aiff ac3 amr mka"),
            (Kind.Video, "mp4 m4v mov avi wmv mkv webm mpg mpeg m2ts mts 3gp 3g2 asf"),
            (Kind.Zip, "zip jar war apk aab epub cbz nupkg vsix xpi whl appx msix docx xlsx pptx odt ods odp docm xlsm pptm ipa"),
            (Kind.Other,
                "exe dll sys scr com msi msp msu cab iso img vhd vhdx dmg pkg deb rpm 7z rar gz tgz bz2 xz zst tar lnk appinstaller " +
                "ttf otf woff woff2 ttc doc xls ppt rtf mdb accdb pst ost db sqlite sqlite3 bin dat pyc class obj lib o a so dylib pdb " +
                "psd ai indd sketch blend fbx stl dwg dxf mid midi m3u m3u8 pls asx wpl wax wvx"),
        ];

        var all = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        foreach (var (kind, endings) in kinds)
        {
            foreach (var ending in endings.Split(' ')) all.TryAdd("." + ending, kind);
        }

        return all.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    internal static Kind Of(Facts facts)
    {
        if (facts.IsFolder) return Kind.Folder;
        if (ByEnding.TryGetValue(facts.Ending, out var kind)) return kind;

        // "Dockerfile" and "LICENSE" have no ending, and are what they are called.
        return facts.Ending.Length == 0 && ByEnding.TryGetValue("." + facts.Name, out kind) ? kind : Kind.Unknown;
    }

    /// <summary>
    /// Opening one of these can run something, install something or change a setting. Windows
    /// has a list of its own, which <see cref="Opener"/> asks as well; it leaves out documents
    /// with macros, and scripts that need a program from somewhere else.
    /// </summary>
    // Not translated: endings of file names.
    private static readonly FrozenSet<string> Runs = (
        "exe com scr pif bat cmd ps1 psm1 psd1 ps1xml vbs vbe js jse ws wsf wsh wsc sct hta cpl msc msi msp msu mst msix msixbundle appx appxbundle appinstaller " +
        "application gadget reg inf lnk url website library-ms search-ms settingcontent-ms jar jnlp py pyw pyz pyzw rb pl php sh bash ahk au3 dll ocx sys chm hlp " +
        "docm dotm xlsm xltm xlam xll pptm potm ppam ppsm sldm iqy slk mde ade accde accdb mdb osd diagcab theme themepack deskthemepack rdp iso img vhd vhdx xbap xap")
        .Split(' ').Select(static e => "." + e).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    internal static bool CanRunSomething(string ending) => Runs.Contains(ending);
}
