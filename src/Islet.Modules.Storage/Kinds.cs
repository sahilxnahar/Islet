// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Frozen;

namespace Islet.Modules.Storage;

/// <summary>What sort of thing a file is, as somebody looking for space would sort them.</summary>
internal enum Kind : byte { Video, Pictures, Sound, Documents, Installers, Archives, DiskImages, Programs, Other }

/// <summary>
/// By the end of the name and nothing else. Looking inside would mean opening every file, which
/// is slow, and for one kept only in OneDrive would fetch it.
/// </summary>
internal static class Kinds
{
    internal const int Count = (int)Kind.Other + 1;

    // Not translated: the ends of file names.
    private static readonly FrozenDictionary<string, Kind> ByEnding = Endings(
        (Kind.Video, "mp4 mkv mov avi wmv webm m4v mpg mpeg ts m2ts mts flv 3gp vob ogv"),
        (Kind.Pictures, "jpg jpeg jpe png gif bmp tif tiff heic heif webp avif svg ico raw cr2 cr3 nef arw dng orf rw2 psd psb ai xcf jxl"),
        (Kind.Sound, "mp3 wav flac aac m4a ogg opus wma aiff aif mid midi m4b ape"),
        (Kind.Documents, "pdf doc docx docm xls xlsx xlsm xlsb ppt pptx pptm odt ods odp rtf txt md csv epub mobi azw3 one pages numbers key vsdx pub"),
        (Kind.Installers, "msi msp msu msix msixbundle appx appxbundle apk"),
        (Kind.Archives, "zip 7z rar tar gz tgz bz2 xz zst lz4 cab tbz2 txz jar"),
        (Kind.DiskImages, "iso img vhd vhdx vmdk vdi qcow2 wim esd swm ova avhdx"),
        (Kind.Programs, "exe dll sys ocx cpl scr com so pyd mui drv efi winmd node lib pdb"));

    private static readonly FrozenDictionary<string, Kind>.AlternateLookup<ReadOnlySpan<char>> Look =
        ByEnding.GetAlternateLookup<ReadOnlySpan<char>>();

    internal static Kind Of(ReadOnlySpan<char> name)
    {
        var dot = name.LastIndexOf('.');
        if (dot < 0 || !Look.TryGetValue(name[(dot + 1)..], out var kind)) return Kind.Other;

        // Most programs are downloaded as one that installs them, and what is left of it is wanted by nobody.
        return kind == Kind.Programs && name[dot..].Equals(".exe", StringComparison.OrdinalIgnoreCase)
            && (name.Contains("setup", StringComparison.OrdinalIgnoreCase) || name.Contains("install", StringComparison.OrdinalIgnoreCase))
            && !name.Contains("unins", StringComparison.OrdinalIgnoreCase)
            ? Kind.Installers : kind;
    }

    private static FrozenDictionary<string, Kind> Endings(params (Kind Kind, string Endings)[] kinds) =>
        kinds.SelectMany(static k => k.Endings.Split(' ').Select(e => KeyValuePair.Create(e, k.Kind)))
            .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
}
