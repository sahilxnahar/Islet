// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Islet.Modules.DynamicIsland;

/// <summary>
/// The real notification centre, and the only file here that names it: the WinRT
/// projection loads when a method in this class first runs, and nothing calls one until
/// the switch is on.
///
/// It is read by asking, not by being told. Measured on build 26300 from an unpackaged,
/// unelevated program: access and reading both work, and subscribing to
/// <c>NotificationChanged</c> is refused with 0x80070490. The README has the numbers.
/// </summary>
internal sealed class WindowsNotifications : INotificationSource
{
    private readonly UserNotificationListener _listener = UserNotificationListener.Current;
    private IReadOnlyList<UserNotification> _last = [];

    /// <summary>
    /// Asks Windows, which may ask the person. Called from one place, the switch on the
    /// settings page, and on the UI thread because Windows insists.
    /// </summary>
    internal static async Task<bool> RequestAccessAsync() =>
        await UserNotificationListener.Current.RequestAccessAsync() == UserNotificationListenerAccessStatus.Allowed;

    public bool IsAllowed() => _listener.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed;

    public async Task<IReadOnlyList<uint>> IdsAsync()
    {
        _last = await _listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask().ConfigureAwait(false);

        var ids = new uint[_last.Count];
        for (var i = 0; i < ids.Length; i++) ids[i] = _last[i].Id;
        return ids;
    }

    public AppNotification? Read(uint id)
    {
        for (var i = 0; i < _last.Count; i++)
        {
            if (_last[i].Id == id) return Describe(_last[i]);
        }

        return null;
    }

    /// <summary>Lets go of the last list. Between looks there is no reason to hold everybody's messages.</summary>
    internal void Release() => _last = [];

    /// <summary>
    /// Every program with something in the notification centre, for the settings page to
    /// offer. Names only.
    /// </summary>
    internal static async Task<IReadOnlyList<QuietApp>> AppsAsync()
    {
        var source = new WindowsNotifications();
        if (!source.IsAllowed()) return [];

        var apps = new Dictionary<string, QuietApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in await source.IdsAsync().ConfigureAwait(false))
        {
            if (source.Read(id) is { AppId.Length: > 0 } n) apps[n.AppId] = new QuietApp(n.AppId, n.AppName);
        }

        return [.. apps.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static AppNotification? Describe(UserNotification notification)
    {
        try
        {
            var app = notification.AppInfo;
            var text = notification.Notification.Visual
                .GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements();

            return new AppNotification(
                app?.AppUserModelId ?? "",
                app?.DisplayInfo.DisplayName ?? "",
                text is { Count: > 0 } ? text[0].Text : "",
                notification.CreationTime);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            // A program uninstalled with its notifications still showing. Not logged:
            // the message could quote what it failed on.
            return null;
        }
    }
}
