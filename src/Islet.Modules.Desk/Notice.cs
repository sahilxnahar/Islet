// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Islet.Modules.Desk;

/// <summary>
/// A notification, from an icon that is there only as long as it is. Islet has one icon
/// of its own and this module cannot reach it.
/// </summary>
internal sealed class Notice : IDisposable
{
    private BareWindow? _window;
    private DispatcherTimer? _ends;

    internal void Show(string title, string text)
    {
        End();

        var data = Data();
        data.Flags = NativeMethods.NifIcon | NativeMethods.NifTip | NativeMethods.NifInfo;
        data.Icon = NativeMethods.LoadIcon(NativeMethods.GetModuleHandle(IntPtr.Zero), 32512);
        if (data.Icon == IntPtr.Zero) data.Icon = NativeMethods.LoadIcon(IntPtr.Zero, 32512);
        data.Tip = "Islet";
        data.InfoTitle = title;
        data.Info = text.Length < 256 ? text : text[..255];
        if (!NativeMethods.ShellNotifyIcon(NativeMethods.NimAdd, ref data)) return;

        _ends = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _ends.Tick += (_, _) => End();
        _ends.Start();
    }

    private void End()
    {
        if (_ends is null) return;
        _ends.Stop();
        _ends = null;

        var data = Data();
        NativeMethods.ShellNotifyIcon(NativeMethods.NimDelete, ref data);
    }

    private NativeMethods.NotifyIconData Data()
    {
        _window ??= new BareWindow(NativeMethods.WsExToolWindow, NativeMethods.WsPopup, 0, 0, 0, 0, (_, _, _) => null);

        return new NativeMethods.NotifyIconData
        {
            Size = Marshal.SizeOf<NativeMethods.NotifyIconData>(),
            Window = _window.Handle,
            Id = 1,
            Tip = "",
            Info = "",
            InfoTitle = "",
        };
    }

    public void Dispose()
    {
        End();
        _window?.Dispose();
        _window = null;
    }
}