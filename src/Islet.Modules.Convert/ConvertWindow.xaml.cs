// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Windows;

namespace Islet.Modules.Convert;

/// <summary>
/// A window around <see cref="ConvertView"/>, for opening Convert on its own.
///
/// All the work lives in the view, so the same thing can be a page in the app window
/// and a window of its own without two copies of it existing. What stays here is the
/// only part that is genuinely about being a window: clicking the X puts Convert
/// away rather than tearing down a conversion that may be half finished.
/// </summary>
public partial class ConvertWindow : Window
{
    public ConvertWindow() => InitializeComponent();

    /// <summary>
    /// Set by the module when it really does want the window gone. Until then,
    /// closing only hides: a converter that forgets its queue because someone hit
    /// the X is a converter people stop trusting with a long batch.
    /// </summary>
    public bool ClosingForReal { get; set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (ClosingForReal)
        {
            // The module is being switched off and this window goes with it. Now the
            // conversion does have to stop: there will be nothing left to report
            // progress to, and an ffmpeg child process would outlive the parent that
            // started it.
            View.CancelWork();
        }
        else
        {
            // Hiding only. The batch runs on, which is what IRetainsWork promises on
            // the view's behalf — and the window is hidden, not destroyed, so the
            // rows keep filling in and the tray entry brings it all back.
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }
}
