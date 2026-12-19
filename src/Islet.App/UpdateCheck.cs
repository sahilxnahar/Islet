// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;

namespace Islet.App;

/// <summary>
/// The tray menu's way in. The settings card drives <see cref="UpdateController"/>
/// directly and shows its progress inline; from the tray there is no window to put
/// progress in, so this asks, then opens the card to watch it happen.
/// </summary>
internal static class UpdateCheck
{
    /// <summary>The controller, handed over by App at startup. Null before then.</summary>
    public static UpdateController? Controller { get; set; }

    /// <summary>Opens the settings window on General, which is where the update card lives.</summary>
    public static Action? ShowUpdateCard { get; set; }

    public static async Task RunAsync(Window? owner)
    {
        if (Controller is not { } updates) return;

        if (updates.State is UpdateState.Ready or UpdateState.Downloading)
        {
            ShowUpdateCard?.Invoke();
            return;
        }

        await updates.CheckAsync(userAsked: true).ConfigureAwait(true);

        if (updates.State == UpdateState.Available)
        {
            // The card has the version, the release notes, the progress figure and the
            // "skip this one" button. Reproducing a third of that in a message box
            // would mean two places to keep honest.
            ShowUpdateCard?.Invoke();
            return;
        }

        Show(owner, updates.Status,
            updates.State == UpdateState.UpToDate ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private static void Show(Window? owner, string text, MessageBoxImage icon)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        if (owner is null) MessageBox.Show(text, "Islet", MessageBoxButton.OK, icon);
        else MessageBox.Show(owner, text, "Islet", MessageBoxButton.OK, icon);
    }
}
