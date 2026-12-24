// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

// Islet.Core has no WPF in it and is not about to: the sensor helper uses it too. So this
// file is empty when Islet.Core is built, and Languages.targets builds it into each
// converted project that has pages, the way the files in src\Shared are.
//
// Not translated: it has no text of its own, only everybody else's.
#if ISLET_PAGES
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;

// Some projects have Windows Forms in scope as well, and it has these two of its own.
using DataGrid = System.Windows.Controls.DataGrid;
using ListView = System.Windows.Controls.ListView;

namespace Islet.Core.Languages;

/// <summary>
/// Translates a page written in XAML, in one line of its constructor:
/// <code>
/// InitializeComponent();
/// PageText.Translate(this);
/// </code>
/// The XAML itself stays as it is, in English, which is what makes this worth doing: a
/// page being redesigned and a page being translated do not touch the same lines.
///
/// It changes only text that is written out in the file. Straight after
/// InitializeComponent there is no other kind, and a binding is not text. What it cannot
/// see is anything inside a template or a style, because those are not built yet; there,
/// write <c>Text="{l:Tr 'Copied'}"</c>. The tool says which.
/// </summary>
internal static class PageText
{
    /// <summary>
    /// Everything on a page that is read or heard. The tool has the same list, and a check
    /// that the two agree.
    /// </summary>
    internal static readonly DependencyProperty[] Said =
    [
        TextBlock.TextProperty,
        Run.TextProperty,
        AccessText.TextProperty,
        ContentControl.ContentProperty,
        HeaderedContentControl.HeaderProperty,
        HeaderedItemsControl.HeaderProperty,
        GridViewColumn.HeaderProperty,
        DataGridColumn.HeaderProperty,
        FrameworkElement.ToolTipProperty,
        FrameworkContentElement.ToolTipProperty,
        Window.TitleProperty,
        AutomationProperties.NameProperty,
        AutomationProperties.HelpTextProperty,
        AutomationProperties.ItemStatusProperty,
    ];

    internal static void Translate(DependencyObject page)
    {
        // In English there is nothing to do, and this is nearly everybody's.
        if (LanguageChoice.Current == "en") return;

        Visit(page);
    }

    private static void Visit(DependencyObject part)
    {
        foreach (var property in Said)
        {
            if (part.ReadLocalValue(property) is not string { Length: > 0 } english) continue;

            var said = Words.Tr(english);
            if (!ReferenceEquals(said, english)) part.SetValue(property, said);
        }

        // A copy, because setting text on a TextBlock replaces what is under it.
        foreach (var child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>().ToArray()) Visit(child);

        // These belong to a page and are not under it.
        if (part is FrameworkElement { ContextMenu: { } menu }) Visit(menu);
        if (part is FrameworkElement { ToolTip: DependencyObject tip }) Visit(tip);
        if (part is ListView { View: GridView view })
        {
            foreach (var column in view.Columns) Visit(column);
        }

        if (part is DataGrid grid)
        {
            foreach (var column in grid.Columns) Visit(column);
        }
    }
}

/// <summary>
/// <c>{l:Tr 'Copied'}</c>, for text in a template or a style, and for a word with two
/// meanings: <c>{l:Tr Open, Meaning='button'}</c>.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
internal sealed class TrExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")]
    public string Text { get; set; } = text;

    public string? Meaning { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) => Words.Tr(Text, Meaning);
}
#endif
