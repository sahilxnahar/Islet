// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Convert;

/// <summary>The words for what is found in a picture. In one place, because the page and the results both use them.</summary>
internal static class Wording
{
    /// <summary>In a list, after "removed:".</summary>
    internal static string Kind(DetailKind kind) => kind switch
    {
        DetailKind.Place => Tr("place", "private detail"),
        DetailKind.Date => Tr("dates", "private detail"),
        DetailKind.Camera => Tr("camera", "private detail"),
        DetailKind.Person => Tr("names of people", "private detail"),
        DetailKind.Words => Tr("words", "private detail"),
        DetailKind.Program => Tr("program", "private detail"),
        DetailKind.SmallCopy => Tr("small copy of the picture", "private detail"),
        DetailKind.Behind => Tr("film or second picture behind it", "private detail"),
        _ => Tr("other notes", "private detail"),
    };

    internal static string Kinds(PictureDetails details) => string.Join(", ", details.Kinds.Select(Kind));

    internal static string Removed(PictureDetails details) =>
        details.Found.Count == 0 ? Tr("no private details in it") : Tr($"removed: {Kinds(details)}");

    /// <summary>One line for the page: what it is, and what it says.</summary>
    internal static string Line(Detail detail)
    {
        var kind = Kind(detail.Kind);
        var said = char.ToUpper(kind[0], CultureInfo.CurrentCulture) + kind[1..];
        return detail.Value.Length == 0 ? said : Tr($"{said}: {detail.Value}");
    }

    internal static string HowMany(DetailKind kind, int count) => kind switch
    {
        DetailKind.Place => Plural(count, $"{count} says where it was taken", $"{count} say where they were taken"),
        DetailKind.Date => Plural(count, $"{count} has a date", $"{count} have a date"),
        DetailKind.Camera => Plural(count, $"{count} names the camera", $"{count} name the camera"),
        DetailKind.Person => Plural(count, $"{count} names a person", $"{count} name a person"),
        DetailKind.Words => Plural(count, $"{count} has words in it, such as a title", $"{count} have words in them, such as a title"),
        DetailKind.Program => Plural(count, $"{count} names the program it came from", $"{count} name the program they came from"),
        DetailKind.SmallCopy => Plural(count, $"{count} has a small copy of itself inside", $"{count} have a small copy of themselves inside"),
        DetailKind.Behind => Plural(count, $"{count} has a film or a second picture behind it", $"{count} have a film or a second picture behind them"),
        _ => Plural(count, $"{count} has other notes", $"{count} have other notes"),
    };
}
