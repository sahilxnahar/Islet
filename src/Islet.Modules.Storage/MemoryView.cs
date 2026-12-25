// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Storage;

/// <summary>What is using the memory, now. It reads only while it can be seen.</summary>
internal sealed class MemoryView : UserControl
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    private readonly StorageModule _module;
    private readonly ProgramNames _names = new();
    private readonly TextBlock _total = Look.Text("", size: TypeScale.Subtitle);
    private readonly Pair _pair = new(new MapView(Tr("A map of what is using the memory. The list beside it has the same things in it.")), new ItemList(Tr("What is using the memory")), 380);
    private readonly TextBlock _name = Look.Text("");
    private readonly TextBlock _about = Look.Hint("");
    private readonly TextBlock _said = Look.Text("", "InkSoft");
    private readonly Button _close;
    private readonly Button _show;
    private readonly Grid _sum = new();
    private readonly List<(TextBlock Size, Func<MemoryNow, long> Of)> _parts = [];
    private readonly TextBlock _devices = Look.Hint("");

    private Func<(IReadOnlyList<ProcessRow> Rows, MemoryLists? Lists)>? _read;
    private DispatcherTimer? _tick;
    private bool _reading;

    internal MemoryView(StorageModule module)
    {
        _module = module;
        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };

        var main = Look.Card(root, Tr("WHAT IS USING THE MEMORY"));
        main.Children.Add(_total);
        main.Children.Add(Look.Hint(Tr("Each figure is the memory that only this program is using right now. What several programs share is counted once, under Windows.")));
        main.Children.Add(_pair);

        _name.FontWeight = FontWeights.SemiBold;
        _name.Margin = new Thickness(0, Space.Lg, 0, 0);
        _close = Look.Button(Tr("Ask it to close"), null, Close);
        _show = Look.Button(Tr("Show the file"), null, Show);
        var buttons = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        buttons.Children.Add(_close);
        buttons.Children.Add(_show);
        _said.Margin = new Thickness(0, Space.Sm, 0, 0);
        _said.Visibility = Visibility.Collapsed;
        main.Children.Add(_name);
        main.Children.Add(_about);
        main.Children.Add(buttons);
        main.Children.Add(_said);

        var parts = Look.Card(root, Tr("HOW IT ADDS UP"));
        _sum.HorizontalAlignment = HorizontalAlignment.Left;
        _sum.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _sum.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 90 });
        Part(PartName("programs"), static m => m.Programs);
        Part(PartName("windows"), static m => m.System);
        Part(PartName("compressed"), static m => m.Compressed);
        Part(PartName("cache"), static m => m.Cache);
        Part(PartName("free"), static m => m.Free);
        Part(Tr("All the memory Windows can use"), static m => m.Total, isSum: true);
        parts.Children.Add(_sum);
        parts.Children.Add(_devices);
        parts.Children.Add(Look.Hint(Tr("A full memory is not a problem by itself. Windows fills what is left over with files it has read, and gives that room back at once when a program needs it.")));

        var none = Look.Card(root, Tr("WHY THERE IS NO CLEANER"));
        none.Children.Add(Look.Hint(Tr("There is no button here to free memory, because it does not work. It moves what programs are using out to the disk, the figure goes down, and everything is slower while it is read back. Closing a program you do not need does help.")));

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root,
        };

        _pair.List.Chosen += _ => ShowChosen();
        IsVisibleChanged += (_, _) => Follow(IsVisible);
        Unloaded += (_, _) => Follow(false);
        ShowChosen();
    }

    /// <summary>What is in the page now, for the checks.</summary>
    internal MemoryNow? Now { get; private set; }

    internal Pair Pair => _pair;

    internal bool IsFollowing => _tick is not null;

    internal int Reads { get; private set; }

    private static string PartName(string part) => part switch
    {
        "programs" => Tr("Programs"),
        "windows" => Tr("Windows itself, and what is shared"),
        "compressed" => Tr("Compressed memory"),
        "cache" => Tr("Files kept ready"),
        _ => Tr("Free"),
    };

    private static string PartAbout(string part) => part switch
    {
        "windows" => Tr("The rest of what is in use: Windows and its drivers, the graphics chip's share, and what several programs use together."),
        "compressed" => Tr("What programs have not used for a while, squeezed together so that it does not have to go to the disk."),
        "cache" => Tr("Files that were read before, in case they are wanted again. Windows gives this up the moment a program needs the room."),
        _ => Tr("Not used for anything."),
    };

    private void Part(string label, Func<MemoryNow, long> of, bool isSum = false)
    {
        var row = _sum.RowDefinitions.Count;
        _sum.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var ink = isSum ? "Ink" : "InkSoft"; // Not translated: a colour in the theme
        var name = Look.Text(label, ink);
        var size = Look.Text("", ink);
        if (isSum) name.FontWeight = size.FontWeight = FontWeights.SemiBold;
        name.Margin = new Thickness(0, isSum ? Space.Sm : 0, Space.Xl, Space.Xs);
        size.Margin = new Thickness(0, isSum ? Space.Sm : 0, 0, Space.Xs);
        size.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(name, row);
        Grid.SetRow(size, row);
        Grid.SetColumn(size, 1);
        _sum.Children.Add(name);
        _sum.Children.Add(size);
        _parts.Add((size, of));
    }

    // ---- only while somebody can see it ----

    private void Follow(bool on)
    {
        if (on == IsFollowing) return;
        if (on)
        {
            _read ??= _module.OpenMemory();
            _tick = new DispatcherTimer(Every, DispatcherPriority.Background, (_, _) => Read(), Dispatcher);
            Read();
        }
        else
        {
            _tick!.Stop();
            _tick = null;
        }
    }

    internal void Forget()
    {
        Follow(false);
        _read = null;
    }

    private async void Read()
    {
        if (_reading || _read is not { } read || Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        _reading = true;
        try
        {
            var (programs, now) = await Task.Run(() =>
            {
                var (rows, lists) = read();
                var (found, compressed) = Programs.Group(rows, _names.Of);
                return (found, rows.Count > 0 && lists is { } all ? MemoryNow.From(all, found.Sum(static p => p.Private), compressed) : null);
            });
            Reads++;
            if (!IsFollowing) return;
            if (now is not null) Put(programs, now);
            else _total.Text = Tr("Windows did not say what is using the memory.");
        }
        catch (Exception ex)
        {
            // A page that stands still is better than an Islet that ends. Not translated.
            Log.Write($"storage: the memory could not be read ({ex.GetType().Name})");
            Follow(false);
        }
        finally
        {
            _reading = false;
        }
    }

    internal void Put(IReadOnlyList<ProgramUse> programs, MemoryNow now)
    {
        Now = now;
        var items = programs.Select(p => new Item(p.Key, p.Name, p.Private,
            p.Ids.Count > 1 ? Plural(p.Ids.Count, "1 process", $"{p.Ids.Count} processes") : "") { Main = true, What = p }).ToList();
        foreach (var (part, size) in new[] { ("windows", now.System), ("compressed", now.Compressed), ("cache", now.Cache), ("free", now.Free) })
            if (size > 0) items.Add(new Item("part:" + part, PartName(part), size, "") { What = part });
        // By whole megabytes: by the byte, forty small programs would change places at every look.
        items.Sort(static (a, b) => (b.Weight >> 20).CompareTo(a.Weight >> 20) is var by and not 0 ? by : string.CompareOrdinal(a.Key, b.Key));

        _pair.Show(items, mayMove: !_pair.List.IsMouseOver && !_pair.List.IsKeyboardFocusWithin);
        _total.Text = Tr($"{Wording.Size(now.InUse)} of {Wording.Size(now.Total)} in use");
        foreach (var (size, of) in _parts) size.Text = Wording.Size(of(now));
        _devices.Text = Tr($"Another {Wording.Size(now.KeptForDevices)} is in the computer and kept for its devices from the start.");
        _devices.Visibility = now.KeptForDevices > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowChosen(keepSaid: true);
    }

    // ---- what is chosen ----

    private string? _chosen;

    private void ShowChosen(bool keepSaid = false)
    {
        var item = _pair.List.Current;
        _pair.Map.Selected = item?.Key;
        if (!keepSaid || item?.Key != _chosen) Look.Say(_said, null);
        _chosen = item?.Key;

        var program = item?.What as ProgramUse;
        _name.Text = item?.Name ?? "";
        _name.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        var windows = program is null ? 0 : Closer.WindowsOf(program.Ids.ToHashSet()).Count;
        var why = program is null ? null : Closer.WhyNot(program, windows);
        _about.Text = item is null ? Tr("Choose something on the map or in the list to see what can be done with it.")
            : item.What is string part ? PartAbout(part)
            : program is null ? Tr("Small programs, all together.")
            : why ?? Tr("It is asked the way the X on its window does, so it can still ask you about unsaved work.");
        _close.IsEnabled = program is not null && why is null;
        _show.IsEnabled = program?.Path is not null;
        AutomationProperties.SetName(_close, program is null ? Tr("Ask it to close") : Tr($"Ask {program.Name} to close"));
        AutomationProperties.SetName(_show, program is null ? Tr("Show the file") : Tr($"Show the file of {program.Name}"));
    }

    private void Close()
    {
        if (_pair.List.Current?.What is not ProgramUse program) return;
        Look.Say(_said, Closer.Ask(program, static () => new ProcessTable().Read()).Said);
    }

    private async void Show()
    {
        if (_pair.List.Current?.What is not ProgramUse { Path: { } path }) return;
        Look.Say(_said, await Explorer.Show(path));
    }
}
