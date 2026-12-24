// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using Islet.Core;

namespace Islet.Modules.TextTools;

/// <summary>One line of the list on the page.</summary>
internal sealed record ActionChoice(string Id, bool On);

/// <summary>The choices, in <c>text-tools.json</c>. Nothing that was selected is ever in it.</summary>
internal sealed class TextToolsOptions
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>What Windows' voices can do and still be understood.</summary>
    internal static readonly double[] Speeds = [0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 2.5];

    internal static string FilePath => Path.Combine(Log.Directory, "text-tools.json");

    /// <summary>Which actions the bar has, in order.</summary>
    public List<ActionChoice> Actions { get; set; } = [];

    /// <summary>The bar comes by itself when text is selected with the mouse.</summary>
    public bool ShowByItself { get; set; }

    public string SearchWith { get; set; } = "google";

    /// <summary>A voice for a language, by the two letters of the language. One that is missing is chosen by Islet.</summary>
    public Dictionary<string, string> Voices { get; set; } = [];

    public double Speed { get; set; } = 1;

    public TextToolsOptions() => Mend();

    internal IEnumerable<TextAction> Chosen => Actions.Where(a => a.On).Select(a => TextActions.Find(a.Id)!);

    /// <summary>Puts right what somebody typed into the file, and adds what a newer Islet brought, at the end.</summary>
    private void Mend()
    {
        Actions = [.. (Actions ?? []).Where(a => a is not null && TextActions.Find(a.Id) is not null).DistinctBy(a => a.Id)];
        foreach (var action in TextActions.All)
        {
            if (!Actions.Exists(a => a.Id == action.Id)) Actions.Add(new ActionChoice(action.Id, true));
        }

        Voices ??= [];
        if (!Array.Exists(Links.Engines, e => e.Id == SearchWith)) SearchWith = "google";
        if (Array.IndexOf(Speeds, Speed) < 0) Speed = 1;
    }

    internal void Switch(string id, bool on)
    {
        var at = Actions.FindIndex(a => a.Id == id);
        if (at >= 0) Actions[at] = Actions[at] with { On = on };
    }

    /// <summary>Returns false when it is at that end already.</summary>
    internal bool Move(string id, int by)
    {
        var at = Actions.FindIndex(a => a.Id == id);
        if (at < 0 || at + by < 0 || at + by >= Actions.Count) return false;
        (Actions[at], Actions[at + by]) = (Actions[at + by], Actions[at]);
        return true;
    }

    internal void Reset()
    {
        Actions = [];
        Mend();
    }

    internal static TextToolsOptions Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : new TextToolsOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"text-tools: settings unreadable ({ex.GetType().Name}), using defaults");
            return new TextToolsOptions();
        }
    }

    internal static TextToolsOptions Parse(string text)
    {
        var options = JsonSerializer.Deserialize<TextToolsOptions>(text, Json) ?? new TextToolsOptions();
        options.Mend();
        return options;
    }

    internal void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"text-tools: settings not saved ({ex.GetType().Name})");
        }
    }
}
