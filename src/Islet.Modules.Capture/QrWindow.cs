// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;
using Islet.Modules.Capture.Qr;

namespace Islet.Modules.Capture;

/// <summary>
/// What a QR code says, in full, and on the clipboard. There is no button that opens it:
/// a code hides where it leads, and reading the address first is the point of this.
/// </summary>
internal sealed class QrWindow : Window
{
    private readonly StackPanel _found = new();
    private readonly TextBlock _status;

    internal QrWindow(Pixels picture)
    {
        Title = "QR code";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 640;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Look.Dress(this);
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);

        _status = Look.Spoken("Looking for a QR code…", "Ink");

        var close = Look.Button("Close", Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, Space.Lg, 0, 0);
        close.IsCancel = true;

        var root = new DockPanel { Margin = new Thickness(Space.Lg) };
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(_status);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = _found, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };

        Loaded += async (_, _) =>
        {
            close.Focus();
            var texts = await Task.Run(() => QrReader.Read(picture)).ConfigureAwait(true);
            if (IsLoaded) Fill(texts);
        };
    }

    internal string Status => _status.Text;

    private void Fill(IReadOnlyList<string> texts)
    {
        if (texts.Count == 0)
        {
            Look.Say(_status, "No QR code could be read here. Include all of it, with a little space round it, and make it larger on the screen if it is very small.");
            return;
        }

        var copied = ClipboardCopy.Put(texts[0]);
        var what = LooksLikeAddress(texts[0]) ? "The address" : "The text";
        Look.Say(_status, !copied ? "Found. The clipboard is busy, so use Copy."
            : texts.Count == 1 ? $"{what} is copied. Islet does not open it."
            : string.Create(CultureInfo.CurrentCulture, $"{texts.Count} codes. The first is copied."));

        foreach (var text in texts)
        {
            var box = new TextBox
            {
                Text = Plain(text),
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(Space.Sm),
                Margin = new Thickness(0, Space.Md, 0, Space.Sm),
            };
            box.SetResourceReference(BackgroundProperty, "Sunken");
            box.SetResourceReference(ForegroundProperty, "Ink");
            box.SetResourceReference(BorderBrushProperty, "Line");
            AutomationProperties.SetName(box, LooksLikeAddress(text) ? "The full address" : "What the code says");
            _found.Children.Add(box);

            if (Plain(text) != text)
                _found.Children.Add(Look.Text("It has characters in it that cannot be seen. They are shown here as codes in brackets.", "Warn", TypeScale.Caption));

            var copy = Look.Button("Copy", () =>
            {
                _status.Text = string.Empty;
                Look.Say(_status, ClipboardCopy.Put(text) ? "Copied." : "The clipboard is busy. Try again.");
            }, texts.Count == 1 ? "Copy it again" : "Copy this one");
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            _found.Children.Add(copy);
        }
    }

    internal static bool LooksLikeAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" or "HTTP" or "HTTPS";

    /// <summary>
    /// Characters that take up no room, or turn the direction of the ones after them, can make
    /// one address look like another. Shown as what they are.
    /// </summary>
    internal static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            var hidden = char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control && c is not ('\r' or '\n' or '\t');
            if (hidden) plain.Append(CultureInfo.InvariantCulture, $"[U+{(int)c:X4}]");
            else plain.Append(c);
        }

        return plain.ToString();
    }
}
