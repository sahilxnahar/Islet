// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Xml;
using System.Xml.Linq;

namespace Islet.Modules.Startup;

/// <summary>What a scheduled task's own definition says, for the parts that matter here.</summary>
internal sealed record TaskFile(
    bool StartsAtSignIn, TimeSpan? Delay, string? Command, string? ClassId, bool AsAdministrator, bool AsAnotherAccount)
{
    /// <summary>
    /// Null when the definition cannot be read. <paramref name="isMe"/> is given the
    /// account a trigger or a principal names, in whichever form it was written.
    /// </summary>
    internal static TaskFile? Parse(string xml, Func<string, bool> isMe)
    {
        XElement root;
        try
        {
            root = XDocument.Parse(xml).Root!;
        }
        catch (XmlException)
        {
            return null;
        }

        // The namespace differs in nothing but name between task versions, so go by
        // the local name and let any of them in.
        static IEnumerable<XElement> Kids(XElement? of, string name) =>
            of?.Elements().Where(e => e.Name.LocalName == name) ?? [];
        static string? Value(XElement? of, string name) => Kids(of, name).FirstOrDefault()?.Value.Trim();

        TimeSpan? delay = null;
        var starts = false;

        foreach (var trigger in Kids(Kids(root, "Triggers").FirstOrDefault(), "LogonTrigger"))
        {
            if (string.Equals(Value(trigger, "Enabled"), "false", StringComparison.OrdinalIgnoreCase)) continue;
            if (Value(trigger, "UserId") is { Length: > 0 } user && !isMe(user)) continue;

            var wait = Duration(Value(trigger, "Delay"));
            if (!starts || (wait ?? TimeSpan.Zero) < (delay ?? TimeSpan.Zero)) delay = wait;
            starts = true;
        }

        var actions = Kids(root, "Actions").FirstOrDefault();
        var exec = Kids(actions, "Exec").FirstOrDefault();
        var command = Value(exec, "Command");
        if (command is { Length: > 0 })
        {
            // The command is a field of its own, so it is all path. Quoting it says so
            // to the parser, which would otherwise have to guess at the spaces.
            command = $"\"{command.Trim('"')}\" {Value(exec, "Arguments")}".Trim();
        }

        var principal = Kids(Kids(root, "Principals").FirstOrDefault(), "Principal").FirstOrDefault();

        return new TaskFile(
            starts,
            delay,
            command,
            Value(Kids(actions, "ComHandler").FirstOrDefault(), "ClassId"),
            string.Equals(Value(principal, "RunLevel"), "HighestAvailable", StringComparison.OrdinalIgnoreCase),
            Value(principal, "UserId") is { Length: > 0 } account && !isMe(account));
    }

    private static TimeSpan? Duration(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            var time = XmlConvert.ToTimeSpan(text);
            return time > TimeSpan.Zero ? time : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
