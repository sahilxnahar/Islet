// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Alerts;

/// <summary>
/// Where an alert goes once it has fired.
///
/// The notification itself belongs to whoever owns the tray icon, which is the app
/// and not this module — a module that made its own <c>NotifyIcon</c> would put a
/// second icon in the notification area, and Islet is a one-icon suite. So the
/// module raises alerts here and the app plugs the tray in at startup.
///
/// <para>On the choice of notification: this goes out as a balloon tip through the
/// existing icon. On Windows 10 and 11 the shell routes a balloon through the modern
/// notification system anyway — it arrives as a real toast, lands in the Action
/// Centre, and honours focus assist and quiet hours. Doing it "properly" with
/// <c>ToastNotificationManager</c> would mean either the CommunityToolkit
/// notifications package or a registered AppUserModelID and a COM activator, for a
/// result the user cannot tell apart from this one. That is a dependency and a
/// setup step bought with nothing, so it is not here.</para>
///
/// <para>With no sink attached — in the test harness, or before the app has started
/// — an alert is written to the log instead of vanishing.</para>
/// </summary>
public static class AlertNotifier
{
    private static readonly Lock Gate = new();
    private static Action<AlertEvent>? _sink;

    /// <summary>
    /// Attach the thing that shows notifications. Called once by the app with the
    /// tray icon; passing null detaches it again.
    /// </summary>
    public static void Attach(Action<AlertEvent>? sink)
    {
        lock (Gate) _sink = sink;
    }

    /// <summary>True when something is listening. The settings page says so.</summary>
    public static bool IsAttached
    {
        get { lock (Gate) return _sink is not null; }
    }

    /// <summary>
    /// Exactly what goes in the log for an alert, as its own function so that it can
    /// be checked.
    ///
    /// It takes <see cref="AlertEvent.LogMessage"/> where there is one. That matters
    /// for one rule: an accessory alert names the device, the name is the user's own
    /// ("Sam's headphones"), and the log is a file on disk that outlives the
    /// notification by weeks. Writing the message here instead would put it there,
    /// which is the kind of thing that is only ever noticed afterwards — hence a
    /// seam, and a check that fails if anyone removes it.
    /// </summary>
    internal static string LogLineFor(AlertEvent alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return $"alerts: {alert.Kind} — {alert.LogMessage ?? alert.Message}";
    }

    internal static void Raise(AlertEvent alert)
    {
        Action<AlertEvent>? sink;
        lock (Gate) sink = _sink;

        // One line per alert, and only per alert. Nothing writes a reading to the
        // log: at a sample every five seconds that would be seventeen thousand lines
        // a day and would push every real event out of a 512 KB file within hours.
        Log.Write(LogLineFor(alert));

        if (sink is null) return;

        try
        {
            sink(alert);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // A tray icon disposed between the tick and the notification. Not worth
            // taking the sampling timer down for.
            Log.Write($"alerts: could not show the notification ({ex.GetType().Name})");
        }
    }
}
