// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using Islet.Languages.Tool;

namespace Islet.Languages.Tests;

/// <summary>A real page, and the setting. Neither is shown: they are built, measured and read.</summary>
internal static partial class Checks
{
    private static void PageChecks()
    {
        Section("Translating a page");

        Eq("the tool and the page have the same list of what is said",
            string.Join(" ", PageReader.Said.Order()),
            string.Join(" ", PageText.Said.Select(static p => p.OwnerType == typeof(AutomationProperties) ? $"AutomationProperties.{p.Name}" : p.Name).Distinct().Order()));

        // What the tool finds on the page, so that this is also a check of the tool.
        var findings = new Findings();
        PageReader.Read("TestPage.xaml", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestPage.xaml.txt")), "PageText.Translate(this)", isConverted: true, findings);
        Eq("nothing on it is out of reach", 0, findings.Problems.Count);

        var file = Catalogue.Template("Test", Catalogue.Entries(findings));
        file["Language"] = "hi";
        foreach (var entry in file.Entries) entry.Forms = entry.English.StartsWith("Nobody", StringComparison.Ordinal) ? [""] : [$"‹{entry.English}›"];
        File.WriteAllText(Path.Combine(Folder, "hi", "Test.po"), file.Write());

        LanguageChoice.Use("en");
        Eq("in English the page is as it was written", "An attribute", new TestPage().Attribute.Text);

        LanguageChoice.Use("hi");
        var page = new TestPage { Tag = "An attribute" };
        page.Measure(new Size(600, 900));
        page.Arrange(new Rect(0, 0, 600, 900));
        page.UpdateLayout();

        Eq("text in an attribute", "‹An attribute›", page.Attribute.Text);
        Eq("text between the tags", "‹Between the tags›", new TextRange(page.Inside.ContentStart, page.Inside.ContentEnd).Text);
        Eq("a run", "‹A run›", ((Run)page.Runs.Inlines.FirstInline).Text);
        Eq("a binding is left alone, even to something that could be translated", "An attribute", page.Bound.Text);
        Eq("a button", "‹Press me›", page.Press.Content);
        Eq("its tip", "‹What it does›", page.Press.ToolTip);
        Eq("what a screen reader calls it", "‹Press the button›", AutomationProperties.GetName(page.Press));
        Eq("and says about it", "‹Some help›", AutomationProperties.GetHelpText(page.Press));
        Eq("its menu", "‹In a menu›", ((MenuItem)page.Press.ContextMenu!.Items[0]!).Header);
        Eq("a word with a meaning", "‹Open›", page.Verb.Content);
        Eq("a check box", "‹Tick me›", page.Tick.Content);
        Eq("a list", "‹First of the list›", ((ComboBoxItem)page.List.Items[0]!).Content);
        Eq("a group", "‹A group›", page.Group.Header);
        Eq("something closed", "‹Opens›", page.Nested.Header);
        Eq("and what is inside it", "‹Deep inside›", page.Deep.Text);
        Eq("what somebody typed is theirs", "Somebody typed this", page.Typed.Text);
        Eq("a grid's column", "‹A column›", page.Grid.Columns[0].Header);
        Eq("a list's column", "‹Another column›", ((GridView)page.Listing.View).Columns[0].Header);
        Eq("text in a template", "‹In a template, isn't it›", ((TextBlock)((DataTemplate)page.Resources["Row"]).LoadContent()).Text);
        Eq("a sentence nobody has translated", "Nobody has translated this", page.Untranslated.Text);

        LanguageChoice.Use(PretendLanguage.Code);
        var pretend = new TestPage();
        Check("in the made-up language everything is marked once",
            pretend.Attribute.Text.StartsWith("[Å", StringComparison.Ordinal) && !pretend.Attribute.Text[1..].Contains('[', StringComparison.Ordinal) &&
            pretend.Verb.Content is string verb && verb.Count(static c => c == '[') == 1);
    }

    private static void PickerChecks()
    {
        Section("The setting");

        Write("hi", "msgid \"Language\"\nmsgstr \"भाषा\"\n", file: LanguageChoice.AboutFile, about: "\"X-Islet-Name: हिन्दी\\n\"\n\"X-Islet-Status: draft\\n\"");
        File.Delete(LanguageChoice.FilePath);
        LanguageChoice.Use("en");

        var restarted = 0;
        var picker = new LanguagePicker(() => restarted++);
        var parts = ((StackPanel)picker.Content).Children;
        var (list, says, again) = ((ComboBox)parts[0]!, (TextBlock)parts[1]!, (Button)parts[2]!);

        Eq("it begins on Windows' own language", "", ((ComboBoxItem)list.SelectedItem).Tag);
        Check("which it names", ((string)((ComboBoxItem)list.Items[0]!).Content).StartsWith("Same as Windows (", StringComparison.Ordinal));
        Eq("English is always there", "English", ((ComboBoxItem)list.Items[1]!).Content);
        Check("a language is under its own name, and says if it is not finished",
            list.Items.Cast<ComboBoxItem>().Any(static i => i.Content is "हिन्दी (not finished)") && list.Items.Cast<ComboBoxItem>().Any(static i => i.Content is "français"));
        Eq("the list has a name to be heard by", "Language", AutomationProperties.GetName(list));
        Check("there is nothing to restart for", again.Visibility == Visibility.Collapsed);

        list.SelectedItem = list.Items.Cast<ComboBoxItem>().Single(static i => i.Tag is "hi");
        Eq("choosing one saves it", "hi", LanguageChoice.Chosen);
        Check("says when it will happen, and offers it now",
            says.Text.StartsWith("Islet changes language when", StringComparison.Ordinal) && again.Visibility == Visibility.Visible);
        again.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Eq("the button asks for the restart", 1, restarted);

        list.SelectedIndex = 1;
        Check("choosing what is on screen already takes the offer back", again.Visibility == Visibility.Collapsed);
        list.SelectedItem = list.Items.Cast<ComboBoxItem>().Single(static i => i.Tag is "hi");

        LanguageChoice.Use("hi");
        var next = new LanguagePicker();
        var nextParts = ((StackPanel)next.Content).Children;
        Eq("after the restart it is on that one", "hi", ((ComboBoxItem)((ComboBox)nextParts[0]!).SelectedItem).Tag);
        Eq("and is in it", "भाषा", AutomationProperties.GetName((ComboBox)nextParts[0]!));
        Check("with nothing left to restart for", ((Button)nextParts[2]!).Visibility == Visibility.Collapsed);

        LanguageChoice.Chosen = "ta";
        var gone = (ComboBox)((StackPanel)new LanguagePicker().Content).Children[0]!;
        Check("a choice whose files have gone shows as Windows' language, and is not thrown away",
            gone.SelectedIndex == 0 && LanguageChoice.Chosen == "ta");
        File.Delete(LanguageChoice.FilePath);
    }
}
