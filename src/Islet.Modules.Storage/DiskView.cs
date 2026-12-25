// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;
using Microsoft.Win32;

namespace Islet.Modules.Storage;

internal enum DiskList { Folders, BigFiles, BigFolders, Old, Kinds }

/// <summary>What is using a drive or a folder. It looks when a button is pressed, and never by itself.</summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF never disposes a control. The page lets go of both in Forget, when the window closes.")]
internal sealed class DiskView : UserControl
{
    /// <summary>How many of the folders on the map show how they are divided inside.</summary>
    private const int ShowInside = 25;
    private const int MostListed = 100;
    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(800);
    private static readonly int[] OldChoices = [6, 12, 24, 60];

    private readonly StorageModule _module;
    private readonly Remover _remover;

    private readonly ComboBox _where = new() { MinWidth = 260, MaxWidth = 430, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Space.Sm, 0) };
    private readonly Button _look;
    private readonly Button _stop;
    private readonly TextBlock _progress = Look.Text("", "InkSoft");
    private readonly ProgressBar _bar = new() { Height = 4, Maximum = 1, BorderThickness = new Thickness(0), Margin = new Thickness(0, Space.Sm, 0, 0), Visibility = Visibility.Collapsed };

    private readonly Border _results;
    private readonly Dictionary<DiskList, RadioButton> _lists = [];
    private readonly WrapPanel _way = new() { Margin = new Thickness(0, Space.Md, 0, 0) };
    private readonly ComboBox _old;
    private readonly TextBlock _title = Look.Text("", size: TypeScale.Subtitle);
    private readonly TextBlock _hint = Look.Hint("");
    private readonly Pair _pair = new(new MapView(Tr("A map of what takes the space. The list beside it has the same things in it.")), new ItemList(Tr("What takes the space")), 380);

    private readonly TextBlock _name = Look.Text("");
    private readonly TextBlock _path = Look.Hint("");
    private readonly Button _inside;
    private readonly Button _open;
    private readonly Button _copy;
    private readonly Button _remove;
    private readonly TextBlock _said = Look.Text("", "InkSoft");
    private readonly StackPanel _ask = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, Space.Md, 0, 0) };
    private readonly TextBlock _question = Look.Text("");
    private readonly Button _yes;
    private readonly Button _no;

    private readonly Border _aside;
    private readonly StackPanel _notes = new();

    private DiskScan? _scan;
    private DriveUse? _drive;

    /// <summary>What was chosen when the looking began, as it is in the box.</summary>
    private string? _looked;
    private DispatcherTimer? _tick;
    private int _at;
    private DiskList _list = DiskList.Folders;
    private Kind? _kind;
    private int _months = 12;
    private long _moved;
    private Examined? _asked;
    private CancellationTokenSource? _examining;
    private string? _chosen;
    private bool _busy;

    internal DiskView(StorageModule module)
    {
        _module = module;
        _remover = new Remover(module.OpenPlaces, module.Recycler);
        var root = new StackPanel { Margin = new Thickness(0, 0, 12, Space.Xl) };

        // ---- where to look ----

        var start = Look.Card(root, Tr("WHERE TO LOOK"));
        AutomationProperties.SetName(_where, Tr("The drive or folder to look at"));
        FillDrives();
        _look = Look.Button(Tr("Look at it"), null, Begin, primary: true);
        _stop = Look.Button(Tr("Stop"), Tr("Stop looking"), () => _scan?.Stop());
        _stop.Visibility = Visibility.Collapsed;
        var choose = Look.Button(Tr("Choose a folder…"), null, ChooseFolder);
        var row = new WrapPanel();
        foreach (var one in new FrameworkElement[] { _where, choose, _look, _stop })
        {
            one.Margin = new Thickness(0, 0, Space.Sm, Space.Sm);
            row.Children.Add(one);
        }

        AutomationProperties.SetName(_bar, Tr("How much has been looked at"));
        _bar.SetResourceReference(ForegroundProperty, "Accent");
        _bar.SetResourceReference(BackgroundProperty, "Dimmer");
        start.Children.Add(row);
        start.Children.Add(_progress);
        start.Children.Add(_bar);
        start.Children.Add(Look.Hint(Tr("This only reads names and sizes. Nothing is opened, downloaded or changed. What it finds is kept in memory, and forgotten when you close this window.")));

        // Only pointed to: what may be cleared, and what that costs, is decided in one place.
        start.Children.Add(Look.Hint(Tr("To clear caches and what removed apps left behind, use the Disk space page in Upkeep.")));

        // ---- what was found ----

        var found = Look.Card(root, Tr("WHAT TAKES THE SPACE"));
        _results = (Border)root.Children[^1];
        var group = "storage-list-" + Guid.NewGuid().ToString("N");
        var lists = new WrapPanel();
        foreach (var (list, text) in new[]
        {
            (DiskList.Folders, Tr("Folder by folder")), (DiskList.BigFiles, Tr("Largest files")), (DiskList.BigFolders, Tr("Largest folders")),
            (DiskList.Old, Tr("Not touched for long")), (DiskList.Kinds, Tr("By kind")),
        })
        {
            var button = new RadioButton { Content = text, GroupName = group, Style = Look.Find("Segment"), IsChecked = list == DiskList.Folders };
            AutomationProperties.SetName(button, text);
            button.Checked += (_, _) =>
            {
                _list = list;
                _kind = null;
                Fresh();
            };
            _lists[list] = button;
            lists.Children.Add(button);
        }

        _old = Look.Choice(Tr("Not touched for longer than"), OldChoices, _months,
            static months => months < 12 ? Plural(months, "Longer than 1 month", $"Longer than {months} months")
                : months / 12 is var years ? Plural(years, "Longer than 1 year", $"Longer than {years} years") : "", m =>
            {
                _months = m;
                Fresh();
            });
        _old.Margin = new Thickness(0, Space.Md, 0, 0);
        _title.Margin = new Thickness(0, Space.Md, 0, 0);
        found.Children.Add(lists);
        found.Children.Add(_way);
        found.Children.Add(_old);
        found.Children.Add(_title);
        found.Children.Add(_hint);
        found.Children.Add(_pair);

        _name.FontWeight = FontWeights.SemiBold;
        _name.Margin = new Thickness(0, Space.Lg, 0, 0);
        _inside = Look.Button(Tr("Look inside"), null, () => Go(_pair.List.Current));
        _open = Look.Button(Tr("Open the folder"), null, Open);
        _copy = Look.Button(Tr("Copy the path"), null, () => Look.Say(_said, PathNow() is { } path && Explorer.Copy(path) ? Tr("Copied.") : Tr("Another program is using the clipboard. Try again.")));
        _remove = Look.Button(Tr("Move to the Recycle Bin…"), null, Examine);
        var buttons = new WrapPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
        foreach (var one in new[] { _inside, _open, _copy, _remove })
        {
            one.Margin = new Thickness(0, 0, Space.Sm, Space.Sm);
            buttons.Children.Add(one);
        }

        _yes = Look.Button(Tr("Move it to the Recycle Bin"), null, Remove, primary: true);
        _no = Look.Button(Tr("Cancel"), null, () =>
        {
            CloseQuestion();
            _remove.Focus();
        });
        var answers = new WrapPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
        answers.Children.Add(_yes);
        answers.Children.Add(_no);
        _ask.Children.Add(_question);
        _ask.Children.Add(answers);
        _said.Visibility = Visibility.Collapsed;
        found.Children.Add(_name);
        found.Children.Add(_path);
        found.Children.Add(buttons);
        found.Children.Add(_said);
        found.Children.Add(_ask);

        Look.Card(root, Tr("WHAT TO KNOW ABOUT THESE FIGURES")).Children.Add(_notes);
        _aside = (Border)root.Children[^1];

        Content = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root,
        };

        _pair.List.Chosen += _ => ShowChosen();
        _pair.List.Opened += Go;
        _pair.List.Up += Up;
        _pair.Map.Opened += Go;
        _where.SelectionChanged += (_, _) => NameLook();
        ShowState();
    }

    internal DiskScan? Scan => _scan;

    internal Pair Pair => _pair;

    internal Task Working { get; private set; } = Task.CompletedTask;

    internal string Said => _said.Text;

    internal string? Question => _ask.Visibility == Visibility.Visible ? _question.Text : null;

    internal IEnumerable<string> Notes => _notes.Children.OfType<TextBlock>().Select(static t => t.Text);

    // ---- where to look ----

    private void FillDrives()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            // A network drive can take half a minute to say that it is not there.
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            string text;
            try
            {
                if (!drive.IsReady) continue;
                var letter = drive.Name.TrimEnd('\\');
                text = Tr($"{letter} {Wording.Size(drive.TotalSize - drive.TotalFreeSpace)} used of {Wording.Size(drive.TotalSize)}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            Add(drive.Name, text);
        }

        if (_where.Items.Count > 0) _where.SelectedIndex = 0;
    }

    private void Add(string path, string text)
    {
        var item = new ComboBoxItem { Content = text, Tag = path, ToolTip = path };
        AutomationProperties.SetName(item, text);
        _where.Items.Add(item);
    }

    private void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = Tr("Choose the folder to look at") };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Choose(dialog.FolderName);
    }

    internal void Choose(string folder)
    {
        var there = _where.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Disk.Same((string)i.Tag, folder));
        if (there is null)
        {
            Add(folder, folder);
            there = (ComboBoxItem)_where.Items[^1];
        }

        _where.SelectedItem = there;
    }

    internal void Begin()
    {
        if (_where.SelectedItem is not ComboBoxItem { Tag: string chosen } || _busy) return;

        // Through a link, once, because somebody chose it. Below it none is followed.
        if (Disk.RealPath(chosen) is not { } root)
        {
            Look.Say(_progress, Tr("Windows does not let Islet look there, or it is no longer there."));
            return;
        }

        Clear();
        _drive = Disk.IsDrive(root) ? DriveUse.Of(root) : null;
        _scan = new DiskScan(root);
        _looked = chosen;
        _at = 0;
        _moved = 0;
        _kind = null;
        _tick = new DispatcherTimer(Refresh, DispatcherPriority.Background, (_, _) => Update(), Dispatcher);
        Fresh();
        _stop.Focus();
        WaitForEnd(_scan);
    }

    private async void WaitForEnd(DiskScan scan)
    {
        await scan.Finished;
        if (!ReferenceEquals(scan, _scan)) return;
        _tick?.Stop();
        _tick = null;
        var hadKeyboard = _stop.IsKeyboardFocused;
        Update();
        if (hadKeyboard) _look.Focus();
    }

    /// <summary>While it runs, and only while somebody can see it.</summary>
    private void Update()
    {
        if (!IsVisible && _scan is { State: ScanState.Running }) return;
        ShowState();
        Fill();
    }

    private void Clear()
    {
        CloseQuestion();
        _tick?.Stop();
        _tick = null;
        _scan?.Dispose();
        _scan = null;
        _pair.Show([]);
    }

    /// <summary>The window was closed, or the feature switched off.</summary>
    internal void Forget() => Clear();

    /// <summary>Again only for the place that is on show: another one has not been looked at yet.</summary>
    private void NameLook()
    {
        _look.Content = _scan is not null && _where.SelectedItem is ComboBoxItem { Tag: string chosen } && chosen == _looked ? Tr("Look again") : Tr("Look at it");
        AutomationProperties.SetName(_look, (string)_look.Content);
    }

    private void ShowState()
    {
        var running = _scan is { State: ScanState.Running };
        ShowIf(_look, !running);
        ShowIf(_stop, running);
        ShowIf(_results, _scan is not null);
        ShowIf(_aside, _scan is not null);
        ShowIf(_bar, running && _drive is not null);
        NameLook();
        if (_scan is not { } scan)
        {
            _progress.Visibility = Visibility.Collapsed;
            return;
        }

        var tally = scan.Tree.Tally;
        if (_drive is { Used: > 0 } drive) _bar.Value = Math.Min(1, (double)tally.Size / drive.Used);
        var files = Wording.Files(tally.Files);
        var folders = Plural(tally.Folders, "1 folder", $"{Wording.Count(tally.Folders)} folders");
        var text = scan.State switch
        {
            ScanState.Running => Tr($"Looking: {files} so far, {Wording.Size(tally.Size)}. You can use what is below already."),
            ScanState.Stopped => Tr($"Stopped after {files}, {Wording.Size(tally.Size)}. The rest was not looked at, so the figures are too small."),
            ScanState.Failed => Tr("Something went wrong while looking. The figures are not complete."),
            _ => Tr($"Done: {files} in {folders}, {Wording.Size(tally.Size)}."),
        };

        // While it runs a screen reader would say every figure that goes by.
        if (running)
        {
            _progress.Visibility = Visibility.Visible;
            _progress.Text = text;
        }
        else
        {
            Look.Say(_progress, text);
        }

        ShowNotes(tally);
    }

    // ---- what was found ----

    internal void Pick(DiskList list) => _lists[list].IsChecked = true;

    /// <summary>Another list or another folder: nothing in it is chosen yet.</summary>
    private void Fresh()
    {
        CloseQuestion();
        _pair.List.Select(null);
        ShowState();
        Fill();
        ShowChosen();
    }

    private void Fill()
    {
        if (_scan is not { } scan) return;
        var tree = scan.Tree;
        ShowIf(_way, _list == DiskList.Folders || _kind is not null);
        ShowIf(_old, _list == DiskList.Old);
        var items = _list switch
        {
            DiskList.BigFiles => Files(tree, tree.Biggest(MostListed)),
            DiskList.BigFolders => [.. tree.BiggestFolders(MostListed).Select(f => Of(tree, f, withPath: true, total: tree.Tally.Size))],
            DiskList.Old => Files(tree, tree.Biggest(MostListed, untouchedSince: DateTime.UtcNow.AddMonths(-_months).ToFileTimeUtc())),
            DiskList.Kinds when _kind is { } kind => Files(tree, tree.Biggest(MostListed, kind)),
            DiskList.Kinds => OfKinds(tree.Tally),
            _ => Inside(tree),
        };

        var sum = items.Sum(static i => i.Weight);
        _title.Text = _list switch
        {
            DiskList.Folders => Wording.Size(sum),
            DiskList.Kinds when _kind is null => Wording.Size(sum),
            _ when items.Count == 0 => Tr("Nothing found"),
            _ => Plural(items.Count, $"1 of them, {Wording.Size(sum)}", $"{items.Count} of them, {Wording.Size(sum)}"),
        };
        _hint.Text = _list switch
        {
            DiskList.Folders => Tr("The bigger a piece, the more of the disk it takes up. Press a folder to look inside it. In the list, press it twice."),
            DiskList.BigFiles => Tr("The largest files, wherever they are."),
            DiskList.BigFolders => Tr("Each with everything in it. A folder is left out when nearly all of it is in one folder inside, which is here instead. One may be inside another, so they do not add up."),
            DiskList.Old => Tr("The largest files that were not made, changed or opened in that time, as far as Windows noted it."),
            _ when _kind is null => Tr("By the end of the file's name. Press a kind to see its largest files."),
            _ => Tr("The largest files of this kind."),
        };
        ShowWay(tree);

        var still = scan.State == ScanState.Running && (_pair.List.IsMouseOver || _pair.List.IsKeyboardFocusWithin);
        _pair.Show(items, mayMove: !still);
    }

    private void ShowWay(DiskTree tree)
    {
        IReadOnlyList<(string Name, Action Go)> way = _list == DiskList.Kinds
            ? _kind is { } kind ? [(Tr("All kinds"), () => GoKind(null)), (Wording.Of(kind), static () => { })] : []
            : [.. tree.WayTo(_at).Select(w => (w.Id > 0 || Path.GetFileName(w.Name) is not { Length: > 0 } own ? w.Name : own, (Action)(() => GoTo(w.Id))))];

        // Made again only when it is another way, or the keyboard would fall off it.
        var key = string.Join('\n', way.Select(static w => w.Name));
        if (Equals(_way.Tag, key)) return;
        _way.Tag = key;
        _way.Children.Clear();
        for (var i = 0; i < way.Count; i++)
        {
            var (name, go) = way[i];
            if (i > 0)
            {
                var arrow = Look.Text("›", "Muted");
                arrow.Margin = new Thickness(0, 0, Space.Sm, 0);
                arrow.VerticalAlignment = VerticalAlignment.Center;
                _way.Children.Add(arrow);
            }

            if (i == way.Count - 1)
            {
                var here = Look.Text(name);
                here.VerticalAlignment = VerticalAlignment.Center;
                here.FontWeight = FontWeights.SemiBold;
                here.Margin = new Thickness(0, Space.Sm, 0, Space.Sm);
                _way.Children.Add(here);
                continue;
            }

            var button = Look.Button(name, Tr($"Back to {name}"), go);
            button.Padding = new Thickness(10, 4, 10, 4);
            _way.Children.Add(button);
        }
    }

    // ---- what the lists are made of ----

    private List<Item> Inside(DiskTree tree)
    {
        var here = tree.Look(_at);
        var items = here.Folders.Select((f, i) => Of(tree, f, withPath: false, here.Size, divided: i < ShowInside)).ToList();
        items.AddRange(here.Files.Select(f => Of(tree, f, withPath: false)));
        if (here.RestCount > 0)
            items.Add(new Item("small", Plural(here.RestCount, "1 smaller file here", $"{Wording.Count(here.RestCount)} smaller files here"), here.Rest, ""));
        items.Sort(static (a, b) => b.Weight.CompareTo(a.Weight));
        return items;
    }

    private static Item Of(DiskTree tree, FolderLine folder, bool withPath, long total, bool divided = true)
    {
        var why = folder.State switch
        {
            FolderState.Refused => Tr("Windows does not let Islet look inside"),
            FolderState.OnlineOnly => Tr("Kept only online"),
            FolderState.Waiting => Tr("Not looked at yet"),
            _ when folder.HoldsRefused => Tr($"{Wording.Files(folder.Files)}, and folders Islet may not look in"),
            _ => Wording.Share(folder.Size, total) is { Length: > 0 } share ? Tr($"{Wording.Files(folder.Files)}, {share}") : Wording.Files(folder.Files),
        };

        return new Item("folder:" + folder.Id, folder.Name, folder.Size, withPath ? Below(tree, folder.Id) : why)
        {
            Main = true,
            Opens = folder.State is FolderState.Read or FolderState.Waiting || folder.Size > 0,
            What = folder,
            SizeText = folder.State switch
            {
                FolderState.Refused => folder.Size > 0 ? Tr($"{Wording.Size(folder.Size)} or more") : Tr("not known"),
                FolderState.OnlineOnly => Tr("online"),
                FolderState.Waiting when folder.Size == 0 => "…",
                _ => null,
            },
            Inside = divided && folder.Size > 0 ? Divided(tree, folder) : [],
        };
    }

    /// <summary>Where it is, without the part that is the same for all of them.</summary>
    private static string Below(DiskTree tree, int folder)
    {
        var path = tree.PathOf(folder);
        if (Disk.IsDrive(tree.Root)) return path;
        return folder == 0 ? Path.GetFileName(path) : path[(tree.Root.TrimEnd('\\').Length + 1)..];
    }

    private static List<long> Divided(DiskTree tree, FolderLine folder)
    {
        var sizes = tree.FoldersIn(folder.Id).Select(static f => f.Size).TakeWhile(static s => s > 0).Take(30).ToList();
        if (folder.Size - sizes.Sum() is var rest and > 0) sizes.Add(rest);
        sizes.Sort(static (a, b) => b.CompareTo(a));
        return sizes;
    }

    private static List<Item> Files(DiskTree tree, IReadOnlyList<BigFile> files) => [.. files.Select(f => Of(tree, f, withPath: true))];

    private static Item Of(DiskTree tree, BigFile file, bool withPath)
    {
        var ago = Wording.Ago(file.Touched, DateTime.UtcNow);
        return new Item($"file:{file.Folder}:{file.Name}", file.Name, file.Size,
            file.Online ? Tr("Partly or wholly kept online") : withPath ? $"{ago} · {Below(tree, file.Folder)}" : ago)
        {
            Main = withPath,
            What = file,
        };
    }

    private static List<Item> OfKinds(Tally tally)
    {
        var items = new List<Item>();
        for (var i = 0; i < tally.ByKind.Count; i++)
        {
            var (size, files) = tally.ByKind[i];
            if (files == 0) continue;
            items.Add(new Item($"kind:{i}", Wording.Of((Kind)i), size, Tr($"{Wording.Files(files)}, {Wording.Share(size, tally.Size)}")) { Main = i != (int)Kind.Other, Opens = true, What = (Kind)i });
        }

        items.Sort(static (a, b) => b.Weight.CompareTo(a.Weight));
        return items;
    }

    // ---- getting about ----

    internal void Go(Item? item)
    {
        switch (item?.What)
        {
            case FolderLine folder when item.Opens: GoTo(folder.Id); break;
            case Kind kind: GoKind(kind); break;
        }
    }

    internal void GoTo(int folder)
    {
        var hadKeyboard = IsKeyboardFocusWithin;
        _at = folder;
        if (_list != DiskList.Folders) Pick(DiskList.Folders);
        else Fresh();
        KeepKeyboard(hadKeyboard);
    }

    private void GoKind(Kind? kind)
    {
        var hadKeyboard = IsKeyboardFocusWithin;
        _kind = kind;
        Fresh();
        KeepKeyboard(hadKeyboard);
    }

    /// <summary>The row or button that was pressed is gone, and the keyboard with it.</summary>
    private void KeepKeyboard(bool had)
    {
        if (!had) return;
        if (_pair.List.Items.Count == 0) _pair.List.Focus();
        else ((UIElement)_pair.List.Items[0]).Focus();
    }

    private void Up()
    {
        if (_kind is not null) GoKind(null);
        else if (_list == DiskList.Folders && _at != 0 && _scan is { } scan) GoTo(scan.Tree.WayTo(_at)[^2].Id);
    }

    // ---- what is chosen ----

    /// <summary>What is chosen, or the folder that is being looked at when nothing is.</summary>
    private string? PathNow() => _scan is not { } scan ? null : _pair.List.Current?.What switch
    {
        FolderLine folder => scan.Tree.PathOf(folder.Id),
        BigFile file => scan.Tree.PathOf(file),
        null when _pair.List.Current is null && _list == DiskList.Folders => scan.Tree.PathOf(_at),
        _ => null,
    };

    private void ShowChosen()
    {
        var item = _pair.List.Current;
        _pair.Map.Selected = item?.Key;
        if (item?.Key != _chosen)
        {
            CloseQuestion();
            Look.Say(_said, null);
        }

        _chosen = item?.Key;

        var path = PathNow();
        _name.Text = item?.Name ?? (path is null ? "" : Tr("This folder"));
        ShowIf(_name, _name.Text.Length > 0);
        _path.Text = path ?? (item is null ? Tr("Choose something on the map or in the list to see what can be done with it.") : "");
        ShowIf(_path, _path.Text.Length > 0);
        _inside.IsEnabled = item is { Opens: true };
        _open.IsEnabled = _copy.IsEnabled = path is not null;
        _open.Content = item?.What is BigFile ? Tr("Show it in its folder") : Tr("Open the folder");
        AutomationProperties.SetName(_open, (string)_open.Content);

        // Not while it is looking: the sums it would be taken out of are still being made.
        _remove.IsEnabled = path is not null && item?.What is FolderLine or BigFile && !_busy && _scan is not { State: ScanState.Running };
    }

    private async void Open()
    {
        if (PathNow() is not { } path) return;
        Look.Say(_said, _pair.List.Current?.What is BigFile ? await Explorer.Show(path) : Explorer.Open(path));
    }

    // ---- moving something to the Recycle Bin ----

    private void Examine() => Working = ExamineAsync();

    private async Task ExamineAsync()
    {
        if (PathNow() is not { } path || _pair.List.Current?.What is not (FolderLine or BigFile)) return;
        CloseQuestion();
        using var stop = _examining = new CancellationTokenSource();
        Busy(true);
        Look.Say(_said, Tr("Looking at exactly what would go…"));
        Examined? seen = null;
        try { seen = await Task.Run(() => _remover.Examine(path, stop.Token), stop.Token); }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(_examining, stop)) _examining = null;
            Busy(false);
        }

        // Somebody has chosen something else meanwhile.
        if (seen is null || path != PathNow()) return;
        if (seen.Refusal is { } why)
        {
            Look.Say(_said, Tr($"This stays where it is. {why}"));
            return;
        }

        Look.Say(_said, null);
        _asked = seen;
        var size = Wording.Size(seen.Size);
        var what = seen.IsFolder ? Tr($"Move this folder with {Wording.Files(seen.Files)} in it, {size}, to the Recycle Bin?") : Tr($"Move this file, {size}, to the Recycle Bin?");
        var then = Tr("You can put it back from there. The room is only free once you empty the Recycle Bin.");
        var online = seen.KeptOnline ? "\n" + Tr("OneDrive, or a program like it, keeps this the same everywhere, so it goes from your other devices as well.") : "";
        _question.Text = $"{what}\n{path}\n{then}{online}";
        _ask.Visibility = Visibility.Visible;
        AutomationProperties.SetHelpText(_yes, _question.Text);
        AutomationProperties.SetHelpText(_no, _question.Text);

        // On the harmless one, so that pressing Enter twice moves nothing.
        _no.Focus();
        _ask.BringIntoView();
    }

    internal void Remove() => Working = RemoveAsync();

    private async Task RemoveAsync()
    {
        if (_asked is not { } asked || _scan is not { } scan || _pair.List.Current is not { } item || _busy) return;
        CloseQuestion();
        Busy(true);
        Look.Say(_said, Tr("Moving it to the Recycle Bin…"));
        string? why;
        try { why = await Task.Run(() => _remover.Send(asked)); }
        finally { Busy(false); }

        if (why is null && ReferenceEquals(scan, _scan))
        {
            if (item.What is BigFile file) scan.Tree.Remove(file);
            else if (item.What is FolderLine folder) scan.Tree.Remove(folder.Id, asked.ByKind);
            _moved += asked.Size;
            ShowState();
            Fill();
            ShowChosen();
        }

        Look.Say(_said, why is null ? Tr($"It is in the Recycle Bin. Emptying that gives {Wording.Size(asked.Size)} back.") : Tr($"This stays where it is. {why}"));
        _pair.List.Focus();
    }

    private void Busy(bool on)
    {
        _busy = on;
        _look.IsEnabled = !on;
        ShowChosen();
    }

    private void CloseQuestion()
    {
        _examining?.Cancel();
        _asked = null;
        _ask.Visibility = Visibility.Collapsed;
    }

    // ---- what to know about the figures ----

    private void ShowNotes(Tally tally)
    {
        var notes = new List<string>();
        if (_drive is { } drive && _scan is { State: ScanState.Done } && tally.Size > 0) notes.Add(Compared(drive, tally.Size + _moved));
        if (_moved > 0) notes.Add(Tr($"{Wording.Size(_moved)} went to the Recycle Bin from here. It is on the drive until you empty that."));
        if (tally.Refused > 0) notes.Add(Plural(tally.Refused, "1 folder could not be looked at, because Windows does not let Islet. What is in it is missing from the sum.",
            $"{Wording.Count(tally.Refused)} folders could not be looked at, because Windows does not let Islet. What is in them is missing from the sum."));
        if (tally.OnlineFiles > 0) notes.Add(Plural(tally.OnlineFiles, $"1 file is kept only online: {Wording.Size(tally.OnlineSize)} that is not on this disk and is not counted. Nothing was downloaded.",
            $"{Wording.Count(tally.OnlineFiles)} files are kept only online: {Wording.Size(tally.OnlineSize)} that is not on this disk and is not counted. Nothing was downloaded."));
        if (tally.OnlineFolders > 0) notes.Add(Plural(tally.OnlineFolders, "1 folder is only online. Looking inside would have fetched its list, so it was left alone.",
            $"{Wording.Count(tally.OnlineFolders)} folders are only online. Looking inside would have fetched their lists, so they were left alone."));
        if (tally.SecondNames > 0) notes.Add(Tr($"Some files have more than one name, in more than one folder. Each is counted once, where it was found first. Counted at every name they would seem to take {Wording.Size(tally.SecondNamesSize)} more."));
        if (tally.Links > 0) notes.Add(Plural(tally.Links, "1 link to another place was left alone. What it points to is counted where it really is.",
            $"{Wording.Count(tally.Links)} links to other places were left alone. What they point to is counted where it really is."));
        if (tally.SqueezedBy > 0) notes.Add(Tr($"What counts is the room a file takes on the disk. Compressed files, and files with empty stretches in them, take {Wording.Size(tally.SqueezedBy)} less than their length."));
        if (_scan is { Tree.Floor: >= 0 }) notes.Add(Tr("Small files are not named: they are added up in their folder."));

        for (var i = 0; i < notes.Count; i++)
        {
            if (i == _notes.Children.Count) _notes.Children.Add(Look.Hint(""));
            ((TextBlock)_notes.Children[i]).Text = notes[i];
        }

        while (_notes.Children.Count > notes.Count) _notes.Children.RemoveAt(_notes.Children.Count - 1);
    }

    /// <summary>Against what Windows itself says is used, which is never the same.</summary>
    internal static string Compared(DriveUse drive, long found)
    {
        var missing = drive.Missing(found);
        var (says, saw) = (Wording.Size(drive.Used), Wording.Size(found));
        if (missing < 0) return Tr($"Windows says that {says} of this drive is used, and the files found come to {saw}. That is more, because files came and went while it was looking.");
        return drive.Table > 0
            ? Tr($"Windows says that {says} of this drive is used, and the files found come to {saw}. Of the difference, {Wording.Size(drive.Table)} is the list Windows keeps of all files. The other {Wording.Size(missing)} is in folders Islet may not look in, in restore points, and in what Windows notes down about files and folders.")
            : Tr($"Windows says that {says} of this drive is used, and the files found come to {saw}. The other {Wording.Size(missing)} is in folders Islet may not look in, in restore points, and in what Windows notes down about files and folders.");
    }

    private static void ShowIf(UIElement element, bool show) => element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
}
