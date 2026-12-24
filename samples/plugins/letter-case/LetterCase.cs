// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

// A sample plug-in for Islet's command palette, in C#. It is started once for each
// question, answers it, and ends.
//
// It is written for the compiler that is part of Windows, so that build.ps1 needs nothing
// installed. That one knows C# 5 and no newer.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

internal static class LetterCase
{
    private static int Main()
    {
        // One line of JSON in. Only ASCII, with anything else written as \u1234.
        var json = new JavaScriptSerializer();
        var asked = json.Deserialize<Dictionary<string, object>>(Console.In.ReadLine() ?? "{}");

        object text;
        if (!asked.TryGetValue("text", out text)) return 1;

        // One JSON object out, in UTF-8.
        var answer = json.Serialize(new { results = Results((string)text) });
        using (var output = Console.OpenStandardOutput())
        {
            var bytes = new UTF8Encoding(false).GetBytes(answer);
            output.Write(bytes, 0, bytes.Length);
        }

        return 0;
    }

    private static List<object> Results(string text)
    {
        var results = new List<object>();
        if (text.Length == 0) return results;

        var culture = CultureInfo.CurrentCulture;
        var words = text.Split(new[] { ' ', '\t', '-', '_' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.ToLower(culture)).ToArray();

        Copy(results, text.ToUpper(culture), "Capitals");
        Copy(results, text.ToLower(culture), "Small letters");
        Copy(results, culture.TextInfo.ToTitleCase(text.ToLower(culture)), "Each word with a capital");
        Copy(results, string.Join("-", words), "Joined with hyphens");
        Copy(results, string.Join("_", words), "Joined with underscores");

        // One with nothing to do, only to be read.
        results.Add(new { title = Count(words.Length, "word") + ", " + Count(new StringInfo(text).LengthInTextElements, "character") });

        // And one that opens in the browser. Islet shows which site it is.
        results.Add(new { title = "Look it up", detail = text, open = "https://en.wikipedia.org/w/index.php?search=" + Uri.EscapeDataString(text) });
        return results;
    }

    private static void Copy(List<object> results, string written, string how)
    {
        results.Add(new { title = written, detail = how, copy = written });
    }

    private static string Count(int number, string what)
    {
        return number.ToString(CultureInfo.CurrentCulture) + " " + what + (number == 1 ? "" : "s");
    }
}
