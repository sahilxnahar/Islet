// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Convert;

/// <summary>
/// Turn a file into another kind of file, without a website.
///
/// This exists because of one small daily indignity: on a Mac, converting a HEIC
/// screenshot to JPEG is a right-click. On Windows it usually means uploading the
/// picture to a stranger's server. Everything here runs on codecs the machine
/// already has — nothing is downloaded, nothing is uploaded, and the list of formats
/// is measured rather than assumed, so the window never offers a conversion that
/// cannot work.
/// </summary>
public sealed partial class ConvertModule : IModule, IWorkspaceModule
{
    private ConvertWindow? _window;
    private bool _running;

    public string Id => "convert";

    public string Name => Tr("Convert");

    public string Description => Tr(
        "Drag pictures in, get them out as PNG, JPEG or whatever else Windows can write: smaller, cropped, " +
        "watermarked, without private details, or joined into a PDF. Audio and video too, if you have ffmpeg.");

    /// <summary>
    /// Always available. Windows has shipped codecs for PNG, JPEG, BMP, GIF and TIFF
    /// since long before the versions Islet supports, so there is always something
    /// useful to convert between; HEIC, WEBP and ffmpeg are extras the window
    /// explains the absence of rather than reasons to grey the whole module out.
    /// </summary>
    public bool IsAvailable => true;

    public string? UnavailableReason => null;

    /// <summary>
    /// Off until asked for. It opens a window, and a feature that puts a window on
    /// screen the first time you run the app has not been invited.
    /// </summary>
    public bool EnabledByDefault => false;

    public void Start()
    {
        if (_running) return;
        _running = true;

        Log.Write(MediaConversion.IsAvailable
            ? "convert: started, ffmpeg found"
            : "convert: started, images only");
    }

    /// <summary>
    /// Bring the window back. Closing it only hides it — the queue and the chosen
    /// format survive — so something has to be able to ask for it again.
    /// </summary>
    public void Show()
    {
        if (!_running) return;

        // Built here rather than in Start: a conversion window nobody opens still
        // costs its whole visual tree, and this module is one of several that were
        // each paying that at sign-in for a window most sessions never use.
        _window ??= new ConvertWindow();

        _window.Show();
        _window.Activate();
    }

    /// <summary>The window, set up for what was asked for in the command palette.</summary>
    internal void Show(ConvertWish wish)
    {
        Show();
        _window?.Prepare(wish);
    }

    public string Glyph => "\uE8B5";

    /// <summary>
    /// A fresh view for the app window, separate from the one in the standalone
    /// window: two live conversions with one queue between them would be a bug
    /// waiting to happen, and the view is cheap.
    /// </summary>
    public object CreateWorkspaceView() => new ConvertView();

    public void Stop()
    {
        _running = false;

        if (_window is null) return;

        // Without this the window cancels the close and hides itself, which is what
        // it is supposed to do when the user clicks the X and not what is wanted here.
        _window.ClosingForReal = true;
        _window.Close();
        _window = null;
    }
}
