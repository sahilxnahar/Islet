// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using Islet.Core;

namespace Islet.Modules.TextReplace;

/// <summary>
/// A window around <see cref="ReplacementsView"/>, for editing the list on its own
/// rather than as a page of the app window.
///
/// What is left here is only what being a window means: the dark frame, and the
/// warning about unsaved text, which is a question about closing and not about
/// editing.
/// </summary>
public partial class ReplacementsWindow : Window
{
    private readonly ReplacementsView _view;

    /// <summary>
    /// The editor this window wraps. Public so the screenshot harness can drive the
    /// list without a second copy of the window existing purely to be testable.
    /// </summary>
    public ReplacementsView View => _view;

    public ReplacementsWindow(ReplacementStore store)
    {
        InitializeComponent();
        _view = new ReplacementsView(store);
        Host.Content = _view;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // WPF draws the client area and Windows draws the frame, so without this a
        // dark window gets a light title bar and looks like a mistake.
        var handle = new WindowInteropHelper(this).Handle;
        DarkTitleBar.Apply(handle);
        DarkTitleBar.ApplyRoundedCorners(handle);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);

        // Unsaved text in the editor is the one thing that can be lost by closing,
        // so say so rather than discard it quietly.
        if (e.Cancel || !_view.HasUnsavedChanges()) return;

        var answer = MessageBox.Show(this,
            "The editor has changes that have not been saved. Close anyway?",
            "Islet text replacements", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) e.Cancel = true;
    }
}
