// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows.Media;
using Islet.Core;
using static Islet.App.Tests.Program;

namespace Islet.App.Tests;

internal static class CatalogueChecks
{
    internal static void Run()
    {
        var modules = ModuleList.Create(new Settings()).Modules;
        Check(modules.Count >= 33, $"{modules.Count} modules are registered");
        Check(modules.Select(m => m.Id).Distinct().Count() == modules.Count, "each with an id of its own");

        foreach (var module in modules.Where(m => !ModuleCatalogue.IsPlaced(m.Id)))
            Note($"{module.Name} ({module.Id}) is under More. A line in ModuleCatalogue.cs gives it a heading.");
        foreach (var module in modules.Where(m => ModuleCatalogue.KeywordsFor(m.Id).Length == 0))
            Note($"{module.Name} ({module.Id}) is found only by its own words.");

        var long_ = modules.Where(m => ModuleCatalogue.Sentence(m).Length > 210).Select(m => m.Name).ToList();
        Check(long_.Count == 0, "every module says what it does in one sentence" + (long_.Count == 0 ? "" : ", but: " + string.Join(", ", long_)));
        Check(ModuleCatalogue.Sentence(new Pretend("x", "X")) == "What X does.", "and it is the first of several that is used");

        // A character the icon font does not have is drawn as an empty box.
        var typeface = new Typeface("Segoe Fluent Icons");
        if (!typeface.TryGetGlyphTypeface(out var icons) || !icons.FamilyNames.Values.Contains("Segoe Fluent Icons"))
        {
            Note("This computer has no Segoe Fluent Icons, so the icons were not checked.");
            return;
        }

        var all = modules.Select(m => (m.Name, Glyph: ModuleCatalogue.GlyphOf(m))).Concat(ModuleCatalogue.Groups.Select(g => (g.Name, g.Glyph))).ToList();
        var missing = all.Where(a => a.Glyph.Length != 1 || !icons.CharacterToGlyphMap.ContainsKey(a.Glyph[0])).Select(a => a.Name).ToList();
        Check(missing.Count == 0, "every icon is in the icon font" + (missing.Count == 0 ? "" : ", but: " + string.Join(", ", missing)));
    }
}
