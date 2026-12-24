// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Modules.Palette.Answers;
using Islet.Modules.Palette.Search;

namespace Islet.Modules.Palette.Plugins;

/// <summary>
/// Plug-ins as rows in the palette. Whatever one says, the picture in front, the words
/// "plug-in" and its name are put there by Islet, on every row and in the same place.
/// </summary>
internal static class PluginRows
{
    /// <summary>A piece of a puzzle. No row of Islet's own has it.</summary>
    internal const string Glyph = "\uEA86";

    /// <summary>
    /// The way in to each command of each one that is on. It types the keyword, as the row
    /// for the clipboard history does. Its words come from the plug-in, so it starts well
    /// behind: with the same name as something of Islet's, it is the second of the two.
    /// </summary>
    public static IEnumerable<PaletteCommand> WaysIn(PluginSet plugins) => plugins.Active.SelectMany(plugin => plugin.Commands.Select(command => new PaletteCommand
    {
        Id = $"plugin.{plugin.Folder}.{command.Keyword}",
        Title = command.Title,
        Subtitle = $"{plugin.Name} plug-in · Or type {command.Keyword}:{(command.Description.Length == 0 ? string.Empty : " · " + command.Description)}",
        From = plugin.Name,
        Glyph = Glyph,
        Keywords = command.Keyword,
        Weight = -40,
        KeptOutOfRecent = true,
        RefillsSearchOnly = true,
        Run = () => CommandOutcome.Search(command.Keyword + ": "),
    }));

    public static IEnumerable<PaletteCommand> For(PluginSet plugins, AskedPlugin asked, PluginReply reply, Action openPage)
    {
        if (reply.Problem is { } problem)
        {
            return
            [
                new PaletteCommand
                {
                    // Islet's own words, and so without the mark.
                    Id = "plugin-trouble",
                    Title = problem,
                    Subtitle = reply.IsOff ? "Enter opens its page, to look at it again" : reply.Message.Length > 0 ? reply.Message : "Enter opens the page with your plug-ins",
                    Glyph = "\uE946",
                    KeptOutOfRecent = true,
                    OpensWindow = true,
                    Verb = "open its page",
                    Run = () =>
                    {
                        openPage();
                        return CommandOutcome.Done;
                    },
                },
            ];
        }

        return reply.Results.Select((result, at) => new PaletteCommand
        {
            Id = $"plugin-result.{at}",
            Title = result.Title,
            Subtitle = $"{asked.Plugin.Name} plug-in{(result.Detail.Length == 0 ? string.Empty : " · " + result.Detail)}",
            From = asked.Plugin.Name,
            Glyph = Glyph,
            KeptOutOfRecent = true,

            // The browser may take a while to come up.
            TakesItsTime = result.Act == PluginAct.Open,
            Working = result.Act == PluginAct.Run ? $"The plug-in \"{asked.Plugin.Name}\" is working on it…    Esc to close" : null,
            Verb = result.Act switch
            {
                PluginAct.Copy => "copy",
                PluginAct.Open => "open " + result.Host,
                PluginAct.Run => $"have \"{asked.Plugin.Name}\" do it",
                _ => "close",
            },
            Run = result.Act switch
            {
                PluginAct.Copy => () => Copy(asked.Plugin, result),
                PluginAct.Open => () => Opening.Address(PluginAnswer.Address(result.Value)),
                PluginAct.Run => () => Tell(plugins, asked, result),
                _ => static () => CommandOutcome.Done,
            },
        });
    }

    /// <summary>Says how what was copied begins, which need not be what the row said.</summary>
    private static CommandOutcome Copy(Approval plugin, PluginResult result) => CommandOutcome.Say(
        AnswerClipboard.Put(result.Value, isSecret: false)
            ? $"Copied from the plug-in \"{plugin.Name}\": {PlainText.Line(result.Value, 60)}"
            : "It could not be copied. Another program may be using the clipboard.");

    private static CommandOutcome Tell(PluginSet plugins, AskedPlugin asked, PluginResult result)
    {
        var reply = plugins.Tell(asked.Plugin, asked.Keyword, result.Value);
        if (reply.Stopped) return CommandOutcome.Done;
        if (reply.Problem is { } problem) return CommandOutcome.Say(reply.Message.Length == 0 ? problem + "." : $"{problem}. {reply.Message}");

        return CommandOutcome.Say($"The plug-in \"{asked.Plugin.Name}\"{(reply.Message.Length == 0 ? " is done." : " says: " + reply.Message)}");
    }
}
