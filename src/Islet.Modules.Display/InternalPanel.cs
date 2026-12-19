// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Display;

/// <summary>
/// The laptop's own screen, over WMI.
///
/// There is no plain Win32 call for the built-in panel's backlight. The documented
/// route is WMI — <c>WmiMonitorBrightness</c> to read and
/// <c>WmiMonitorBrightnessMethods.WmiSetBrightness</c> to write — and neither needs
/// administrator rights. The DeviceIoControl alternative does.
///
/// Kept as its own type on purpose. Touching anything in here loads
/// System.Management and its COM machinery, which is several megabytes the rest of
/// Islet has no use for; the fan probe is a separate process for the same reason.
/// Nothing here runs until a screen is actually asked about its brightness, and a
/// desktop with no panel pays nothing beyond one failed query at startup.
/// </summary>
internal static class InternalPanel
{
    private const string Scope = @"root\wmi";

    private static bool? _present;

    /// <summary>
    /// Whether this machine has a backlight WMI can drive. Cached, because the
    /// answer is a property of the hardware and the query is not free — a laptop
    /// does not grow a panel. A monitor appearing or leaving does not change it.
    /// </summary>
    public static bool IsPresent
    {
        get
        {
            if (_present is { } known) return known;

            var present = Query("SELECT * FROM WmiMonitorBrightness", first => first is not null);
            _present = present;
            return present;
        }
    }

    public static int? Read() =>
        Query("SELECT CurrentBrightness FROM WmiMonitorBrightness", first =>
            first?["CurrentBrightness"] is byte level ? level : (int?)null);

    /// <summary>
    /// Sets the backlight. The timeout argument is how long Windows should take to
    /// get there; 0 means at once, which is what a slider being dragged wants.
    /// </summary>
    public static bool Write(int percent)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope,
                "SELECT * FROM WmiMonitorBrightnessMethods");

            foreach (var found in searcher.Get())
            {
                using var methods = (ManagementObject)found;
                methods.InvokeMethod("WmiSetBrightness",
                    [(uint)0, (byte)Math.Clamp(percent, 0, 100)]);
                return true;
            }

            return false;
        }
        catch (ManagementException ex)
        {
            // A panel that does not support this answers with an error rather than
            // by failing to exist, and that is not worth a stack trace.
            Log.Write("display: the panel refused a brightness change, " + ex.Message);
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Write("display: not allowed to set panel brightness, " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Runs one WMI query and hands the first result to <paramref name="read"/>.
    /// Every failure here is ordinary — a desktop has no such class at all — so
    /// they come back as the default rather than as exceptions.
    /// </summary>
    private static T? Query<T>(string query, Func<ManagementBaseObject?, T?> read)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope, query);
            using var results = searcher.Get();

            foreach (var found in results)
            {
                using var item = found;
                return read(item);
            }

            return read(null);
        }
        catch (ManagementException)
        {
            // No such class: a desktop, or a panel whose driver does not expose it.
            return read(null);
        }
        catch (COMException ex)
        {
            Log.Write("display: WMI was not reachable, 0x" +
                      ex.HResult.ToString("X8", CultureInfo.InvariantCulture));
            return read(null);
        }
    }
}
