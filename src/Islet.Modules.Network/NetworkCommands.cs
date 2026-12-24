// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Collections.Generic;
using Islet.Core;

namespace Islet.Modules.Network;

/// <summary>
/// What the command palette can ask for.
///
/// <para>There is deliberately no "Run the speed test" command. A command runs the moment
/// it is chosen, and the one thing the test must never do is start before the user has read
/// what it contacts and how much it spends. Both commands here open the page, where that
/// sentence is.</para>
///
/// <para>The network's name is never in a title or a subtitle, for the same reason it is
/// not in the copied text: other people can see the command palette.</para>
/// </summary>
public sealed partial class NetworkModule : IOffersCommands
{
    private const string Words = "network wifi wi-fi internet connection ip address dns router signal";

    public IEnumerable<ModuleCommand> Commands()
    {
        yield return new ModuleCommand
        {
            Id = "network.show",
            Title = "Connection details",
            Subtitle = "Wi-Fi or cable, signal, band, addresses",
            Glyph = Glyph,
            Keywords = Words + " open show details",
            OpensWindow = true,
            Run = context =>
            {
                context.OpenPage?.Invoke(Name);
                return null;
            },
        };

        yield return new ModuleCommand
        {
            Id = "network.speed",
            Title = "Open the speed test",
            Subtitle = "Opens the page; the test runs when you press Run",
            Glyph = "\uE9D9",
            Keywords = Words + " speed test bandwidth download upload latency ping",
            OpensWindow = true,
            Run = context =>
            {
                context.OpenPage?.Invoke(Name);
                return null;
            },
        };
    }
}
