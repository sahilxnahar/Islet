// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Files;

/// <summary>What the command palette can ask this module to do. It opens the tools; it renames and removes nothing.</summary>
public sealed partial class FilesModule : IOffersCommands
{
    public IEnumerable<ModuleCommand> Commands()
    {
        yield return Opens(FileTool.Rename, "files.rename", "Rename many files", "See every new name before it happens",
            "\uE8AC", "batch bulk number date photos extension case replace undo");
        yield return Opens(FileTool.Duplicates, "files.duplicates", "Find duplicate files", "And how much space they take",
            "\uE8C8", "same copies identical space disk clean twice");
        yield return Opens(FileTool.InUse, "files.in-use", "What is using this file", "Which program has a file or folder open",
            "\uE72E", "locked lock open busy cannot delete handle who");
    }

    private ModuleCommand Opens(FileTool tool, string id, string title, string subtitle, string glyph, string keywords) => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Glyph = glyph,
        Keywords = keywords,
        OpensWindow = true,
        Run = context =>
        {
            Open(tool, context);
            return null;
        },
    };
}
