// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;
using System.Xml;

namespace Islet.Modules.TextReplace;

/// <summary>
/// Apple text-replacement lists, in the XML property-list format.
///
/// macOS keeps the list under NSUserDictionaryReplacementItems in
/// ~/Library/Preferences/.GlobalPreferences.plist, as an array of dictionaries:
///
/// <code>
///   &lt;dict&gt;
///     &lt;key&gt;on&lt;/key&gt;      &lt;integer&gt;1&lt;/integer&gt;
///     &lt;key&gt;replace&lt;/key&gt; &lt;string&gt;omw&lt;/string&gt;
///     &lt;key&gt;with&lt;/key&gt;    &lt;string&gt;On my way!&lt;/string&gt;
///   &lt;/dict&gt;
/// </code>
///
/// Different macOS versions spell the keys replace/with or shortcut/phrase, so both
/// are accepted. Binary plists are NOT supported: macOS writes XML when the list is
/// dragged out of System Settings, and a second parser for bplist00 would buy
/// nothing.
/// </summary>
public static class ApplePlist
{
    public static bool LooksLikePlist(string path)
    {
        if (IsBinaryPlist(path)) return true;   // detected so the caller can say why

        var extension = Path.GetExtension(path);
        return extension.Equals(".plist", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBinaryPlist(string path)
    {
        try
        {
            using var file = File.OpenRead(path);

            Span<byte> head = stackalloc byte[6];
            return file.ReadAtLeast(head, 6, throwOnEndOfStream: false) == 6
                && head.SequenceEqual("bplist"u8);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static List<Replacement> ReadFile(string path, out int skipped)
    {
        skipped = 0;
        var result = new List<Replacement>();

        // The file is untrusted input, so nothing external is ever resolved.
        //
        // Ignore, not Prohibit. A real macOS export opens with Apple's DOCTYPE line,
        // and Prohibit throws on the sight of it — which would have rejected every
        // genuine export while passing a hand-written test fixture that had no
        // DOCTYPE. Ignore skips the declaration without processing it: no entity
        // expansion, no network fetch, and the file still parses.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
        };

        var document = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(path, settings))
        {
            document.Load(reader);
        }

        // Every <dict> anywhere in the document that carries a replace/with pair.
        // Position-independence means this works whether the export is the whole
        // .GlobalPreferences file or just the extracted array.
        foreach (XmlNode dictionary in document.GetElementsByTagName("dict"))
        {
            string? trigger = null;
            string? expansion = null;
            var enabled = true;

            var child = dictionary.FirstChild;
            while (child is not null)
            {
                if (child.NodeType == XmlNodeType.Element
                    && string.Equals(child.Name, "key", StringComparison.Ordinal))
                {
                    var key = child.InnerText.Trim();
                    var value = NextElement(child);

                    if (value is not null)
                    {
                        if (key.Equals("replace", StringComparison.OrdinalIgnoreCase)
                            || key.Equals("shortcut", StringComparison.OrdinalIgnoreCase))
                        {
                            trigger = value.InnerText;
                        }
                        else if (key.Equals("with", StringComparison.OrdinalIgnoreCase)
                                 || key.Equals("phrase", StringComparison.OrdinalIgnoreCase))
                        {
                            expansion = value.InnerText;
                        }
                        else if (key.Equals("on", StringComparison.OrdinalIgnoreCase))
                        {
                            var text = value.InnerText.Trim();
                            if (value.Name == "false" || text == "0") enabled = false;
                        }

                        child = value;
                    }
                }

                child = child.NextSibling;
            }

            if (trigger is null || expansion is null) continue;
            if (trigger.Trim().Length == 0 || !enabled) { skipped++; continue; }

            result.Add(new Replacement(trigger.Trim(), expansion));
        }

        return result;
    }

    /// <summary>
    /// Writes the list in the shape macOS reads back, so an export can be dropped
    /// into .GlobalPreferences or imported by anything that understands Apple's
    /// format.
    /// </summary>
    public static string Write(IEnumerable<Replacement> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n");
        text.Append("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" ");
        text.Append("\"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\r\n");
        text.Append("<plist version=\"1.0\">\r\n");
        text.Append("<dict>\r\n");
        text.Append("\t<key>NSUserDictionaryReplacementItems</key>\r\n");
        text.Append("\t<array>\r\n");

        foreach (var row in rows)
        {
            text.Append("\t\t<dict>\r\n");
            text.Append("\t\t\t<key>on</key>\r\n\t\t\t<integer>1</integer>\r\n");
            text.Append("\t\t\t<key>replace</key>\r\n\t\t\t<string>").Append(Escape(row.Trigger)).Append("</string>\r\n");
            text.Append("\t\t\t<key>with</key>\r\n\t\t\t<string>").Append(Escape(row.Expansion)).Append("</string>\r\n");
            text.Append("\t\t</dict>\r\n");
        }

        text.Append("\t</array>\r\n");
        text.Append("</dict>\r\n");
        text.Append("</plist>\r\n");
        return text.ToString();
    }

    private static string Escape(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal)
             .Replace("<", "&lt;", StringComparison.Ordinal)
             .Replace(">", "&gt;", StringComparison.Ordinal);

    private static XmlNode? NextElement(XmlNode node)
    {
        var next = node.NextSibling;
        while (next is not null && next.NodeType != XmlNodeType.Element) next = next.NextSibling;
        return next;
    }
}
