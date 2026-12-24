// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows.Threading;

namespace Islet.Modules.Desk.Harness;

/// <summary>
/// Somebody else's program, as far as the module can tell: a window in a process of its
/// own, which does what it is told down a pipe. Nothing anybody owns is ever hidden here.
/// </summary>
internal sealed class Victim : IDisposable
{
    private const uint Framed = 0x00CF0000;

    private readonly Process _process;

    internal IntPtr Window { get; }

    internal Victim(string kind = "plain")
    {
        _process = Start($"victim {kind}");
        Window = IntPtr.Parse(_process.StandardOutput.ReadLine() ?? "0", CultureInfo.InvariantCulture);
    }

    internal static Process Start(string arguments) => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, arguments)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
    })!;

    internal void Tell(string what)
    {
        _process.StandardInput.WriteLine(what);
        _process.StandardInput.Flush();
    }

    internal void Kill()
    {
        _process.Kill();
        _process.WaitForExit();
    }

    public void Dispose()
    {
        if (!_process.HasExited) Kill();
        _process.Dispose();
    }

    // ---- the other side of the pipe ----

    internal static int Run(string kind)
    {
        // Off to one side and small, and never given the keyboard by itself.
        var window = Make(120, 120, IntPtr.Zero);
        var shown = kind == "maximised" ? 3 : NativeMethods.SwShowNoActivate;
        NativeMethods.ShowWindow(window.Handle, shown);

        using var second = kind is "dialog" or "palette" ? Make(180, 180, window.Handle) : null;
        if (second is not null) NativeMethods.ShowWindow(second.Handle, NativeMethods.SwShowNoActivate);

        Console.WriteLine((kind == "dialog" ? second! : window).Handle.ToInt64().ToString(CultureInfo.InvariantCulture));

        var dispatcher = Dispatcher.CurrentDispatcher;
        var orders = new Thread(() =>
        {
            while (Console.ReadLine() is { } order)
            {
                dispatcher.BeginInvoke(() =>
                {
                    if (order == "show") NativeMethods.ShowWindow(window.Handle, NativeMethods.SwShowNoActivate);
                    if (order == "close") window.Dispose();
                    if (order.StartsWith("hang ", StringComparison.Ordinal)) Thread.Sleep(int.Parse(order[5..], CultureInfo.InvariantCulture));
                });
            }

            // Whoever opened this has gone, and it must not be left behind.
            Environment.Exit(0);
        }) { IsBackground = true };
        orders.Start();

        Dispatcher.Run();
        return 0;
    }

    private static BareWindow Make(int x, int y, IntPtr owner)
    {
        var window = new BareWindow(0, Framed, x, y, 320, 200, (_, _, _) => null);
        NativeMethods.PostMessage(window.Handle, 0, IntPtr.Zero, IntPtr.Zero);
        Live.SetWindowText(window.Handle, "Islet desk trial");
        if (owner != IntPtr.Zero) Live.SetOwner(window.Handle, owner);
        return window;
    }
}
