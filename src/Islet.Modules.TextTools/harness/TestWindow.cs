// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Islet.Modules.TextTools.Harness;

/// <summary>A window in a process of its own, that says over a pipe what is in it. It is the only thing the harness ever types into.</summary>
internal sealed class TestWindow : IDisposable
{
    private readonly Process _process;

    internal TestWindow(string kind)
    {
        _process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["window", kind])
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false), CreateNoWindow = true,
        })!;
        Handle = nint.Parse(_process.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);
    }

    internal IntPtr Handle { get; }

    internal string Text
    {
        get => Ask("read").Replace("\r", "", StringComparison.Ordinal);
        set => Ask("write " + value.Replace("\n", "\\n", StringComparison.Ordinal));
    }

    internal void Front() => Ask("front");

    internal void Select(int from, int length) => Ask($"select {from} {length}");

    /// <summary>The middle of a letter on the screen, in pixels.</summary>
    internal (int X, int Y) Spot(int at)
    {
        var said = Ask($"spot {at}").Split(' ');
        return (int.Parse(said[0], CultureInfo.InvariantCulture), int.Parse(said[1], CultureInfo.InvariantCulture));
    }

    private string Ask(string what)
    {
        _process.StandardInput.WriteLine(what);
        return _process.StandardOutput.ReadLine()!.Replace("\\n", "\n", StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (!_process.HasExited) _process.Kill();
        _process.WaitForExit();
        _process.Dispose();
    }

    /// <summary>One kind of field, and how to look into it.</summary>
    private sealed record Kind(Func<string> Read, Action<string> Write, Action<int, int> Select, Func<int, (double X, double Y)> Spot, Action Focus, IntPtr Handle);

    internal static int Run(string kind)
    {
        Console.OutputEncoding = Console.InputEncoding = new UTF8Encoding(false);
        var dispatcher = Dispatcher.CurrentDispatcher;
        var made = kind.StartsWith("old", StringComparison.Ordinal) || kind == "silent" ? Older(kind) : Newer(kind);
        Console.WriteLine(made.Handle.ToString(CultureInfo.InvariantCulture));
        new Thread(() =>
        {
            while (Console.ReadLine() is { } line) Console.WriteLine(dispatcher.Invoke(() => Answer(line), DispatcherPriority.ContextIdle));
            dispatcher.InvokeShutdown();
        }) { IsBackground = true }.Start();
        Dispatcher.Run();
        return 0;

        string Answer(string line)
        {
            var words = line.Split(' ', 3);
            switch (words[0])
            {
                case "read": return made.Read().Replace("\r", "", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
                case "write": made.Write(line[6..].Replace("\\n", "\r\n", StringComparison.Ordinal)); break;
                case "select": made.Select(int.Parse(words[1], CultureInfo.InvariantCulture), int.Parse(words[2], CultureInfo.InvariantCulture)); break;
                case "spot":
                    var (x, y) = made.Spot(int.Parse(words[1], CultureInfo.InvariantCulture));
                    return string.Create(CultureInfo.InvariantCulture, $"{(int)x} {(int)y}");
                case "front":
                    Program.ToFront(made.Handle);
                    made.Focus();
                    break;
            }

            return "";
        }
    }

    private static Kind Older(string kind)
    {
        Forms.Control field = kind switch
        {
            "old-rich" => new Forms.RichTextBox { HideSelection = false },
            "silent" => new Silent(),
            _ => new Forms.TextBox { Multiline = kind == "old", UseSystemPasswordChar = kind == "old-password", MaxLength = 0, HideSelection = false },
        };
        field.Dock = Forms.DockStyle.Fill;
        var form = new Forms.Form { Text = "Islet text tools test window", Width = 700, Height = 300, StartPosition = Forms.FormStartPosition.CenterScreen, TopMost = true, Controls = { field } };
        form.Show();
        return new Kind(() => field.Text, text => field.Text = text, (from, length) =>
        {
            if (field is Forms.TextBoxBase box) box.Select(from, length);
            else ((Silent)field).Choose(from, length);
        }, at =>
        {
            var spot = field.PointToScreen(((Forms.TextBoxBase)field).GetPositionFromCharIndex(at));
            return (spot.X + 3, spot.Y + 8);
        }, () => (_, _) = (form.Focus(), field.Focus()), form.Handle);
    }

    /// <summary>A field that draws its own text and says nothing to a program that asks, as many do.</summary>
    private sealed class Silent : Forms.Control
    {
        private readonly Stack<string> _undo = new();

        private (int From, int Length) _chosen;

        internal void Choose(int from, int length) => _chosen = (from, length);

        internal Silent() => SetStyle(Forms.ControlStyles.Selectable | Forms.ControlStyles.UserPaint, true);

        protected override void OnPaint(Forms.PaintEventArgs e) => e.Graphics.DrawString(Text, Font, System.Drawing.Brushes.Black, ClientRectangle);

        protected override void OnKeyDown(Forms.KeyEventArgs e)
        {
            switch (e.KeyData)
            {
                case Forms.Keys.Control | Forms.Keys.Insert when _chosen.Length > 0:
                    Forms.Clipboard.SetText(Text.Substring(_chosen.From, _chosen.Length));
                    break;
                case Forms.Keys.Control | Forms.Keys.V when Forms.Clipboard.ContainsText():
                    _undo.Push(Text);
                    Text = string.Concat(Text.AsSpan(0, _chosen.From), Forms.Clipboard.GetText(), Text.AsSpan(_chosen.From + _chosen.Length));
                    _chosen = (_chosen.From, 0);
                    Invalidate();
                    break;
                case Forms.Keys.Control | Forms.Keys.Z when _undo.Count > 0:
                    Text = _undo.Pop();
                    Invalidate();
                    break;
            }
        }
    }

    private static Kind Newer(string kind)
    {
        var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 16, IsReadOnly = kind == "readonly", IsReadOnlyCaretVisible = true, IsInactiveSelectionHighlightEnabled = true };
        var secret = new PasswordBox();
        var rich = new RichTextBox { FontSize = 16, IsInactiveSelectionHighlightEnabled = true };
        Control used = kind switch
        {
            "password" => secret,
            "rich" => rich,
            _ => box,
        };
        var window = new Window { Title = "Islet text tools test window", Width = 560, Height = 260, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, Content = used };
        window.Show();
        Func<string> read = () => kind switch
        {
            "password" => secret.Password,
            "rich" => new TextRange(rich.Document.ContentStart, rich.Document.ContentEnd).Text.TrimEnd('\r', '\n'),
            _ => box.Text,
        };
        return new Kind(read, text =>
        {
            if (kind == "password") secret.Password = text;
            box.Text = text;
            rich.Document = new FlowDocument(new Paragraph(new Run(text)));
        }, (from, length) =>
        {
            box.Select(from, length);
            secret.SelectAll();
            var start = rich.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            rich.Selection.Select(start.GetPositionAtOffset(from)!, start.GetPositionAtOffset(from + length)!);
        }, at =>
        {
            var place = box.GetRectFromCharacterIndex(at);
            var spot = box.PointToScreen(new Point(place.X + 2, place.Y + (place.Height / 2)));
            return (spot.X, spot.Y);
        }, () => (_, _) = (window.Activate(), used.Focus()), new WindowInteropHelper(window).Handle);
    }
}
