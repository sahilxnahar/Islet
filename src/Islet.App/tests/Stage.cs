// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Islet.Core;

namespace Islet.App.Tests;

/// <summary>The application the checks run in, its palettes, and its windows, which nobody sees.</summary>
internal static class Stage
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private static readonly ResourceDictionary Slot = [];

    internal static readonly string[] Everyday = ["Dark", "Light"];

    /// <summary>
    /// The four contrast themes Windows 11 comes with, by the colours they set. Written
    /// down here, because the only way to ask Windows for them is to switch one on, and
    /// that is somebody's screen.
    /// </summary>
    internal static readonly Dictionary<string, Dictionary<string, Color>> Contrasts = new()
    {
        ["Aquatic"] = Theme("202020", "FFFFFF", "FFFFFF", "A6A6A6", "8EE3F0", "263B50", "75E9FC", "FFFF00"),
        ["Desert"] = Theme("FFFAEF", "3D3D3D", "202020", "676767", "903909", "FFF5E3", "1C5E75", "808080"),
        ["Dusk"] = Theme("2D3236", "FFFFFF", "B6F6F0", "A6A6A6", "A1BFDE", "212D3B", "70EBDE", "FFFF00"),
        ["Night sky"] = Theme("000000", "FFFFFF", "FFEE32", "A6A6A6", "D6B4FD", "2B2B2B", "8080FF", "FFFF00"),
    };

    private static Dictionary<string, Color> Theme(
        string window, string text, string buttonText, string gray, string highlight, string highlightText, string hot, string border) => new()
    {
        ["WindowColor"] = Hex(window), ["ControlColor"] = Hex(window), ["WindowTextColor"] = Hex(text),
        ["ControlTextColor"] = Hex(buttonText), ["GrayTextColor"] = Hex(gray), ["HighlightColor"] = Hex(highlight),
        ["HighlightTextColor"] = Hex(highlightText), ["HotTrackColor"] = Hex(hot), ["ActiveBorderColor"] = Hex(border),
        ["ControlDarkColor"] = Hex("808080"),
    };

    private static Color Hex(string rgb) => (Color)ColorConverter.ConvertFromString("#" + rgb);

    internal static string Source { get; } = Path.GetFullPath(Path.Combine(Here(), ".."));

    private static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    internal static void Open()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Use("Dark");
        app.Resources.MergedDictionaries.Add(Slot);
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Islet;component/Theme.xaml") });
    }

    /// <summary>Exchanges the palette, as Islet does. Windows' own setting is not read and not touched.</summary>
    internal static void Use(string palette)
    {
        Slot.MergedDictionaries.Clear();
        Slot.MergedDictionaries.Add(Palette(palette));
        DarkTitleBar.Dark = palette != "Light";
    }

    internal static ResourceDictionary Palette(string name)
    {
        if (!Contrasts.TryGetValue(name, out var colours))
            return new ResourceDictionary { Source = new Uri($"pack://application:,,,/Islet;component/Theme.{name}.xaml") };

        // The palette asks Windows for its colours as it is read, so they are put in first.
        var text = File.ReadAllText(Path.Combine(Source, "Theme.HighContrast.xaml"));
        text = Regex.Replace(text, @"\{x:Static SystemColors\.(\w+)\}", m => colours[m.Groups[1].Value].ToString(System.Globalization.CultureInfo.InvariantCulture));
        return (ResourceDictionary)XamlReader.Parse(text);
    }

    /// <summary>Shows a window that Windows keeps off the screen, out of the taskbar and away from the keyboard.</summary>
    internal static T Show<T>(T window) where T : Window
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.SourceInitialized += (_, _) =>
        {
            const int Cloak = 13;
            var on = 1;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, Cloak, ref on, sizeof(int));
        };
        window.Show();
        Settle();
        return window;
    }

    /// <summary>Until there is nothing left to lay out or draw.</summary>
    internal static void Settle()
    {
        for (var i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    internal static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    internal static void Save(Window what, string file, double scale)
    {
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(what.ActualWidth * scale), (int)Math.Ceiling(what.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(what);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var to = File.Create(file);
        png.Save(to);
    }

    internal static IEnumerable<T> Under<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Under<T>(child)) yield return deeper;
        }
    }
}

/// <summary>A module that does nothing but say whether it is running.</summary>
internal class Pretend(string id, string name, bool on = false, bool available = true) : IModule
{
    public string Id => id;

    public string Name => name;

    public string Description => $"What {name} does. And how it does it.";

    public bool EnabledByDefault => on;

    public bool IsAvailable => available;

    public string? UnavailableReason => available ? null : "Needs something this one has not got.";

    internal bool Fails { get; init; }

    internal int Starts { get; private set; }

    public void Start()
    {
        Starts++;
        if (Fails) throw new InvalidOperationException("It was made to fail.");
    }

    public void Stop()
    {
    }
}

/// <summary>One that also has something to offer, which the check decides.</summary>
internal sealed class PretendOffering(string id, string name, Func<IEnumerable<ModuleCommand>> commands) : Pretend(id, name), IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands() => commands();
}
