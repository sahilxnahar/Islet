// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Frozen;
using System.Windows.Media.Imaging;

namespace Islet.Modules.Convert;

/// <summary>One image format this machine can actually read, write, or both.</summary>
public sealed record ImageFormat(
    Guid ContainerFormat,
    string Name,
    string Extension,
    IReadOnlyList<string> Extensions,
    bool CanDecode,
    bool CanEncode,
    bool Lossless)
{
    /// <summary>
    /// Whether the WPF encoder for this format exposes a quality setting. Only JPEG
    /// and JPEG-XR do; for everything else a quality slider would be a lie.
    /// </summary>
    public bool HasQuality { get; init; }
}

/// <summary>
/// What this particular Windows install can convert.
///
/// Everything here is measured, not assumed. Windows ships codecs for BMP, GIF,
/// JPEG, PNG, TIFF and JPEG-XR; HEIC and WEBP arrive only with the free Store
/// extensions, and a camera vendor may have added RAW formats. Asking WIC is the
/// only way to know, and knowing is what keeps the UI from offering a conversion
/// that ends in an exception.
/// </summary>
public static class Formats
{
    private static readonly Lock Gate = new();
    private static IReadOnlyList<ImageFormat>? _images;

    /// <summary>Container GUIDs Islet has a nicer name for than WIC's own.</summary>
    private static readonly FrozenDictionary<Guid, (string Name, string Extension, int Order)> Known =
        new Dictionary<Guid, (string, string, int)>
        {
            [new("1b7cfaf4-713f-473c-bbcd-6137425faeaf")] = ("PNG", ".png", 1),
            [new("19e4a5aa-5662-4fc5-a0c0-1758028e1057")] = ("JPEG", ".jpg", 2),
            [new("e1e62521-6787-405b-a339-500715b5763f")] = ("HEIC", ".heic", 3),
            [new("e094b0e2-67f2-45b3-b0ea-115337ca7cf3")] = ("WEBP", ".webp", 4),
            [new("0af1d87e-fcfe-4188-bdeb-a7906471cbe3")] = ("BMP", ".bmp", 5),
            [new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3")] = ("TIFF", ".tif", 6),
            [new("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5")] = ("GIF", ".gif", 7),
            [new("a3a860c4-338f-4c17-919a-fba4b5628f21")] = ("ICO", ".ico", 8),
            [new("57a37caa-367a-4540-916b-f183c5093a4b")] = ("JPEG-XR", ".jxr", 9),
            [new("9967cb95-2e85-4ac8-8ca2-83d7ccd425c9")] = ("DDS", ".dds", 10),
        }.ToFrozenDictionary();

    /// <summary>The GUID of the HEIF container, so the UI can say why HEIC is missing.</summary>
    private static readonly Guid HeifContainer = new("e1e62521-6787-405b-a339-500715b5763f");

    /// <summary>
    /// Everything WIC reports, merged so a format that both reads and writes appears
    /// once. Built on first use and kept: enumerating COM components is not expensive,
    /// but it is not free either, and a disabled module must cost nothing.
    /// </summary>
    public static IReadOnlyList<ImageFormat> Images
    {
        get
        {
            lock (Gate)
            {
                return _images ??= Build();
            }
        }
    }

    /// <summary>Formats that can be chosen as a conversion target on this machine.</summary>
    public static IEnumerable<ImageFormat> Writable => Images.Where(f => f.CanEncode);

    /// <summary>True when the Store's HEIF Image Extensions are installed.</summary>
    public static bool CanReadHeic =>
        Images.Any(f => f.ContainerFormat == HeifContainer && f.CanDecode);

    /// <summary>
    /// Store page for the free HEIF Image Extensions. Opened only when the user clicks
    /// it: Islet itself never reaches the network.
    /// </summary>
    public const string HeifExtensionsUri = "ms-windows-store://pdp/?ProductId=9PMMSR1CGPWG";

    /// <summary>Whether a file looks like something a decoder on this machine can open.</summary>
    public static bool CanDecodeFile(string path)
    {
        var extension = Path.GetExtension(path);
        if (string.IsNullOrEmpty(extension)) return false;

        return Images.Any(f => f.CanDecode &&
            f.Extensions.Contains(extension.ToUpperInvariant(), StringComparer.Ordinal));
    }

    private static ImageFormat[] Build()
    {
        var decoders = WicComponents.Decoders();
        var encoders = WicComponents.Encoders();

        var all = new Dictionary<Guid, ImageFormat>();

        foreach (var codec in decoders.Concat(encoders))
        {
            var canDecode = decoders.Any(d => d.ContainerFormat == codec.ContainerFormat);
            var canEncode = encoders.Any(e => e.ContainerFormat == codec.ContainerFormat);

            if (all.TryGetValue(codec.ContainerFormat, out var existing))
            {
                // A container can be served by more than one codec. Union the
                // extensions so an unusual spelling still matches on drop.
                all[codec.ContainerFormat] = existing with
                {
                    Extensions = existing.Extensions.Union(codec.Extensions, StringComparer.Ordinal).ToArray(),
                };
                continue;
            }

            var known = Known.TryGetValue(codec.ContainerFormat, out var k);
            var name = known ? k.Name : Clean(codec.FriendlyName);
            var extension = known
                ? k.Extension
                : codec.Extensions.Count > 0 ? codec.Extensions[0].ToLowerInvariant() : ".bin";

            all[codec.ContainerFormat] = new ImageFormat(
                codec.ContainerFormat,
                name,
                extension,
                codec.Extensions,
                canDecode,
                canEncode && SupportsWpfEncoder(codec.ContainerFormat),
                codec.Lossless)
            {
                HasQuality = HasQualityKnob(codec.ContainerFormat),
            };
        }

        return all.Values
            .OrderBy(f => Known.TryGetValue(f.ContainerFormat, out var k) ? k.Order : 100)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// WIC having an encoder is necessary but not sufficient: WPF has to be able to
    /// drive it. Asking for one now, and throwing it away, turns a mid-batch
    /// exception into a format that was simply never offered.
    /// </summary>
    private static bool SupportsWpfEncoder(Guid container)
    {
        try
        {
            _ = BitmapEncoder.Create(container);
            return true;
        }
        catch (Exception ex)
        {
            Core.Log.Write($"convert: no WPF encoder for {container} ({ex.GetType().Name})");
            return false;
        }
    }

    private static bool HasQualityKnob(Guid container)
    {
        try
        {
            return BitmapEncoder.Create(container) is JpegBitmapEncoder or WmpBitmapEncoder;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// WIC friendly names read like "Microsoft PNG Decoder". The vendor and the word
    /// Decoder are noise in a list of buttons labelled by format.
    /// </summary>
    private static string Clean(string friendlyName)
    {
        // Trim first: WIC hands back names with trailing space often enough, and
        // EndsWith(" Decoder") then misses, leaving the word on the button.
        var text = friendlyName.Trim();
        foreach (var suffix in new[] { " Decoder", " Encoder" })
        {
            if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                text = text[..^suffix.Length];
            }
        }

        // Matched as a whole word rather than as "Microsoft " with its space, so a
        // name that is nothing but the vendor still comes back empty once the string
        // has been trimmed — and "Microsoftish" keeps its name.
        foreach (var vendor in new[] { "Microsoft", "Windows" })
        {
            if (!text.StartsWith(vendor, StringComparison.OrdinalIgnoreCase)) continue;

            var rest = text[vendor.Length..];
            if (rest.Length == 0 || rest[0] == ' ') text = rest.TrimStart();
        }

        return text.Trim();
    }
}
