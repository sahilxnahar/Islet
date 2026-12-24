// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

namespace Islet.Modules.Startup;

/// <summary>
/// Which entries deserve a warning before they are switched off.
///
/// A list of names, and it can only ever be one: nothing in Windows marks a program as
/// "the thing your volume keys need". It errs towards warning, because the cost of a
/// needless warning is one more press.
/// </summary>
internal static class StartupCaution
{
    private static readonly string[] SecurityWords =
    [
        "windows security", "securityhealth", "defender", "antivirus", "anti-virus", "antimalware",
        "malware", "firewall", "threat protection", "endpoint", "internet security", "vpn",
        "norton", "mcafee", "avast", "avg technologies", "avira", "bitdefender", "kaspersky", "eset",
        "malwarebytes", "sophos", "trend micro", "f-secure", "webroot", "crowdstrike", "sentinelone",
        "bitwarden", "1password", "keepass", "yubico",
    ];

    /// <summary>Makers of the hardware in the machine, whose startup programs drive it.</summary>
    private static readonly string[] DeviceMakers =
    [
        "realtek", "intel", "advanced micro devices", "amd", "nvidia", "synaptics", "elan", "alps",
        "logitech", "conexant", "dolby", "waves", "hp", "hewlett-packard", "dell", "lenovo", "asus",
        "asustek", "acer", "msi", "micro-star", "wacom", "razer", "corsair", "steelseries", "goodix",
        "qualcomm", "broadcom", "mediatek", "displaylink",
    ];

    internal static Caution Of(string name, string? publisher, string key, string program)
    {
        var text = $"{name}|{publisher}|{key}|{program}";
        if (Array.Exists(SecurityWords, w => HasWord(text, w))) return Caution.Security;

        // The driver store holds nothing but drivers and what they brought with them.
        if (program.Contains(@"\DriverStore\", StringComparison.OrdinalIgnoreCase)) return Caution.DeviceHelper;

        return publisher is not null && Array.Exists(DeviceMakers, w => HasWord(publisher, w))
            ? Caution.DeviceHelper
            : Caution.None;
    }

    /// <summary>
    /// The word on its own. "Intel" must not be found in "Intelligent", nor "HP" in "PHP".
    /// Digits join on because file names do: "avp32" is not "avp".
    /// </summary>
    internal static bool HasWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
             at >= 0;
             at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var before = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
            var end = at + word.Length;
            var after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after) return true;
        }

        return false;
    }
}
