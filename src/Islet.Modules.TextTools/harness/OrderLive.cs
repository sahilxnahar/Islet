// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Modules.Clipboard;

namespace Islet.Modules.TextTools.Harness;

/// <summary>
/// Pasting in order into real windows, by the real shortcuts. The copies are handed in, and
/// what is put on the clipboard is marked to be left out of histories, so that none of this
/// ends up in the clipboard history of the person whose computer it is. For the same reason
/// the module does not listen to the clipboard here. Its checks do that, on one of their own.
/// </summary>
internal static partial class Program
{
    private const ushort Shift = 0xA0, Control = 0xA2, Alt = 0xA4, V = 0x56;

    private static bool NoKeyIsDown() =>
        GetAsyncKeyState(0x10) >= 0 && GetAsyncKeyState(0x11) >= 0 && GetAsyncKeyState(0x12) >= 0 && GetAsyncKeyState(V) >= 0;

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    private static ClipboardModule OrderModule()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        Paster.Place = static (entry, _) => new Pc().Swap(new Kept([(13, Encoding.Unicode.GetBytes(entry.Text + "\0"))], []), out string? _);
        var module = new ClipboardModule();
        var options = new ClipboardOptions { PasteInOrder = true };
        var store = new ClipboardStore(options);
        foreach (var (name, value) in new (string, object)[] { ("_options", options), ("_store", store), ("_watcher", new ClipboardWatcher(options, store)) })
            typeof(ClipboardModule).GetField(name, Hidden)!.SetValue(module, value);
        typeof(ClipboardModule).GetMethod("RefreshOrder", Hidden)!.Invoke(module, null);
        return module;
    }

    private static void Collect(PasteOrder order, params string[] things)
    {
        order.Cancel();
        order.Toggle();
        foreach (var thing in things) order.Take(new ClipboardEntry { Text = thing });
    }

    /// <summary>What paste in order costs while nobody uses it, and with ten short copies waiting.</summary>
    private static void OrderIdle()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        LoadTheme(app, light: false);
        ShortcutRegistry.Shared.Add(new ShortcutAction("harness.any", "Tools", "Any", default), static () => { });

        // The first window of a program loads the graphics driver, and Islet has always had one by then.
        var first = new Window { ShowActivated = false, ShowInTaskbar = false, Width = 200, Height = 100, Left = 0, Top = 0, Title = "Islet harness" };
        first.Show();
        Wait(12);
        Console.WriteLine($"  before:                       {Cost()}");
        using var module = OrderModule();
        Wait(12);
        Console.WriteLine($"  switched on:                  {Cost()}");
        Collect(module.Order!, [.. Enumerable.Range(1, 10).Select(static n => $"copy {n}")]);
        Wait(10);
        Console.WriteLine($"  ten copies waiting:           {Cost()}");
        module.Order!.Cancel();
        Wait(10);
        Console.WriteLine($"  cancelled:                    {Cost()}");
        first.Close();
    }

    private static void OrderLive()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        LoadTheme(app, light: false);
        using var module = OrderModule();
        var order = module.Order!;
        var bindings = ShortcutRegistry.Shared.Bindings.Where(static b => b.Action.Id.StartsWith("clipboard.", StringComparison.Ordinal)).ToList();
        Check("Windows gives it both shortcuts", bindings.Count(static b => b.IsLive) == 2, string.Join(", ", bindings.Select(static b => $"{b.Current} {b.Outcome}")));

        foreach (var kind in (string[])["new", "old", "old-rich"])
        {
            using var window = new TestWindow(kind);
            window.Text = "";
            if (!Ready(window)) return;
            Collect(order, "one ", "दो ", "three ", "four ");
            Wait(0.2);
            Check($"{kind}: the control is there, and the window has the keyboard", app.Windows.OfType<PasteOrderNotice>().Any(static n => n.IsVisible) && GetForegroundWindow() == window.Handle);

            if (!Tap(window, 4)) return;
            Until(() => order.Ended);
            Wait(0.3);
            Check($"{kind}: Ctrl, Alt and Shift held and V tapped four times pastes the four in order, and types nothing", window.Text.TrimEnd('\n') == "one दो three four ", window.Text);
            Check($"{kind}: no key is left down", NoKeyIsDown());
        }

        using (var window = new TestWindow("new"))
        {
            window.Text = "";
            if (!Ready(window)) return;

            // The way a keyboard does it: the same key down again and again.
            Collect(order, "a ", "b ", "c ", "d ");
            Wait(0.1);
            Send((Control, 0), (Alt, 0), (Shift, 0), (V, 0));
            for (var i = 0; i < 40; i++)
            {
                Wait(i == 0 ? 0.4 : 0.02);
                if (GetForegroundWindow() == window.Handle) Send((V, 0));
            }

            Send((V, 2), (Shift, 2), (Alt, 2), (Control, 2));
            Wait(0.8);
            Check("V held down for a second is one paste", window.Text == "a " && order.Left == 3, $"{window.Text}, {order.Left} left");

            _ = GetCursorPos(out var mouse);
            var notice = app.Windows.OfType<PasteOrderNotice>().Single();
            ClickOn(notice, 0);
            Check("a click on Paste next pastes, and the window still has the keyboard", window.Text == "a b " && GetForegroundWindow() == window.Handle, window.Text);
            ClickOn(notice, 2);
            Check("a click on Back one goes back", order.Left == 3);
            ClickOn(notice, 1);
            _ = SetCursorPos(mouse.X, mouse.Y);
            Check("a click on Paste all pastes what is left on lines of its own", window.Text == "a b b \nc \nd ", window.Text);
            Wait(PasteOrder.Linger.TotalSeconds + 0.5);
            Check("and then the control goes by itself", !order.IsOn && !app.Windows.OfType<PasteOrderNotice>().Any());
            if (!Press(window, Control, Alt, Shift, V)) return;
            Wait(0.3);
            Check("with nothing collected the shortcut does nothing", window.Text == "a b b \nc \nd ", window.Text);
            if (!Press(window, Control, Alt, Shift, 0x43)) return;
            Wait(0.3);
            Check("Ctrl+Alt+Shift+C begins to collect", order.Collecting);
        }

        module.Stop();
        Check("switched off, its shortcuts and its control are gone", !app.Windows.OfType<PasteOrderNotice>().Any() && !ShortcutRegistry.Shared.Bindings.Any(static b => b.Action.Id.StartsWith("clipboard.", StringComparison.Ordinal)));

        static void ClickOn(PasteOrderNotice notice, int which)
        {
            var button = Below(notice).OfType<Button>().ElementAt(which);
            var at = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            Click((int)at.X, (int)at.Y);
            Wait(0.5);
        }
    }

    /// <summary>The way somebody in a hurry does it: three keys held, and the last one tapped ten times a second.</summary>
    private static bool Tap(TestWindow window, int times) => Tap(window.Handle, times);

    private static bool Tap(IntPtr window, int times)
    {
        for (var i = 0; i < times; i++)
        {
            if (GetForegroundWindow() != window)
            {
                Send((Shift, 2), (Alt, 2), (Control, 2));
                Check("the test window is in front", false, "no key was pressed");
                return false;
            }

            if (i == 0) Send((Control, 0), (Alt, 0), (Shift, 0));
            Send((V, 0));
            Wait(0.05);
            Send((V, 2));
            Wait(0.05);
        }

        Send((Shift, 2), (Alt, 2), (Control, 2));
        return true;
    }

    /// <summary>A browser reads the clipboard in its own time, in another program than the one with the window.</summary>
    private static void OrderInEdge()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        LoadTheme(app, light: true);
        using var module = OrderModule();
        var order = module.Order!;
        InEdge("<!doctype html><meta charset=utf-8><title>harness</title><textarea id=t style='width:90%;height:120px;font-size:18px'></textarea><script>t.oninput=()=>document.title='harness '+t.value.replace(/\\n/g,'/');t.focus()</script>", (edge, window) =>
        {
            for (var round = 1; round <= 3; round++)
            {
                Collect(order, "a", "b", "c", "d", "e.");
                Wait(0.1);
                if (!Tap(window, 5)) return;
                Until(() => order.Ended);
                Wait(0.5);
                edge.Refresh();
                Check($"a field in a page, round {round}: five quick taps, each one once and in order", edge.MainWindowTitle == "harness " + string.Concat(Enumerable.Repeat("abcde.", round)), edge.MainWindowTitle);
            }

            Collect(order, "x", "y");
            order.All(window);
            Until(() => order.Ended);
            Wait(0.5);
            edge.Refresh();
            Check("and all in one go", edge.MainWindowTitle.EndsWith("x/y", StringComparison.Ordinal), edge.MainWindowTitle);
        });
        module.Stop();
    }

    private static void OrderPictures(string folder, string name)
    {
        using var module = OrderModule();
        var order = module.Order!;
        order.Toggle();
        Draw("start");
        Collect(order, "one", "two", "three");
        Draw("collecting");
        order.LeaveOut(isPrivate: true);
        Draw("leftout");
        order.Next(IntPtr.Zero);
        Draw("trouble");
        order.Cancel();
        Picture(new ClipboardSettingsView(new ClipboardOptions { PasteInOrder = true }, static () => { }, static () => { }, static () => { }, static () => false), 760, Path.Combine(folder, $"order-page-{name}.png"));
        module.Stop();

        void Draw(string what)
        {
            var notice = new PasteOrderNotice(order, static () => "Ctrl+Alt+Shift+V", static _ => { });
            var content = (FrameworkElement)notice.Content;
            notice.Content = null;
            Picture(content, 412, Path.Combine(folder, $"order-{what}-{name}.png"));
            notice.Close();
        }
    }
}
