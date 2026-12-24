// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Dictation.Worker;

/// <summary>One file of the engine, and the only contents of it that will be loaded.</summary>
internal sealed record EngineFile(string Name, long Size, string Sha256);

/// <summary>
/// The engine's programs, by name and SHA-256.
///
/// They sit in a folder that anything running as this user can write to, so they are checked
/// every time, just before they are loaded, and not only when they are downloaded. It takes
/// about ten milliseconds.
/// </summary>
internal static class EngineFiles
{
    /// <summary>transcribe.cpp 0.6.0, without its Vulkan part: 43 MB that only a graphics card would use.</summary>
    internal static readonly EngineFile[] All =
    [
        new("transcribe.dll", 2636288, "5b6e946a852b995b1e2454c105bc418a5af30628e203d83e57ab4e6a55b852e7"),
        new("ggml.dll", 61440, "c2e0953c4ec01f71a0dfb991382d8c2d240a63ade24ec390d36dfb3319fe495a"),
        new("ggml-base.dll", 712192, "1b654f23ed4e0a931966564eae842cbc592baa99ff186abf3c1f79faa472ba9c"),

        // One for each kind of processor. The engine picks.
        new("ggml-cpu-alderlake.dll", 1114624, "7f403f19221aec401ac729d56b92a2e81ed349dc5cd85e155dd07b1fe5f7f269"),
        new("ggml-cpu-cannonlake.dll", 1232896, "9213efa90456d00d7b638a19809ced43f1a0b3e2de76170a7483336e925e18d5"),
        new("ggml-cpu-cascadelake.dll", 1235456, "fe92aafc4d3070afcb7e3880fafa746e8e2bbd309daddf27ae35e379b3feefc1"),
        new("ggml-cpu-haswell.dll", 1116160, "45b56ae5547a86bb27ac4298fae6cb1a9444be6975fe99198192636b0ecd201e"),
        new("ggml-cpu-icelake.dll", 1235456, "1c085e030e136b525521b595f98219a2704f9e93526b67de673016e2d40ae3ba"),
        new("ggml-cpu-sandybridge.dll", 1094144, "5e9f9f9245db70a63aaf5fdfa7459ea66d46f7bb23083b871484e2fcdbe15858"),
        new("ggml-cpu-skylakex.dll", 1232896, "f3742dd33d3546df7d54bf19202190dbf38d8269646bc0e840d7b655f5781cf8"),
        new("ggml-cpu-sse42.dll", 861184, "db4ff45b3fd9fa8b8f371760cdb98aed53a3141c77e7b53b1938239979061a81"),
        new("ggml-cpu-x64.dll", 862208, "c636957d6b10291e8af897e33328534d5ae39fef4abbf5629da22143aa8de3eb"),
    ];

    /// <summary>
    /// Every file open and checked, or null. While they are open nobody can write to them, so
    /// what is loaded is what was checked. The engine also loads whatever it finds beside
    /// itself with the right sort of name, so a program that does not belong is refused too.
    /// </summary>
    internal static List<FileStream>? Hold(string folder, EngineFile[]? programs = null)
    {
        programs ??= All;
        var held = new List<FileStream>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.dll"))
            {
                if (!Array.Exists(programs, f => string.Equals(f.Name, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)))
                    return LetGo(held);
            }

            foreach (var file in programs)
            {
                var stream = new FileStream(Path.Combine(folder, file.Name), FileMode.Open, FileAccess.Read, FileShare.Read);
                held.Add(stream);
                if (stream.Length != file.Size) return LetGo(held);

                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
                if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase)) return LetGo(held);
            }

            return held;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LetGo(held);
        }
    }

    internal static List<FileStream>? LetGo(List<FileStream> held)
    {
        foreach (var stream in held) stream.Dispose();
        return null;
    }
}
