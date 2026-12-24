// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.Palette.Plugins;

/// <summary>
/// A plug-in somebody has looked at and turned on, as it was when they did.
///
/// What it says about itself is kept with it, so that nothing in its folder has to be read
/// to show its commands.
/// </summary>
/// <param name="Folder">The name of its folder, which is what tells it from the others.</param>
/// <param name="Fingerprint">What its files added up to.</param>
internal sealed record Approval(string Folder, string Name, string Run, string Fingerprint, IReadOnlyList<PluginCommand> Commands);

/// <summary>What is kept about plug-ins: whether there are any at all, and which are on.</summary>
/// <param name="Changed">Folders of ones that were on and are not the same any more.</param>
internal sealed record PluginState(bool On, IReadOnlyList<Approval> Approved, IReadOnlyList<string> Changed)
{
    public static PluginState Nothing { get; } = new(false, [], []);
}

/// <summary>
/// Where that is kept. In a file of its own, because the palette's settings go in a backup
/// and this must not: restoring settings may never turn somebody's program on.
///
/// Sealed by Windows for this account on this computer, so that a whole data folder copied
/// to another one turns nothing on there either. It is no defence against a program running
/// as the same person, which needs no plug-in to do as it likes.
/// </summary>
internal static class PluginApprovals
{
    public static PluginState Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return PluginState.Nothing;

            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), optionalEntropy: null, DataProtectionScope.CurrentUser);
            var state = JsonSerializer.Deserialize(plain, PluginStateJson.Default.PluginState);
            if (state is not { Approved: not null, Changed: not null }) return PluginState.Nothing;

            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            Log.Write($"Palette: which plug-ins are on could not be read, so none is ({ex.GetType().Name})");
            return PluginState.Nothing;
        }
    }

    public static bool Save(string path, PluginState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var stored = ProtectedData.Protect(
                JsonSerializer.SerializeToUtf8Bytes(state, PluginStateJson.Default.PluginState), optionalEntropy: null, DataProtectionScope.CurrentUser);

            var temp = path + ".tmp";
            File.WriteAllBytes(temp, stored);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Write($"Palette: which plug-ins are on could not be saved ({ex.GetType().Name})");
            return false;
        }
    }
}

[JsonSerializable(typeof(PluginState))]
internal sealed partial class PluginStateJson : JsonSerializerContext;
