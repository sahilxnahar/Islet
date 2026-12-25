// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.FocusGuard;

/// <summary>What is never put away, whatever the list says, and cannot be put on it.</summary>
internal static class Surfaces
{
    /// <summary>
    /// Windows itself: its folders, its settings, its questions about passwords and permissions,
    /// what somebody needs to see or hear or type at all, and the way out when something hangs.
    /// </summary>
    private static readonly HashSet<string> Windows = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "applicationframehost.exe", "searchhost.exe", "searchapp.exe", "startmenuexperiencehost.exe",
        "shellexperiencehost.exe", "shellhost.exe", "textinputhost.exe", "sihost.exe", "dwm.exe", "taskmgr.exe",
        "systemsettings.exe", "control.exe", "mmc.exe", "lockapp.exe", "logonui.exe", "winlogon.exe", "consent.exe",
        "credentialuibroker.exe", "credwiz.exe", "pickerhost.exe", "openwith.exe", "rundll32.exe", "dllhost.exe",
        "msiexec.exe", "wusa.exe", "werfault.exe", "narrator.exe", "magnify.exe", "osk.exe", "voiceaccess.exe",
        "livecaptions.exe", "utilman.exe", "atbroker.exe", "sethc.exe", "securityhealthsystray.exe", "sechealthui.exe",
    };

    internal static bool IsIslet(string key) => key.Equals("islet.exe", StringComparison.OrdinalIgnoreCase);

    internal static bool IsOffLimits(string key) => Windows.Contains(key) || IsIslet(key);
}
