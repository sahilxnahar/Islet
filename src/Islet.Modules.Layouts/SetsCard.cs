// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Layouts;

/// <summary>
/// The sets on the page: opening them, and writing the list by hand.
///
/// Everything is a button, a field or a drop-down, moving an item included, so whatever
/// the mouse can do the keyboard can. The rows are built again after each change, and
/// every control has a key of its own, so that the keyboard goes back to where it was
/// rather than to the top of the window.
/// </summary>
internal sealed class SetsCard : StackPanel
{
    private const int MostShown = 8;

    private readonly LayoutsModule _module;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _none;
    private readonly TextBlock _status;
    private readonly TextBlock _progress;
    private readonly Button _stop;
    private readonly Button _undo;
    private readonly TextBox _newName;

    private string? _editing;
    private Adding _adding;
    private string _typed = "";

    /// <summary>Read when somebody starts to add an app, and let go of when they are done.</summary>
    private IReadOnlyList<InstalledApp>? _apps;

    private enum Adding { Nothing, App, Address }

    /// <summary>What asks for a file or a folder. The checks answer for themselves.</summary>
    internal Func<string?> ChooseFile { get; set; } = () =>
    {
        // A shortcut is followed to what it points at, which is what the set then holds.
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Add a file to the set", CheckFileExists = true, DereferenceLinks = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    };

    internal Func<string?> ChooseFolder { get; set; } = () =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Add a folder to the set" };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    };

    internal SetsCard(LayoutsModule module)
    {
        _module = module;

        Children.Add(new TextBlock { Text = "OPEN THINGS TOGETHER", Style = Look.Find("Heading") });

        var about = Look.Hint("A set is a list of apps, files, folders and web addresses. Opening it starts what is not open yet, one after another, and leaves the rest alone.");
        about.Margin = new Thickness(0, 0, 0, Space.Md);
        Children.Add(about);

        Children.Add(_rows);
        _none = Look.Hint("None yet. Make one below, for example Work.");
        _none.Margin = default;
        Children.Add(_none);

        _progress = Look.Text("");
        _progress.Margin = new Thickness(0, Space.Md, 0, 0);
        _progress.Visibility = Visibility.Collapsed;
        Children.Add(_progress);

        _stop = Look.Button("Stop", "Stop opening the set", () => Say(module.StopOpening()));
        _stop.Margin = new Thickness(0, Space.Sm, 0, 0);
        _stop.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(_stop);

        _status = Look.Text("");
        _status.Margin = new Thickness(0, Space.Md, 0, 0);
        _status.MaxWidth = 560;
        _status.HorizontalAlignment = HorizontalAlignment.Left;
        _status.Visibility = Visibility.Collapsed;
        Children.Add(_status);

        _undo = Look.Button("", null, Undo);
        _undo.Margin = new Thickness(0, Space.Sm, 0, 0);
        _undo.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(_undo);

        _newName = Look.Field("Name for the set", 320, LayoutStore.LongestName);
        _newName.Margin = new Thickness(0, 0, Space.Sm, 0);
        OnKeys(_newName, Make, null);
        var line = new WrapPanel();
        line.Children.Add(_newName);
        line.Children.Add(Look.Button("Make a set", null, Make));
        Children.Add(Look.Labelled("Name for a new set", line));

        // The module outlives the page, so a page that has gone must not stay subscribed.
        Loaded += (_, _) =>
        {
            Unsubscribe();
            module.Changed += OnChanged;
            module.Progressed += OnProgressed;
            Refresh();
        };
        Unloaded += (_, _) => Unsubscribe();

        Refresh();

        // Opened by a shortcut, perhaps, and this is where a long answer can be read.
        if (module.LastOpened.Length > 0) Look.Say(_status, module.LastOpened);

        void Unsubscribe()
        {
            module.Changed -= OnChanged;
            module.Progressed -= OnProgressed;
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void OnProgressed(object? sender, EventArgs e) => ShowProgress();

    private void ShowProgress()
    {
        var hadKeyboard = _stop.IsKeyboardFocused;

        // Seen and not read out: a screen reader hears the result, not every step.
        _progress.Text = _module.OpeningText;
        _progress.Visibility = _stop.Visibility = _module.Opening is null ? Visibility.Collapsed : Visibility.Visible;
        if (hadKeyboard && _module.Opening is null) FocusSoon(() => _newName);
    }

    // ---- doing things ----

    private void Say(string said) => Look.Say(_status, said);

    /// <summary>Says what happened, draws the list again and puts the keyboard where the work goes on.</summary>
    private void After(string said, params string[] focusOnFirst)
    {
        Refresh();
        Say(said);
        if (focusOnFirst.Length > 0) FocusSoon(() => focusOnFirst.Select(ByKey).FirstOrDefault(c => c is { IsEnabled: true }) ?? _newName);
    }

    private void FocusSoon(Func<Control?> what) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => what()?.Focus());

    private async void Open(string id)
    {
        try
        {
            Say(await _module.OpenSetAsync(id));
        }
        catch (Exception ex)
        {
            // An exception leaving an async void handler ends the whole app.
            Log.Write($"layouts: a set failed from the page ({ex.GetType().Name}: {ex.Message})");
            Say("That did not work. The details are in Islet's log.");
        }

        ShowProgress();
    }

    private async void Undo()
    {
        try
        {
            After(await _module.UndoAsync());
        }
        catch (Exception ex)
        {
            Log.Write($"layouts: undoing failed from the page ({ex.GetType().Name}: {ex.Message})");
        }

        FocusSoon(() => _newName);
    }

    private void Make()
    {
        var name = LayoutStore.CleanName(_newName.Text);
        var said = _module.AddSet(name);

        // Refused: the name is left there to be corrected.
        if (_module.SetsFile.Sets.LastOrDefault() is not { Items.Count: 0 } made || made.Name != name)
        {
            Say(said);
            FocusSoon(() => _newName);
            return;
        }

        _newName.Clear();
        StopAdding();
        _editing = made.Id;
        After(said, "add-app");
    }

    private void StopAdding()
    {
        _adding = Adding.Nothing;
        _typed = "";
        _apps = null;
    }

    private void Edit(string id)
    {
        StopAdding();
        _editing = id;
        Refresh();
        FocusSoon(() => ByKey("add-app"));
    }

    private void Done(string id)
    {
        StopAdding();
        _editing = null;
        Refresh();
        FocusSoon(() => ByKey("edit " + id));
    }

    private async void BeginApps(string id)
    {
        StopAdding();
        _adding = Adding.App;
        Refresh();
        FocusSoon(() => ByKey("find"));

        try
        {
            var apps = await _module.InstalledAppsAsync();
            if (_adding != Adding.App || _editing != id) return;

            _apps = [.. apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Write($"layouts: the installed apps could not be listed ({ex.GetType().Name})");
            _apps = [];
            Refresh();
            Say("Windows did not give Islet its list of apps.");
        }
    }

    private void BeginAddress()
    {
        StopAdding();
        _adding = Adding.Address;
        Refresh();
        FocusSoon(() => ByKey("address"));
    }

    private void AddAddress(string id)
    {
        if (SetItems.Address(_typed) is not { } item)
        {
            Say("That is not a web address Islet can open. It should look like example.com or https://example.com/page.");
            FocusSoon(() => ByKey("address"));
            return;
        }

        StopAdding();
        After(_module.AddItem(id, item), "add-address");
    }

    private void AddPath(string id, Func<string?> choose, Func<string, SetItem> make, string key)
    {
        StopAdding();
        if (choose() is { } path) After(_module.AddItem(id, make(path)), key);
        else After("Nothing was added.", key);
    }

    // ---- drawing ----

    private void Refresh()
    {
        var keyboard = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        var hadKeyboard = keyboard is not null && _rows.IsKeyboardFocusWithin;

        _rows.Children.Clear();
        foreach (var set in _module.SetsFile.Sets)
        {
            UIElement row = !_module.SetsFile.HasBeenSeen(set) ? UnseenRow(set)
                : set.Id == _editing ? EditRow(set)
                : Row(set);
            _rows.Children.Add(row);
        }

        _none.Visibility = _rows.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var undo = _module.UndoIsOfSets ? _module.UndoText : null;
        _undo.Content = undo ?? "";
        AutomationProperties.SetName(_undo, undo ?? "");
        _undo.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;

        ShowProgress();
        if (hadKeyboard) FocusSoon(() => ByKey(keyboard!));
    }

    private Border Row(AppSet set)
    {
        var inside = new StackPanel();
        inside.Children.Add(Heading(set.Name));

        var names = set.Items.Count == 0 ? "Nothing in it yet" : RestoreReport.List([.. set.Items.Select(SetItems.NameOf)], 6);
        var layout = _module.Layouts.FirstOrDefault(l => l.Id == set.LayoutId);
        inside.Children.Add(Small(names + (layout is null ? "" : $". Then restores {layout.Name}.")));

        inside.Children.Add(Buttons(
            Keyed("open " + set.Id, Look.Button("Open", $"Open {set.Name}", () => Open(set.Id))),
            Keyed("edit " + set.Id, Look.Button("Edit", $"Edit the set {set.Name}", () => Edit(set.Id))),
            Keyed("delete " + set.Id, Look.Button("Delete", $"Delete the set {set.Name}", () => Delete(set)))));
        return Shell(inside);
    }

    /// <summary>A set nobody has looked at here: everything it would open, in full, and nothing that opens it.</summary>
    private Border UnseenRow(AppSet set)
    {
        var inside = new StackPanel();
        inside.Children.Add(Heading(set.Name));
        inside.Children.Add(Look.Text("This came from a backup or an edited file. Nothing in it opens until you have looked through it.", size: TypeScale.Body));

        foreach (var item in set.Items)
        {
            var line = Small($"{KindOf(item)}: {InFull(item)}");
            line.Margin = new Thickness(0, Space.Sm, 0, 0);
            inside.Children.Add(line);
        }

        inside.Children.Add(Buttons(
            Keyed("allow " + set.Id, Look.Button("This is right", $"The set {set.Name} is right and may be opened",
                () => After(_module.AllowSet(set.Id), "open " + set.Id))),
            Keyed("delete " + set.Id, Look.Button("Delete", $"Delete the set {set.Name}", () => Delete(set)))));
        return Shell(inside);
    }

    private void Delete(AppSet set)
    {
        if (_editing == set.Id) _editing = null;
        After(_module.DeleteSet(set.Id));
        FocusSoon(() => _undo);
    }

    private Border EditRow(AppSet set)
    {
        var inside = new StackPanel();
        inside.Children.Add(Heading(set.Name));

        for (var i = 0; i < set.Items.Count; i++) inside.Children.Add(ItemLine(set, i));

        inside.Children.Add(Buttons(
            Keyed("add-app", Look.Button("Add an app", $"Add an app to {set.Name}", () => BeginApps(set.Id))),
            Keyed("add-file", Look.Button("Add a file", $"Add a file to {set.Name}", () => AddPath(set.Id, ChooseFile, SetItems.File, "add-file"))),
            Keyed("add-folder", Look.Button("Add a folder", $"Add a folder to {set.Name}", () => AddPath(set.Id, ChooseFolder, SetItems.Folder, "add-folder"))),
            Keyed("add-address", Look.Button("Add a web address", $"Add a web address to {set.Name}", BeginAddress))));

        if (_adding == Adding.App) inside.Children.Add(AppPicker(set));
        if (_adding == Adding.Address) inside.Children.Add(AddressField(set));

        var layouts = _module.Layouts;
        var after = Look.Choice(
            $"When {set.Name} is open", layouts.Select(l => l.Id).Prepend(""),
            layouts.Any(l => l.Id == set.LayoutId) ? set.LayoutId : "",
            id => id.Length == 0 ? "Leave the windows where they open" : "Restore " + layouts.First(l => l.Id == id).Name,
            id => After(_module.SetLayoutOf(set.Id, id), "layout"));
        after.Tag = "layout";
        inside.Children.Add(Look.Labelled("When everything is open", after));

        var name = Look.Field($"New name for the set {set.Name}", 320, LayoutStore.LongestName);
        name.Text = set.Name;
        name.Tag = "name";
        name.Margin = new Thickness(0, 0, Space.Sm, 0);
        void Rename()
        {
            var typed = name.Text;
            var said = _module.RenameSet(set.Id, typed);
            After(said, "name");

            // A name that was refused is left in the box to be corrected.
            if (_module.SetsFile.Find(set.Id)?.Name != LayoutStore.CleanName(typed) && ByKey("name") is TextBox box) box.Text = typed;
        }

        OnKeys(name, Rename, null);
        var line = new WrapPanel();
        line.Children.Add(name);
        line.Children.Add(Keyed("rename", Look.Button("Rename", $"Rename the set {set.Name}", Rename)));
        inside.Children.Add(Look.Labelled("Name", line));

        inside.Children.Add(Buttons(Keyed("done", Look.Button("Done", $"Finish editing {set.Name}", () => Done(set.Id), primary: true))));
        return Shell(inside);
    }

    private Grid ItemLine(AppSet set, int at)
    {
        var item = set.Items[at];
        var name = SetItems.NameOf(item);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Look.Text(name);
        words.Children.Add(title);
        words.Children.Add(Small(item.Kind == SetItemKind.App ? "App" : InFull(item)));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // Where it goes next, the same button goes with it, or the other at the end.
        void Move(int by) => After(_module.MoveItem(set.Id, at, by), $"{(by < 0 ? "up" : "down")} {at + by}", $"{(by < 0 ? "down" : "up")} {at + by}");
        var up = Keyed($"up {at}", Look.Button("Up", $"Move {name} up", () => Move(-1)));
        up.IsEnabled = at > 0;
        var down = Keyed($"down {at}", Look.Button("Down", $"Move {name} down", () => Move(1)));
        down.IsEnabled = at < set.Items.Count - 1;
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        buttons.Children.Add(Keyed($"remove {at}", Look.Button("Remove", $"Remove {name} from {set.Name}",
            () => After(_module.RemoveItem(set.Id, at), $"remove {at}", $"remove {at - 1}", "add-app"))));

        var line = new Grid { Margin = new Thickness(0, Space.Md, 0, 0) };
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(buttons, 1);
        words.Margin = new Thickness(0, 0, Space.Md, 0);
        line.Children.Add(words);
        line.Children.Add(buttons);
        return line;
    }

    private StackPanel AppPicker(AppSet set)
    {
        var panel = new StackPanel();
        var find = Look.Field("Find an app", 320, 60);
        find.Tag = "find";
        find.Text = _typed;
        find.CaretIndex = _typed.Length;
        panel.Children.Add(Look.Labelled("Find an app", find));

        var hint = Look.Hint("");
        var results = new WrapPanel { Margin = new Thickness(0, Space.Sm, 0, 0) };
        panel.Children.Add(hint);
        panel.Children.Add(results);

        find.TextChanged += (_, _) =>
        {
            _typed = find.Text;
            Fill();
        };
        OnKeys(find, () => results.Children.OfType<Button>().FirstOrDefault()?.Focus(), () => Stop());
        Fill();
        return panel;

        void Stop()
        {
            StopAdding();
            Refresh();
            FocusSoon(() => ByKey("add-app"));
        }

        void Fill()
        {
            results.Children.Clear();
            if (_apps is null)
            {
                hint.Text = "Reading the list of apps…";
                return;
            }

            var found = Matching(_apps, _typed);
            var shown = found.Take(MostShown).ToList();

            Look.Say(hint, found.Count == 0 ? "No app is called that."
                : found.Count > shown.Count ? $"{found.Count} apps. Type part of a name to see fewer."
                : found.Count == 1 ? "1 app." : $"{found.Count} apps.");

            foreach (var app in shown)
            {
                // Two versions of one app are usually two entries with one name.
                var others = shown.Where(a => a != app && a.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                var byProgram = app.Program.Length > 0 && others.TrueForAll(a => a.Program != app.Program);
                var label = others.Count == 0 ? app.Name : $"{app.Name} ({(byProgram ? app.Program : app.Id)})";

                var button = Look.Button(label, $"Add {label}", () =>
                {
                    StopAdding();
                    After(_module.AddItem(set.Id, SetItems.App(app)), "add-app");
                });
                button.Margin = new Thickness(0, 0, Space.Sm, Space.Sm);
                results.Children.Add(button);
            }
        }
    }

    /// <summary>Every word typed has to be in the name. Names that begin with it come first.</summary>
    internal static List<InstalledApp> Matching(IReadOnlyList<InstalledApp> apps, string typed)
    {
        var words = typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return
        [
            .. apps.Where(a => words.All(w => a.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                .OrderByDescending(a => words.Length > 0 && a.Name.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase)),
        ];
    }

    private StackPanel AddressField(AppSet set)
    {
        var address = Look.Field("Web address", 320, SetItems.LongestTarget);
        address.Tag = "address";
        address.Text = _typed;
        address.Margin = new Thickness(0, 0, Space.Sm, 0);
        address.TextChanged += (_, _) => _typed = address.Text;
        OnKeys(address, () => AddAddress(set.Id), () =>
        {
            StopAdding();
            Refresh();
            FocusSoon(() => ByKey("add-address"));
        });

        var line = new WrapPanel();
        line.Children.Add(address);
        line.Children.Add(Look.Button("Add", "Add this web address", () => AddAddress(set.Id)));
        return Look.Labelled("Web address, such as example.com", line);
    }

    // ---- pieces ----

    private static void OnKeys(TextBox box, Action enter, Action? escape) => box.KeyDown += (_, e) =>
    {
        var act = e.Key == Key.Enter ? enter : e.Key == Key.Escape ? escape : null;
        if (act is null) return;
        e.Handled = true;
        act();
    };

    private static Button Keyed(string key, Button button)
    {
        button.Tag = key;
        return button;
    }

    private Control? ByKey(string key) => Under(_rows).FirstOrDefault(c => c.Tag as string == key);

    private static IEnumerable<Control> Under(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is Control control) yield return control;
            else foreach (var below in Under(child)) yield return below;
        }
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        Style = Look.Find("SubHeading"),
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static TextBlock Small(string text)
    {
        var small = Look.Hint(text);
        small.Margin = default;
        return small;
    }

    private static WrapPanel Buttons(params Button[] buttons)
    {
        var line = new WrapPanel { Margin = new Thickness(0, Space.Md, 0, 0) };
        foreach (var button in buttons) line.Children.Add(button);
        return line;
    }

    private static Border Shell(UIElement inside)
    {
        var row = new Border { Child = inside, Padding = new Thickness(0, Space.Md, 0, Space.Md), BorderThickness = new Thickness(0, 0, 0, 1) };
        row.SetResourceReference(Border.BorderBrushProperty, "Line");
        return row;
    }

    private static string KindOf(SetItem item) => item.Kind switch
    {
        SetItemKind.App => "App",
        SetItemKind.File => "File",
        SetItemKind.Folder => "Folder",
        _ => "Web address",
    };

    /// <summary>What it opens, and not what it is called: the one thing a list from elsewhere cannot make up.</summary>
    private static string InFull(SetItem item) => item.Kind == SetItemKind.App
        ? item.AppName.Length > 0 ? $"{item.Target}, which it calls {item.AppName}" : item.Target
        : SetItems.PathOf(item);
}
