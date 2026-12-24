// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Islet.Languages.Tool;

/// <summary>
/// How the likelier languages count, for a new file to begin with, so that the person
/// translating need not know there is such a thing. From Unicode's tables, for whole
/// numbers. A language that is not here gets its line from Poedit, or from gettext's list.
/// </summary>
internal static class Counting
{
    private static readonly (string Rule, string Languages)[] Rules =
    [
        ("nplurals=1; plural=0;", "ja ko zh th vi id ms"),
        ("nplurals=2; plural=(n==0 || n==1) ? 0 : 1;", "hi bn gu kn pa as fr pt-BR"),
        ("nplurals=2; plural=(n != 1);", "ta te ml mr ne or ur de nl es it pt sv da nb fi et el hu bg tr"),
        ("nplurals=3; plural=(n%10==1 && n%100!=11) ? 0 : (n%10>=2 && n%10<=4 && (n%100<12 || n%100>14)) ? 1 : 2;", "ru uk"),
        ("nplurals=3; plural=(n==1) ? 0 : (n%10>=2 && n%10<=4 && (n%100<12 || n%100>14)) ? 1 : 2;", "pl"),
        ("nplurals=3; plural=(n==1) ? 0 : (n>=2 && n<=4) ? 1 : 2;", "cs sk"),
    ];

    internal static IEnumerable<string> All => Rules.Select(static r => r.Rule);

    /// <summary>For "pt-BR", then for "pt".</summary>
    internal static string? For(string language)
    {
        foreach (var code in (string[])[language, language.Split('-')[0]])
        {
            var rule = Array.Find(Rules, r => r.Languages.Split(' ').Contains(code, StringComparer.OrdinalIgnoreCase)).Rule;
            if (rule is not null) return rule;
        }

        return null;
    }
}
