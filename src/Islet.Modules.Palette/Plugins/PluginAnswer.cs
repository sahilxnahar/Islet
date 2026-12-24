// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Islet.Modules.Palette.Plugins;

/// <summary>
/// All that a result may ask of Islet.
///
/// Two things that are harmless without looking, once it can be seen what they are: text
/// goes on the clipboard, a web address opens in the browser. And one that is no request
/// of Islet's at all, which is to be run again and told that this one was chosen, so that
/// a plug-in that does something does it when Enter is pressed and not at every letter.
///
/// Not here, on purpose: opening a file or starting a program, since a row could say one
/// thing and start another; pasting or pressing keys, since the window behind would get it;
/// changing a setting of Islet's; and typing into the box, which would let it lead on to
/// something that is not its own. A plug-in can do most of that itself, being a program.
/// What it cannot do is have Islet do it under Islet's name.
/// </summary>
internal enum PluginAct
{
    Nothing = 0,
    Copy = 1,
    Open = 2,
    Run = 3,
}

/// <summary>One line of an answer.</summary>
/// <param name="Value">What to copy, the address to open, or what to be told when it is run again.</param>
/// <param name="Host">For an address, whose it is.</param>
internal sealed record PluginResult(string Title, string Detail, PluginAct Act, string Value, string Host = "");

/// <summary>
/// What is said to a plug-in and what it says back: one line of JSON each way.
/// </summary>
internal static class PluginAnswer
{
    internal const int MostBytes = 64 * 1024;

    /// <summary>More than are ever shown.</summary>
    internal const int MostResults = 20;

    internal const int LongestTyped = 1000;

    private const int LongestTitle = 200, LongestDetail = 300, LongestCopy = 20_000, LongestAddress = 2000, LongestRun = 2000;

    /// <summary>
    /// Everything that is not plain ASCII is written as an escape, so that a script reads it
    /// right whatever code page its input happens to be in.
    /// </summary>
    private static readonly JsonWriterOptions Escaped = new() { Encoder = JavaScriptEncoder.Default };

    public static byte[] Question(string keyword, string typed) => Line("results", keyword, "text", typed);

    public static byte[] Order(string keyword, string run) => Line("run", keyword, "run", run);

    private static byte[] Line(string ask, string keyword, string name, string value)
    {
        using var line = new MemoryStream();
        using (var json = new Utf8JsonWriter(line, Escaped))
        {
            json.WriteStartObject();
            json.WriteNumber("format", PluginManifest.Format);
            json.WriteString("ask", ask);
            json.WriteString("keyword", keyword);
            json.WriteString(name, value);
            json.WriteEndObject();
        }

        line.WriteByte((byte)'\n');
        return line.ToArray();
    }

    /// <exception cref="PluginProblem">With what is wrong with it.</exception>
    public static IReadOnlyList<PluginResult> Results(ReadOnlyMemory<byte> said) => Read(said, root =>
    {
        Knows(root, "The answer", "results");
        if (!root.TryGetProperty("results", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new PluginProblem("The answer has no list of \"results\".");

        return (IReadOnlyList<PluginResult>)list.EnumerateArray().Take(MostResults).Select(One).ToList();
    });

    /// <summary>What it has to say after doing something. Nothing is fine.</summary>
    /// <exception cref="PluginProblem">With what is wrong with it.</exception>
    public static string Message(ReadOnlyMemory<byte> said) =>
        said.Span.Trim(" \r\n\t"u8).Length == 0
            ? string.Empty
            : Read(said, root =>
            {
                Knows(root, "The answer", "message");
                return PlainText.Line(Text(root, "message", int.MaxValue), 120);
            });

    private static T Read<T>(ReadOnlyMemory<byte> said, Func<JsonElement, T> read)
    {
        if (said.Span.StartsWith(Encoding.UTF8.Preamble)) said = said[Encoding.UTF8.Preamble.Length..];
        if (said.Length == 0) throw new PluginProblem("It ended without an answer.");

        try
        {
            using var document = JsonDocument.Parse(said, new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
            return read(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new PluginProblem("Its answer is not JSON that can be read.");
        }
    }

    private static PluginResult One(JsonElement result)
    {
        Knows(result, "A result", "title", "detail", "copy", "open", "run");

        var title = PlainText.Line(Text(result, "title", int.MaxValue), LongestTitle);
        if (title.Length == 0) throw new PluginProblem("A result has no \"title\".");
        var detail = PlainText.Line(Text(result, "detail", int.MaxValue), LongestDetail);

        var (copy, open, run) = (Text(result, "copy", LongestCopy), Text(result, "open", LongestAddress), Text(result, "run", LongestRun));
        if (new[] { copy, open, run }.Count(asked => asked is not null) > 1)
            throw new PluginProblem("A result can have one of \"copy\", \"open\" and \"run\", and not two.");

        if (copy is not null) return new PluginResult(title, detail, PluginAct.Copy, Copyable(copy));
        if (run is not null) return new PluginResult(title, detail, PluginAct.Run, run);
        if (open is null) return new PluginResult(title, detail, PluginAct.Nothing, string.Empty);

        var address = Address(open);
        return new PluginResult(title, detail, PluginAct.Open, address.AbsoluteUri, Host(address));
    }

    /// <summary>
    /// A web address and nothing else. The shell opens what it is given with whatever is
    /// registered for the word before the colon, and there are hundreds of those.
    /// </summary>
    internal static Uri Address(string written)
    {
        if (!Uri.TryCreate(written, UriKind.Absolute, out var address)
            || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps)
            || address.Host.Length == 0)
            throw new PluginProblem("\"open\" has to be a whole address that begins with http:// or https://.");

        // "https://bank.example@elsewhere.example" goes elsewhere.
        if (address.UserInfo.Length > 0) throw new PluginProblem("\"open\" may not have a name in front of the site, because it hides which site it is.");

        return address;
    }

    /// <summary>
    /// As it is looked up. A site called pаypal with a Russian "а" shows as xn--pypal-4ve.
    /// </summary>
    private static string Host(Uri address) => address.IdnHost + (address.IsDefaultPort ? string.Empty : $":{address.Port}");

    /// <summary>
    /// Every character but the ones a terminal would take for a key: an escape or a
    /// backspace in the middle of some text is there to be pasted into one.
    /// </summary>
    private static string Copyable(string text) =>
        string.Concat(text.Where(letter => !char.IsControl(letter) || letter is '\r' or '\n' or '\t'));

    private static void Knows(JsonElement element, string what, params ReadOnlySpan<string> properties)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new PluginProblem($"{what} is not written as {{ … }}.");
        foreach (var property in element.EnumerateObject())
        {
            if (!properties.Contains(property.Name))
                throw new PluginProblem($"{what} has \"{PlainText.Line(property.Name, 30)}\", which Islet does not know.");
        }
    }

    private static string? Text(JsonElement element, string property, int most)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        if (value.ValueKind != JsonValueKind.String) throw new PluginProblem($"\"{property}\" has to be text in quotes.");

        var text = value.GetString()!;
        return text.Length <= most ? text : throw new PluginProblem($"\"{property}\" is longer than {most} characters.");
    }
}
