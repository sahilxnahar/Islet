// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Islet.Modules.Network.Harness;

/// <summary>
/// <c>--dump</c> prints what the radio and the adapter tables say, so the P/Invoke can be
/// checked against a machine rather than against a header file.
///
/// <para><b>It masks as it prints.</b> The network name, the access point's address and
/// every IP address are reduced to their shape — a length, a family, whether the value was
/// there at all. That is on purpose: the output of this program ends up in notes and in
/// reports, and the one thing that must never be written down is where this laptop is.</para>
///
/// <para>With no switches it opens the page in a window, which is how it was looked at in
/// both themes before the module was registered in App.xaml.cs — a file several sessions
/// are editing at once, and not a thing to touch for a look.</para>
///
/// <para>   --dump             print what the radio and the tables say, masked
///   --shot &lt;path&gt;      render the window to a PNG and exit
///   --scroll &lt;n&gt;       scroll down n pixels before the picture is taken
///   --light            use the light palette instead of the dark one
///   --height &lt;n&gt;      window height, for a taller picture</para>
///
/// <para>Nothing here sends a packet. Opening the page does not run the speed test; that
/// needs the button, in the harness exactly as in the app.</para>
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (Array.IndexOf(args, "--dump") >= 0) return Dump();
        if (Array.IndexOf(args, "--speed") >= 0) return Speed();

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        LoadTheme(app, Array.IndexOf(args, "--light") >= 0);

        var module = new NetworkModule();
        module.Start();

        var shot = ArgValue(args, "--shot");
        var settings = Array.IndexOf(args, "--settings") >= 0;

        app.Startup += (_, _) =>
        {
            var view = (FrameworkElement)(settings ? module.CreateSettingsView() : module.CreateWorkspaceView());

            var window = new Window
            {
                Title = "Islet — Connection (harness)",
                Width = 820,
                Height = int.TryParse(ArgValue(args, "--height"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var tall) ? tall : 980,
                Content = new Border { Padding = new Thickness(22), Child = view },
            };

            window.SetResourceReference(Control.BackgroundProperty, "Bg");
            app.MainWindow = window;
            window.Show();

            if (shot is null) return;

            // One idle pass, so the layout has run before the picture is taken.
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                Interval = TimeSpan.FromMilliseconds(600),
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();

                if (int.TryParse(ArgValue(args, "--scroll"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var down)
                    && FindScroller(view) is { } scroller)
                {
                    scroller.ScrollToVerticalOffset(down);
                    scroller.UpdateLayout();
                }

                Shoot(window, shot);
                app.Shutdown();
            };
            timer.Start();
        };

        return app.Run();
    }

    /// <summary>The page's own scroller, so a picture can be taken of its lower half.</summary>
    private static ScrollViewer? FindScroller(DependencyObject root)
    {
        if (root is ScrollViewer found) return found;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindScroller(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        }

        return null;
    }

    private static void Shoot(Window window, string path)
    {
        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);
        if (width <= 0 || height <= 0) return;

        var bitmap = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
        using var file = File.Create(path);
        encoder.Save(file);

        Console.WriteLine($"wrote {path}");
    }

    private static void LoadTheme(Application app, bool light)
    {
        var folder = FindThemeFolder();
        if (folder is null)
        {
            Console.Error.WriteLine("could not find Theme.xaml; the window will be unstyled");
            return;
        }

        foreach (var name in new[] { light ? "Theme.Light.xaml" : "Theme.Dark.xaml", "Theme.xaml" })
        {
            using var stream = File.OpenRead(Path.Combine(folder, name));
            if (XamlReader.Load(stream) is ResourceDictionary dictionary)
            {
                app.Resources.MergedDictionaries.Add(dictionary);
            }
        }
    }

    private static string? FindThemeFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Islet.App");
            if (File.Exists(Path.Combine(candidate, "Theme.xaml"))) return candidate;

            directory = directory.Parent;
        }

        return null;
    }

    private static string? ArgValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static int Dump()
    {
        var details = Connection.Read();

        Console.WriteLine("— the connection —");
        Console.WriteLine($"kind            {details.Kind}");
        Console.WriteLine($"adapter         {Shape(details.AdapterDescription)}");
        Console.WriteLine($"up              {details.IsUp}");
        Console.WriteLine($"link speed      {details.LinkSpeedBitsPerSecond}");
        Console.WriteLine($"IPv4            {details.IPv4.Count} address(es), {Family(details.IPv4)}");
        Console.WriteLine($"IPv6            {details.IPv6.Count} address(es)");
        Console.WriteLine($"gateways        {details.Gateways.Count}");
        Console.WriteLine($"DNS             {details.DnsServers.Count}");
        Console.WriteLine($"DHCP            {details.DhcpEnabled}");

        var wifi = details.Wireless;
        Console.WriteLine();
        Console.WriteLine("— the radio —");

        if (wifi is null)
        {
            Console.WriteLine("nothing (no Wi-Fi adapter, or not associated)");
            return 0;
        }

        Console.WriteLine($"name            {Shape(wifi.NetworkName)}");
        Console.WriteLine($"access point    {(wifi.AccessPoint is null ? "withheld or absent" : "present")}");
        Console.WriteLine($"signal          {Wifi.Signal(wifi.Signal)}");
        Console.WriteLine($"dBm             measured {wifi.Rssi?.ToString(CultureInfo.InvariantCulture) ?? "none"}, estimated {Wifi.DecibelMilliwatts(wifi.Signal)}");
        Console.WriteLine($"channel         {wifi.Channel}");
        Console.WriteLine($"centre          {wifi.CentreKilohertz?.ToString(CultureInfo.InvariantCulture) ?? "not reported"} kHz");
        Console.WriteLine($"band            {wifi.Band ?? "unknown"}{(wifi.BandIsCertain ? "" : " (inferred)")}");
        Console.WriteLine($"radio           {Wifi.PhyType(wifi.PhyType)}");
        Console.WriteLine($"security        {Wifi.Security(wifi.AuthAlgorithm, wifi.Secured)}");
        Console.WriteLine($"cipher          {Wifi.Cipher(wifi.CipherAlgorithm)}");
        Console.WriteLine($"receive         {Wifi.LinkRate(wifi.ReceiveKbps) ?? "not reported"}");
        Console.WriteLine($"transmit        {Wifi.LinkRate(wifi.TransmitKbps) ?? "not reported"}");
        Console.WriteLine($"location        {(Wireless.LocationIsAllowed() ? "allowed" : "not allowed")}");
        Console.WriteLine($"withheld note   {Wireless.NameWithheld(wifi.NetworkName, true, Wireless.LocationIsAllowed()) ?? "(none — there is a name)"}");

        return 0;
    }

    /// <summary>
    /// The real speed test, once, against the real host. The only thing in this program
    /// that sends anything, which is why it needs its own switch and prints what it is
    /// about to contact before it does it.
    /// </summary>
    private static int Speed()
    {
        Console.WriteLine(Wording.Promise(SpeedTest.Host, SpeedTest.BudgetBytes));
        Console.WriteLine();

        var result = SpeedTest
            .RunAsync(stage => Console.WriteLine($"  {Wording.Stage(stage)}"), System.Threading.CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        Console.WriteLine();
        Console.WriteLine($"down      {Wording.Mbps(result.DownMbps)}");
        Console.WriteLine($"up        {Wording.Mbps(result.UpMbps)}");
        Console.WriteLine($"delay     {Wording.Milliseconds(result.LatencyMs)}");
        Console.WriteLine($"jitter    {Wording.Milliseconds(result.JitterMs)}");
        Console.WriteLine($"spent     {Wording.Used(result.BytesUsed)}");

        // Nothing is saved: this is a proof that the legs work, not a run the user asked for.
        return 0;
    }

    /// <summary>A length, never the value.</summary>
    private static string Shape(string? value) =>
        string.IsNullOrEmpty(value)
            ? "empty"
            : string.Create(CultureInfo.InvariantCulture, $"present, {value.Length} characters");

    private static string Family(System.Collections.Generic.IReadOnlyList<string> addresses)
    {
        if (addresses.Count == 0) return "none";

        var first = addresses[0];
        var private_ = first.StartsWith("10.", StringComparison.Ordinal)
                       || first.StartsWith("192.168.", StringComparison.Ordinal)
                       || first.StartsWith("172.", StringComparison.Ordinal);

        return private_ ? "private range" : "not a private range";
    }
}
