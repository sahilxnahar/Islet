// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Automation;
using System.Windows.Controls;
using Islet.Core;
using Islet.Shared;

namespace Islet.Modules.Preview;

/// <summary>What the keys do, the one choice there is, and what it does not do.</summary>
internal sealed class PreviewSettingsView : UserControl
{
    internal PreviewSettingsView(PreviewModule module)
    {
        var page = new StackPanel();
        Content = page;

        var keys = Look.Card(page, Tr("HOW IT WORKS"));
        Key(Tr("Space"), Tr("Shows the file that is selected in File Explorer or on the desktop. Again, and it closes."));
        Key(Tr("Arrow keys"), Tr("Go to the next file. The preview follows whatever you select."));
        Key(Tr("Escape"), Tr("Closes it."));
        Key(Tr("Page Up, Page Down"), Tr("Go through a long document, once you have clicked in the preview."));

        var trouble = Look.Text("", "Warn");
        trouble.Margin = new System.Windows.Thickness(0, Space.Md, 0, 0);
        keys.Children.Add(Look.Tick(Tr("Use the Space key"), module.Options.UseSpace, on =>
        {
            module.UseSpace(on);
            Refused();
        }));
        keys.Children.Add(Look.Hint(Tr("Without it, use the search in Islet, or give it a shortcut of your own on the Shortcuts page. Both of those put the keyboard in the preview.")));
        keys.Children.Add(trouble);
        Refused();
        if (PreviewModule.OtherPreview() is { } other)
        {
            var both = Look.Text(Tr($"Also running, and able to show files on Space: {other}. If more than one window opens, switch Space off in the others or here."), "Warn");
            both.Margin = new System.Windows.Thickness(0, Space.Sm, 0, 0);
            keys.Children.Add(both);
        }

        var space = Look.Card(page, Tr("SPACE IS STILL SPACE"));
        space.Children.Add(Look.Hint(Tr("While you rename a file, search, or type in the address bar, Space only writes a space. The same when you type a name to jump to a file: Islet waits until two seconds after the last letter.")));
        space.Children.Add(Look.Hint(Tr("Islet never takes the key away from File Explorer. When it cannot tell where you are typing, it does nothing.")));

        var shows = Look.Card(page, Tr("WHAT IT SHOWS"));
        shows.Children.Add(Look.Hint(Tr("Pictures, PDF pages, text, code, Markdown, tables from CSV files, sound and film, what is inside a zip, and the size and contents of a folder. For anything else, its details.")));
        shows.Children.Add(Look.Hint(Tr("HEIC and WebP pictures need the free extensions from the Microsoft Store, and some films need a codec.")));

        var never = Look.Card(page, Tr("WHAT IT NEVER DOES"));
        never.Children.Add(Look.Hint(Tr("It runs nothing that is in a file. A web page is shown as its text, and pictures from the internet are not fetched.")));
        never.Children.Add(Look.Hint(Tr("It does not download a file that is only online, and it never keeps a file open: you can rename, move or delete it while you look at it.")));
        never.Children.Add(Look.Hint(Tr("Opening something that can run a program or change a setting asks you first.")));

        void Key(string key, string does)
        {
            var row = new DockPanel { Margin = new System.Windows.Thickness(0, Space.Sm, 0, 0) };
            var name = Look.Text(key, "Ink");
            name.MinWidth = 160;
            name.FontWeight = System.Windows.FontWeights.SemiBold;
            row.Children.Add(name);
            row.Children.Add(Look.Text(does, "InkSoft"));
            keys.Children.Add(row);
        }

        void Refused() => Look.Say(trouble, module.KeysRefused ? Tr("Windows did not let Islet hear the Space key. Switch this off and on again to try once more.") : "", AutomationLiveSetting.Assertive);
    }
}
