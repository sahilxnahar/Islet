// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Windows;
using Islet.Core;

namespace Islet.App;

/// <summary>
/// What is listening on which port, and a way to stop it.
///
/// "Port 3000 is already in use" costs a developer a `netstat -ano`, a pid read out
/// of a wall of text, and a second lookup to find out whose it is. Islet.Core has
/// answered that question since it was written; until now nothing asked.
/// </summary>
public partial class PortsWindow : Window
{
    private sealed record PortRow(int Port, string Who, string Detail, int ProcessId)
    {
        /// <summary>
        /// The row said out loud. Without it the ListBoxItem has no name of its
        /// own and falls back to this record's ToString, which announces as
        /// "PortRow { Port = 3000, Who = node, Detail = pid 9120 ... }" — a C#
        /// declaration, read out once per row.
        /// </summary>
        public string Spoken => string.Create(
            CultureInfo.CurrentCulture, $"Port {Port}, {Who}. {Detail}");

        /// <summary>
        /// What the Free button on this row is called. "Free" on its own is a
        /// name, and the wrong one: the window is a column of them, and the
        /// button stops somebody's process.
        /// </summary>
        public string FreeLabel => string.Create(
            CultureInfo.CurrentCulture, $"Free port {Port} by stopping {Who}");
    }

    private List<PortRow> _all = [];

    public PortsWindow()
    {
        InitializeComponent();

        Filter.TextChanged += (_, _) => Apply();
        RefreshButton.Click += (_, _) => Load();
        Loaded += (_, _) => { Filter.Focus(); Load(); };
    }

    /// <summary>560×620 fits every screen this was tried on and not a 1024×768 one,
    /// where the work area is 728 tall. See <see cref="Screens.Fit"/>.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Screens.FitToWorkArea(new System.Windows.Interop.WindowInteropHelper(this).Handle, MinWidth, MinHeight);
    }

    private void Load()
    {
        var rows = new List<PortRow>();

        foreach (var p in Ports.Listening().OrderBy(static p => p.Port))
        {
            var version = p.IsIpv6 ? " · IPv6" : string.Empty;
            var detail = string.Create(
                CultureInfo.CurrentCulture,
                $"pid {p.ProcessId} · {p.Address}{version}");

            rows.Add(new PortRow(p.Port, p.ProcessName, detail, p.ProcessId));
        }

        _all = rows;
        Apply();
    }

    private void Apply()
    {
        var needle = Filter.Text.Trim();

        List<PortRow> shown = needle.Length == 0
            ? _all
            : [.. _all.Where(r =>
                r.Port.ToString(CultureInfo.InvariantCulture).StartsWith(needle, StringComparison.Ordinal) ||
                r.Who.Contains(needle, StringComparison.OrdinalIgnoreCase))];

        Rows.ItemsSource = shown;

        Status.Text = _all.Count == 0
            ? "Nothing is listening, or the port table could not be read."
            : string.Create(
                CultureInfo.CurrentCulture,
                $"{shown.Count} of {_all.Count} listening. Filter by port number or process name.");
    }

    private void FreeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int pid }) return;
        if (_all.Find(r => r.ProcessId == pid) is not { } row) return;

        // Ending someone's dev server loses whatever it held in memory, so this asks
        // first and names what it is about to close.
        var question = string.Create(
            CultureInfo.CurrentCulture,
            $"Close {row.Who} (pid {pid}), which is listening on port {row.Port}?\n\nIt is asked to close first, and only ended if it refuses.");

        var answer = MessageBox.Show(
            this, question, "Islet",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (answer != MessageBoxResult.OK) return;

        var (ok, message) = Ports.Free(pid);
        Status.Text = message;

        if (ok) Load();
    }
}
