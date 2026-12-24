// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Startup;

/// <summary>What the command palette can ask this module to do. It opens things; it switches nothing off.</summary>
public sealed partial class StartupModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        yield return new ModuleCommand
        {
            Id = "startup.show",
            Title = "What starts when I sign in",
            Subtitle = "And what each one costs",
            Glyph = Glyph,
            Keywords = "boot slow login autostart start programs launch speed",
            OpensWindow = true,
            Run = context =>
            {
                context.OpenPage?.Invoke(Name);
                return null;
            },
        };

        yield return Opens("startup.windows", "Open Windows' startup page", "Windows Settings", "ms-settings:startupapps");
        yield return Opens("startup.tasks", "Open Task Scheduler", "Windows", "taskschd.msc");
    }

    private ModuleCommand Opens(string id, string title, string subtitle, string page) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = Glyph,
        Keywords = "boot login autostart scheduled programs",
        OpensWindow = true,
        Run = _ =>
        {
            QuickActions.OpenSettingsPage(page);
            return null;
        },
    };
}