// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;

namespace Islet.Modules.Snap;

/// <summary>
/// "Close this window?" — the one thing close protection actually does.
///
/// Its own window rather than a <c>MessageBox</c>, for two reasons that are not
/// about looks: a message box is a modal loop on this thread, which would hold up
/// every other module in the process while it is on screen, and it cannot be
/// styled to match the rest of Islet, so the one dialog that must look
/// trustworthy would be the one that looks least like the application it came
/// from.
///
/// Defaults to <b>Close it</b> on Enter and <b>Keep it open</b> on Escape, and
/// the window stays open on Escape. The safe answer being the one you get by
/// walking away is the only arrangement that makes sense for a question whose
/// wrong answer costs someone their work.
/// </summary>
public partial class ConfirmCloseWindow : Window
{
    private ConfirmCloseWindow(string heading, string detail)
    {
        InitializeComponent();

        Heading.Text = heading;
        Detail.Text = detail;
    }

    /// <summary>
    /// Asks, and waits for the answer. True when the window should be closed.
    /// </summary>
    internal static bool Ask(WindowEntry window, string reason)
    {
        ArgumentNullException.ThrowIfNull(window);

        var dialog = new ConfirmCloseWindow(
            $"Close “{Shorten(window.Title)}”?",
            $"{reason}  Islet will ask {window.App} to close it, the same way the close button does — "
            + "the application can still put up its own save prompt.")
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };

        return dialog.ShowDialog() == true;
    }

    /// <summary>A long document path in a title should not make this dialog a paragraph wide.</summary>
    private static string Shorten(string title) =>
        title.Length <= 70 ? title : string.Concat(title.AsSpan(0, 67), "…");

    private void OnKeep(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
