// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Islet.Languages.Tool;

/// <summary>
/// Finds text in a page.
///
/// Which attributes hold text is known, so there is little guessing here. What matters is
/// whether PageText.Translate will reach it: it walks a page that has been built, and what
/// is in a template or a style has not been.
/// </summary>
internal static partial class PageReader
{
    /// <summary>The same list as <c>PageText.Said</c>, by the names a page uses. A check compares them.</summary>
    internal static readonly string[] Said =
        ["Text", "Content", "Header", "ToolTip", "Title", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.ItemStatus"];

    private static readonly string[] NotYetBuilt =
        ["DataTemplate", "ControlTemplate", "ItemsPanelTemplate", "HierarchicalDataTemplate", "Style", "ResourceDictionary"];

    /// <param name="file">For the messages.</param>
    /// <param name="source">The page.</param>
    /// <param name="code">The code behind it, or null.</param>
    /// <param name="isConverted">Whether text that is out of reach is a problem or only a number.</param>
    /// <param name="into">Where it goes.</param>
    internal static void Read(string file, string source, string? code, bool isConverted, Findings into)
    {
        XDocument page;
        try
        {
            page = XDocument.Parse(source, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            into.Problems.Add(new Problem(file, ex.LineNumber, $"cannot be read: {ex.Message}"));
            return;
        }

        var isTranslated = code?.Contains("PageText.Translate(this)", StringComparison.Ordinal) == true;
        var hasText = false;

        foreach (var element in page.Descendants())
        {
            var outOfReach = element.AncestorsAndSelf().Any(static e =>
                Array.IndexOf(NotYetBuilt, e.Name.LocalName) >= 0 || e.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal));

            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration) continue;

                var name = attribute.Name.LocalName;

                if (WrittenOut().Match(attribute.Value) is { Success: true } extension)
                {
                    into.Texts.Add(new Text(Kind.Wrapped, file, LineOf(attribute), extension.Groups["text"].Value.Replace("\\'", "'", StringComparison.Ordinal))
                    {
                        InPage = true,
                        Meaning = extension.Groups["meaning"] is { Success: true } meaning ? meaning.Value : null,
                    });
                    continue;
                }

                // In a style the property is named beside the value and not by it.
                var property = element.Name.LocalName == "Setter" && name == "Value" ? (string?)element.Attribute("Property") : name;
                var value = attribute.Value.StartsWith("{}", StringComparison.Ordinal) ? attribute.Value[2..] : attribute.Value;

                if (value.StartsWith('{') || !value.Any(char.IsLetter)) continue;

                if (property is not null && Array.IndexOf(Said, property) >= 0)
                {
                    if (IsSaid(element, property)) Take(attribute, value, outOfReach);
                }

                // An attribute of a control of our own, or one nobody thought of.
                else if (CodeReader.IsSentence(value) && !Structural().IsMatch(name)) Take(attribute, value, reached: false);
            }

            foreach (var text in element.Nodes().OfType<XText>())
            {
                var value = Spaces().Replace(text.Value, " ").Trim();
                if (!value.Any(char.IsLetter) || element.Name.LocalName is "Double" or "String" or "Color" or "Boolean" or "Thickness") continue;

                if (element.HasElements && isConverted)
                {
                    into.Problems.Add(new Problem(file, LineOf(text),
                        $"\"{Short(value)}\" is part of a sentence that continues in another Run. Make it one sentence, or set it from code."));
                }

                Take(text, value, outOfReach);
            }

            void Take(IXmlLineInfo at, string value, bool outOfReach = false, bool reached = true)
            {
                // The program's own name is the same in every language.
                if (value == "Islet") return;

                outOfReach |= !reached;
                hasText |= !outOfReach;

                into.Texts.Add(new Text(isTranslated && !outOfReach ? Kind.Wrapped : Kind.Shown, file, LineOf(at), Placeholders(value)) { InPage = true });

                if (isConverted && outOfReach)
                {
                    into.Problems.Add(new Problem(file, LineOf(at),
                        $"\"{Short(value)}\" is where PageText.Translate cannot reach. Write it as {{l:Tr '…'}}, or set it from code."));
                }
            }
        }

        if (isConverted && hasText && !isTranslated)
        {
            into.Problems.Add(new Problem(file, 1, "has text on it, and its code never says PageText.Translate(this) after InitializeComponent()."));
        }

        static string Placeholders(string value) => Core.Languages.Placeholders.Escape(value);
    }

    private static bool IsSaid(XElement element, string property) =>
        // What is in a text box belongs to whoever is typing in it.
        !(property == "Text" && element.Name.LocalName is "TextBox" or "ComboBox") &&
        !(property == "Title" && element.Name.LocalName is not ("Window" or "Page"));

    internal static string Short(string text) => text.Length <= 60 ? text : text[..57] + "…";

    private static int LineOf(IXmlLineInfo at) => at.HasLineInfo() ? at.LineNumber : 1;

    [GeneratedRegex(@"^\{\w+:Tr\s+(Text\s*=\s*)?('(?<text>(\\'|[^'])*)'|(?<text>[^,}']+?))\s*(,\s*Meaning\s*=\s*('(?<meaning>[^']*)'|(?<meaning>[^,}']+?))\s*)?\}$")]
    private static partial Regex WrittenOut();

    /// <summary>Long values that are never sentences: names of fonts, shapes, classes, bindings.</summary>
    [GeneratedRegex(@"^(Class|Name|Key|FontFamily|Data|Margin|Padding|Points|Source|Uri|TargetType|Property|DataType|ClassModifier|Tag|Storyboard\..*|Path|StrokeDashArray|KeySpline|Uid|InputScope|Figures|Value|Values)$")]
    private static partial Regex Structural();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
