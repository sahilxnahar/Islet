// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Layouts;

/// <summary>
/// Where this module says something when its page is not open.
///
/// The notification belongs to whoever owns the tray icon, as it does for alerts: a
/// module with a <c>NotifyIcon</c> of its own would put a second icon beside Islet's.
/// The app attaches the tray at startup. With nothing attached, that a message was due
/// is written to the log, without the message: it names programs.
/// </summary>
public static class LayoutNotifier
{
    private static readonly Lock Gate = new();
    private static Action<string, string>? _sink;

    /// <summary>Attach what shows a notification, given a title and a message. Null detaches.</summary>
    public static void Attach(Action<string, string>? sink)
    {
        lock (Gate) _sink = sink;
    }

    internal static void Say(string title, string message)
    {
        Action<string, string>? sink;
        lock (Gate) sink = _sink;

        if (sink is null)
        {
            Log.Write($"layouts: '{title}' had nowhere to be shown");
            return;
        }

        try
        {
            sink(title, message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            Log.Write($"layouts: could not show a notification ({ex.GetType().Name})");
        }
    }
}
