// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.Desk;

/// <summary>
/// A window with nothing in it, for the two jobs here that need a window and no more:
/// sitting in a screen corner, and owning tray icons.
///
/// Not <c>HwndSource</c>, which takes the layered style off any window whose drawing it
/// is not doing itself, and the corners need that style to be invisible.
///
/// Create and dispose on the same thread, and that thread has to be pumping messages.
/// In Islet both are the UI thread.
/// </summary>
internal sealed class BareWindow : IDisposable
{
    private const string ClassName = "Islet.Desk";

    /// <summary>Returns null to let Windows do whatever it does by default.</summary>
    internal delegate IntPtr? Handler(uint message, IntPtr wParam, IntPtr lParam);

    // Held for the life of the process. Handed only to Windows, the garbage collector
    // would take it and the next message would land in freed memory.
    private static readonly NativeMethods.WndProc Procedure = OnMessage;
    private static readonly Dictionary<IntPtr, Handler> Handlers = [];
    private static bool _registered;

    internal IntPtr Handle { get; private set; }

    internal BareWindow(uint exStyle, uint style, int x, int y, int width, int height, Handler handler)
    {
        Register();

        Handle = NativeMethods.CreateWindowEx(exStyle, ClassName, "", style, x, y, width, height,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(IntPtr.Zero), IntPtr.Zero);

        if (Handle == IntPtr.Zero)
            throw new InvalidOperationException($"Windows would not create a window (error {Marshal.GetLastPInvokeError()}).");

        lock (Handlers) Handlers[Handle] = handler;
    }

    private static void Register()
    {
        lock (Handlers)
        {
            if (_registered) return;

            // Leaked on purpose: a window class keeps the pointer, and there is one of these.
            var definition = new NativeMethods.WndClassEx
            {
                Size = (uint)Marshal.SizeOf<NativeMethods.WndClassEx>(),
                WndProc = Marshal.GetFunctionPointerForDelegate(Procedure),
                Instance = NativeMethods.GetModuleHandle(IntPtr.Zero),
                ClassName = Marshal.StringToHGlobalUni(ClassName),
            };

            if (NativeMethods.RegisterClassEx(definition) == 0)
                throw new InvalidOperationException($"Windows would not register a window class (error {Marshal.GetLastPInvokeError()}).");

            _registered = true;
        }
    }

    private static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            Handler? handler;
            lock (Handlers) Handlers.TryGetValue(hwnd, out handler);

            if (handler?.Invoke(message, wParam, lParam) is { } answer) return answer;
        }
        catch (Exception ex)
        {
            // An exception that crosses back into Windows ends the process without a word.
            Log.Write($"desk: a window message went wrong ({ex.GetType().Name}: {ex.Message})");
        }

        return NativeMethods.DefWindowProc(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (Handle == IntPtr.Zero) return;

        lock (Handlers) Handlers.Remove(Handle);
        NativeMethods.DestroyWindow(Handle);
        Handle = IntPtr.Zero;
    }
}
