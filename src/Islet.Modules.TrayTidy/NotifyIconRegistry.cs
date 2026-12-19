// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Islet.Modules.TrayTidy;

/// <summary>
/// One row of <c>HKCU\Control Panel\NotifyIconSettings</c>: Windows 11's record of
/// a notification-area icon it has seen at least once.
/// </summary>
/// <param name="Key">The subkey name — a hash Explorer derives from the owner and
/// the icon's id. Opaque, but stable, so it is the identity this module stores.</param>
/// <param name="ExecutablePath">Raw value, possibly still KNOWNFOLDERID-prefixed.</param>
/// <param name="ResolvedPath">Same thing with the GUID expanded, where that worked.</param>
/// <param name="Tooltip">The tooltip the icon had when Explorer first recorded it.
/// Often empty, and often out of date, so it is a fallback for the display name.</param>
/// <param name="IconSnapshot">A PNG of the icon as Explorer last saw it, or null.
/// This is the only way to draw an icon for an application that is not running.</param>
/// <param name="IsPromoted">Explorer's own promoted flag: 1 means "on the taskbar",
/// 0 or absent means "in the hidden-icons flyout". See the README for what writing
/// it actually does on Windows 11 build 26300.</param>
internal sealed record NotifyIconEntry(
    string Key,
    string ExecutablePath,
    string ResolvedPath,
    string Tooltip,
    byte[]? IconSnapshot,
    int? IsPromoted)
{
    /// <summary>The bare file name, which is the most reliable thing to match on.</summary>
    public string ExecutableName
    {
        get
        {
            try
            {
                return Path.GetFileNameWithoutExtension(ResolvedPath);
            }
            catch (ArgumentException)
            {
                return ResolvedPath;
            }
        }
    }

    /// <summary>Best available human label, preferring the recorded tooltip.</summary>
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Tooltip) ? Tooltip.Trim() : ExecutableName;
}

/// <summary>
/// Reads and writes Windows 11's notification-area registry.
///
/// This is the closest thing to a supported route into the tray: it is the same
/// store the Settings app's "Other system tray icons" page reads and writes, which
/// this module verified by watching a value change under both. Everything here is
/// per-user; nothing touches HKLM and nothing needs administrator.
/// </summary>
internal static class NotifyIconRegistry
{
    internal const string SubKey = @"Control Panel\NotifyIconSettings";

    private const string ValuePromoted = "IsPromoted";
    private const string ValueExecutablePath = "ExecutablePath";
    private const string ValueTooltip = "InitialTooltip";
    private const string ValueSnapshot = "IconSnapshot";

    /// <summary>
    /// Every icon Windows has a record of, newest-looking first. Entries whose owner
    /// is long uninstalled stay in this key forever, so the caller is expected to
    /// filter by what is actually running before showing the list to anyone.
    /// </summary>
    internal static IReadOnlyList<NotifyIconEntry> Read()
    {
        var results = new List<NotifyIconEntry>();

        using var root = Registry.CurrentUser.OpenSubKey(SubKey);
        if (root is null) return results;

        foreach (var name in root.GetSubKeyNames())
        {
            using var key = root.OpenSubKey(name);
            if (key is null) continue;

            var exe = key.GetValue(ValueExecutablePath) as string ?? string.Empty;
            var tip = key.GetValue(ValueTooltip) as string ?? string.Empty;
            var snap = key.GetValue(ValueSnapshot) as byte[];

            int? promoted = key.GetValue(ValuePromoted) is int p ? p : null;

            results.Add(new NotifyIconEntry(
                name, exe, KnownFolders.Expand(exe), tip, snap, promoted));
        }

        return results;
    }

    /// <summary>
    /// Reads one entry's promoted flag, or null when the value is absent — which is
    /// not the same as 0, and the difference matters when putting things back.
    /// </summary>
    internal static int? ReadPromoted(string key)
    {
        using var sub = Registry.CurrentUser.OpenSubKey($@"{SubKey}\{key}");
        return sub?.GetValue(ValuePromoted) is int p ? p : null;
    }

    /// <summary>
    /// Sets or clears the promoted flag. Passing null deletes the value, which is
    /// how an entry that this module has never touched is left looking untouched.
    /// Returns false when the key has gone — the owner was uninstalled, say.
    /// </summary>
    internal static bool WritePromoted(string key, int? value)
    {
        try
        {
            using var sub = Registry.CurrentUser.OpenSubKey($@"{SubKey}\{key}", writable: true);
            if (sub is null) return false;

            if (value is null)
            {
                sub.DeleteValue(ValuePromoted, throwOnMissingValue: false);
            }
            else
            {
                sub.SetValue(ValuePromoted, value.Value, RegistryValueKind.DWord);
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Core.Log.Write($"tray-tidy: could not write {ValuePromoted} for {key}: {ex.GetType().Name}");
            return false;
        }
    }
}

/// <summary>
/// Expands the <c>{KNOWNFOLDERID}\rest\of\path</c> form the tray registry uses.
/// </summary>
internal static class KnownFolders
{
    private static readonly Dictionary<Guid, string?> Cache = [];
    private static readonly Lock Gate = new();

    /// <summary>
    /// Returns <paramref name="raw"/> with a leading known-folder GUID replaced by
    /// its real path. A path that does not start with a GUID, or a GUID Windows does
    /// not recognise, comes back unchanged rather than empty: a slightly odd-looking
    /// path is more use to someone reading a log than nothing at all.
    /// </summary>
    internal static string Expand(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw[0] != '{') return raw;

        var close = raw.IndexOf('}', StringComparison.Ordinal);
        if (close < 0) return raw;

        if (!Guid.TryParse(raw.AsSpan(1, close - 1), out var id)) return raw;

        var folder = Resolve(id);
        if (folder is null) return raw;

        return folder + raw[(close + 1)..];
    }

    private static string? Resolve(Guid id)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(id, out var hit)) return hit;

            string? path = null;
            var hr = NativeMethods.SHGetKnownFolderPath(in id, 0, IntPtr.Zero, out var buffer);
            if (hr == 0 && buffer != IntPtr.Zero)
            {
                path = Marshal.PtrToStringUni(buffer);
            }

            if (buffer != IntPtr.Zero) NativeMethods.CoTaskMemFree(buffer);

            Cache[id] = path;
            return path;
        }
    }
}

/// <summary>
/// What this module changed, so that it can be put back exactly.
/// </summary>
/// <param name="Key">The NotifyIconSettings subkey.</param>
/// <param name="Original">The value found before the first change: null means the
/// value did not exist, and restoring deletes it again rather than writing 0.</param>
internal sealed record PromotionChange(string Key, int? Original)
{
    public string OriginalText =>
        Original?.ToString(CultureInfo.InvariantCulture) ?? "(absent)";
}
