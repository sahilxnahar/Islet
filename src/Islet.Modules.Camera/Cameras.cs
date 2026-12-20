// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Islet.Core;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;

namespace Islet.Modules.Camera;

/// <summary>One camera the machine can open.</summary>
internal sealed record CameraDevice(string Id, string Name);

/// <summary>
/// Finding the cameras, and nothing else. Separated from the window so that
/// "which cameras are there" can be answered without opening one — enumerating
/// does not light the indicator, and opening does.
/// </summary>
internal static class Cameras
{
    /// <summary>
    /// Every frame source group that carries a colour camera.
    ///
    /// <para>
    /// A group rather than a bare device: a single physical camera can expose
    /// several sources (colour, infrared, depth), and an infrared source from a
    /// Windows Hello camera is a legitimate video source that would show the user
    /// a grey smear if it were picked by accident. Filtering on
    /// <see cref="MediaFrameSourceKind.Color"/> is what keeps that out.
    /// </para>
    /// </summary>
    internal static async Task<IReadOnlyList<CameraDevice>> FindAllAsync()
    {
        try
        {
            var groups = await MediaFrameSourceGroup.FindAllAsync();
            return groups
                .Where(g => g.SourceInfos.Any(i =>
                    i.SourceKind == MediaFrameSourceKind.Color &&
                    i.MediaStreamType is MediaStreamType.VideoPreview or MediaStreamType.VideoRecord))
                .Select(g => new CameraDevice(g.Id, g.DisplayName))
                .ToList();
        }
        catch (Exception ex)
        {
            // No camera, a driver mid-install, or a machine where the media stack
            // is not present at all. None of those is exceptional enough to break
            // the module; the window says so instead.
            Log.Write($"camera: could not list cameras ({ex.GetType().Name})");
            return [];
        }
    }
}
