// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using Islet.Core;

namespace Islet.App;

/// <summary>The user-facing half of <see cref="Updater"/>: ask, then say what happened.</summary>
internal static class UpdateCheck
{
    public static async Task RunAsync(Window? owner)
    {
        if (string.IsNullOrWhiteSpace(Updater.Repository))
        {
            Show(owner, "Islet has no published releases yet, so there is nothing to check against.",
                MessageBoxImage.Information);
            return;
        }

        try
        {
            var update = await Updater.CheckAsync().ConfigureAwait(true);

            if (update is null)
            {
                Show(owner, $"Islet {Updater.Current.ToString(3)} is the latest version.",
                    MessageBoxImage.Information);
                return;
            }

            var answer = owner is null
                ? MessageBox.Show(Message(update), "Islet", MessageBoxButton.YesNo, MessageBoxImage.Information)
                : MessageBox.Show(owner, Message(update), "Islet", MessageBoxButton.YesNo, MessageBoxImage.Information);

            if (answer == MessageBoxResult.Yes) Shell.Open(update.PageUrl);
        }
        catch (Exception ex)
        {
            Log.Write($"Update check failed: {ex.Message}");
            Show(owner, "Could not reach GitHub to check for updates.", MessageBoxImage.Warning);
        }
    }

    private static string Message(UpdateInfo update) =>
        $"Islet {update.Version.ToString(3)} is available. You have {Updater.Current.ToString(3)}.\n\n" +
        "Open the download page?";

    private static void Show(Window? owner, string text, MessageBoxImage icon)
    {
        if (owner is null) MessageBox.Show(text, "Islet", MessageBoxButton.OK, icon);
        else MessageBox.Show(owner, text, "Islet", MessageBoxButton.OK, icon);
    }
}
