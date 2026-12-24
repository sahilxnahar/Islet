// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Islet.Core.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Islet.Languages.Tool;

/// <summary>
/// Finds text in C#.
///
/// What is inside Tr and Plural is certain: it is read exactly, or refused with a reason.
/// Everything else is a judgement, made from what the text looks like and from where it is
/// going: into Log.Write, into a property called Title, into a comparison. The names below
/// are the ones this repository uses. A wrong guess costs one comment, "Not translated",
/// beside the text, with the reason.
/// </summary>
internal static partial class CodeReader
{
    /// <summary>Written in a comment beside or above text that is meant to stay English.</summary>
    private const string Excuse = "not translated";

    private static readonly HashSet<string> Wraps = ["Tr", "Plural", "TrKeywords"];

    /// <summary>Whatever goes into one of these is on a screen, or is read out.</summary>
    private static readonly HashSet<string> ShownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Text", "Content", "Header", "ToolTip", "ToolTipText", "Title", "Subtitle", "Detail", "Message", "Caption",
        "Label", "Hint", "Heading", "Description", "Confirm", "Keywords", "UnavailableReason", "Name", "Summary",
        "Status", "Note", "Placeholder", "Question", "Prompt", "HelpText", "BalloonTipText", "BalloonTipTitle",
        "SetName", "SetHelpText", "SetItemStatus", "SetToolTip", "Show", "ShowDialog", "Card", "Check", "Segment",
        "Row", "Section", "Say", "Announce", "Describe", "Words", "Spoken", "MenuText", "Explain", "What", "Why",
        "Button", "Switch", "Choice", "Option",
    };

    /// <summary>Whatever goes into one of these is for a program.</summary>
    private static readonly HashSet<string> CodeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Id", "Glyph", "Key", "Arguments", "FileName", "Verb", "DefaultExt", "WorkingDirectory", "ClassName", "Pattern",
        "Format", "Query", "FontFamily", "Extension", "Path", "Command", "Tag", "GroupName", "Mime", "Url", "Uri",
        "GetProperty", "GetMethod", "GetField", "GetType", "GetTypeFromProgID", "InvokeMember", "OpenSubKey", "CreateSubKey",
        "GetValue", "SetValue", "DeleteValue", "DeleteSubKey", "DeleteSubKeyTree", "Combine", "Join", "FindResource",
        "TryFindResource", "SetResourceReference", "ParseExact", "TryParseExact", "IsMatch", "Matches", "GetEnvironmentVariable",
        "SetEnvironmentVariable", "ExpandEnvironmentVariables", "Equals", "StartsWith", "EndsWith", "Contains", "ContainsKey",
        "TryGetValue", "IndexOf", "LastIndexOf", "Replace", "Split", "Trim", "TrimStart", "TrimEnd", "Compare", "CompareOrdinal",
        "ToString", "GetEntry", "Load", "LoadLibrary", "GetProcAddress", "GetProcessesByName", "Create", "FromString",
        "ManagementObjectSearcher", "ManagementScope", "Regex", "Mutex", "EventWaitHandle", "Uri", "ProcessStartInfo", "PropertyPath", "Binding",
        "WriteString", "WriteStartObject", "WritePropertyName", "GetString", "GetInt32", "ReadAllText", "Exists", "Open", "Start",
        "GetCultureInfo", "GetEncoding", "TryAddWithoutValidation", "Keep", "Leave", "CreateInstance", "RegisterWindowMessage",
        "RegisterWindowMessageW", "FindWindow", "FindWindowW", "FindWindowEx", "FindWindowExW", "RenamedEventArgs", "Invariant",
    };

    private static readonly HashSet<string> LogNames = new(StringComparer.Ordinal)
    {
        "Log", "Debug", "Trace", "Console", "Logger", "EventLog",
    };

    internal static void Read(string file, string source, Findings into, Dictionary<string, string>? constants = null,
        HashSet<string>? themeNames = null)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview,
            preprocessorSymbols: ["ISLET_PAGES", "ISLET_LANGUAGE_PICKER", "WINDOWS"]));

        // Said once at the top for a file nobody reads on a screen.
        if (tree.GetRoot().GetLeadingTrivia().ToFullString().Contains(Excuse, StringComparison.OrdinalIgnoreCase)) return;

        new Walker(file, into, constants ?? ConstantsIn([tree]), themeNames ?? []).Visit(tree.GetRoot());
    }

    /// <summary>
    /// Text with a name: <c>const string App = "Islet"</c>. The compiler writes the value in
    /// wherever the name is used, so the sentence being looked up has it too.
    /// </summary>
    internal static Dictionary<string, string> ConstantsIn(IEnumerable<SyntaxTree> trees)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var field in trees.SelectMany(static t => t.GetRoot().DescendantNodes()).OfType<VariableDeclarationSyntax>())
        {
            var modifiers = field.Parent switch
            {
                FieldDeclarationSyntax f => f.Modifiers,
                LocalDeclarationStatementSyntax l => l.Modifiers,
                _ => default,
            };

            if (!modifiers.Any(SyntaxKind.ConstKeyword)) continue;

            foreach (var one in field.Variables)
            {
                if (one.Initializer?.Value is { } value && Fold(value, found) is { HasValues: false } text)
                    found[one.Identifier.Text] = text.Raw;
            }
        }

        return found;
    }

    // ---- what a string says ----

    /// <param name="English">With the values by name, as it goes in a translation file.</param>
    /// <param name="Raw">As the program has it, when there are no values.</param>
    /// <param name="AllDollars">Every part is written $"…", which is what lets the compiler hand it over unfinished.</param>
    private sealed record Folded(string English, string Raw, bool HasValues, bool AllDollars, int Parts);

    private static Folded? Fold(ExpressionSyntax expression, Dictionary<string, string> constants)
    {
        var english = new StringBuilder();
        var raw = new StringBuilder();
        var names = new List<(string Name, string Code)>();
        var (hasValues, allDollars, parts) = (false, true, 0);

        return Take(expression) ? new Folded(english.ToString(), raw.ToString(), hasValues, allDollars, parts) : null;

        bool Take(ExpressionSyntax part)
        {
            switch (part)
            {
                case ParenthesizedExpressionSyntax inside:
                    return Take(inside.Expression);

                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum:
                    return Take(sum.Left) && Take(sum.Right);

                case LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal:
                    allDollars = false;
                    parts++;
                    Add(literal.Token.ValueText);
                    return true;

                case IdentifierNameSyntax name when constants.TryGetValue(name.Identifier.Text, out var value):
                    allDollars = false;
                    parts++;
                    Add(value);
                    return true;

                // $"Open {App}", with nothing in it but constants, is a constant itself: the
                // compiler has finished it before Tr is chosen, and it goes in as plain text.
                case InterpolatedStringExpressionSyntax finished when Finished(finished) is { } value:
                    parts++;
                    Add(value);
                    return true;

                case InterpolatedStringExpressionSyntax dollars:
                    parts++;
                    foreach (var piece in dollars.Contents)
                    {
                        if (piece is InterpolatedStringTextSyntax text)
                        {
                            // ValueText keeps {{ doubled, and that is how a file writes it.
                            var value = text.TextToken.ValueText;
                            english.Append(value);
                            raw.Append(value.Replace("{{", "{", StringComparison.Ordinal).Replace("}}", "}", StringComparison.Ordinal));
                        }
                        else if (piece is InterpolationSyntax hole)
                        {
                            hasValues = true;
                            english.Append('{').Append(NameFor(hole)).Append('}');
                        }
                    }

                    return true;

                default:
                    return false;
            }
        }

        string? Finished(InterpolatedStringExpressionSyntax dollars)
        {
            var holes = dollars.Contents.OfType<InterpolationSyntax>().ToList();
            if (holes.Count == 0) return null;

            var whole = new StringBuilder();
            foreach (var piece in dollars.Contents)
            {
                if (piece is InterpolatedStringTextSyntax text)
                {
                    whole.Append(text.TextToken.ValueText.Replace("{{", "{", StringComparison.Ordinal).Replace("}}", "}", StringComparison.Ordinal));
                }
                else if (piece is InterpolationSyntax { AlignmentClause: null, FormatClause: null } hole &&
                    Fold(hole.Expression, constants) is { HasValues: false } known)
                {
                    whole.Append(known.Raw);
                }
                else
                {
                    return null;
                }
            }

            return whole.ToString();
        }

        void Add(string value)
        {
            english.Append(Placeholders.Escape(value));
            raw.Append(value);
        }

        string NameFor(InterpolationSyntax hole)
        {
            var code = hole.ToString();
            var known = names.Find(n => n.Code == code);
            if (known.Name is not null) return known.Name;

            var wanted = NameOf(hole.Expression);
            var name = wanted;
            for (var i = 2; names.Exists(n => n.Name == name); i++) name = wanted + i.ToString(CultureInfo.InvariantCulture);

            names.Add((name, code));
            return name;
        }
    }

    /// <summary>
    /// A word for a value that means something to a translator: "minutes" for
    /// <c>(int)left.TotalMinutes</c>. Only for reading; nothing depends on it.
    /// </summary>
    private static string NameOf(ExpressionSyntax value)
    {
        var name = value switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            ParenthesizedExpressionSyntax inside => NameOf(inside.Expression),
            CastExpressionSyntax cast => NameOf(cast.Expression),
            PostfixUnaryExpressionSyntax unary => NameOf(unary.Operand),
            AwaitExpressionSyntax wait => NameOf(wait.Expression),
            ElementAccessExpressionSyntax element => NameOf(element.Expression),
            BinaryExpressionSyntax sum => NameOf(sum.Left),
            ConditionalAccessExpressionSyntax maybe => NameOf(maybe.Expression),
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: var call } member } invoked =>
                call is "ToString" or "ToLowerInvariant" or "ToUpperInvariant" or "ToLower" or "ToUpper" or "Trim"
                    ? NameOf(member.Expression)
                    : call is "Round" or "Ceiling" or "Floor" or "Max" or "Min" or "Abs" && invoked.ArgumentList.Arguments.Count > 0
                        ? NameOf(invoked.ArgumentList.Arguments[0].Expression)
                        : call,
            InvocationExpressionSyntax { Expression: IdentifierNameSyntax call } => call.Identifier.Text,
            MemberAccessExpressionSyntax { Name.Identifier.Text: "Count" or "Length" or "Value" } of when NameOf(of.Expression) is var whose && whose != "value" =>
                of.Name.Identifier.Text == "Value" ? whose : whose + "Count",
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            _ => "value",
        };

        name = name.TrimStart('_');
        if (name.StartsWith("Total", StringComparison.Ordinal) && name.Length > 5) name = name[5..];
        return name.Length == 0 ? "value" : char.ToLowerInvariant(name[0]) + name[1..];
    }

    // ---- what a string looks like ----

    /// <summary>At least two words with a space between them, and nothing only a program would write.</summary>
    internal static bool IsSentence(string text) =>
        !IsForAProgram(text) && TwoWords().IsMatch(text);

    /// <summary>One word written the way a button or a heading is.</summary>
    internal static bool IsWord(string text) => OneWord().IsMatch(text.Trim()) && !IsForAProgram(text);

    private static bool IsForAProgram(string text)
    {
        var trimmed = text.Trim();

        return trimmed.Length < 2
            || ForAProgram().IsMatch(trimmed)
            // A path or a query with a space in it is still one. A sentence may well name a
            // path, so it takes more than one sign.
            || (trimmed.Contains('\\', StringComparison.Ordinal) && !trimmed.Contains(". ", StringComparison.Ordinal)
                && !trimmed.EndsWith('.') && !char.IsLower(trimmed[^1]));
    }

    [GeneratedRegex(@"\p{L}{2,}['’]?\p{L}*[,;:.!?)…%]*\s+(\S+\s+)*?[(""“]?(\p{L}{2,}|\{)|\}\s+\p{L}{2,}|\p{L}{2,}:?\s+\{")]
    private static partial Regex TwoWords();

    [GeneratedRegex(@"^\p{Lu}\p{Ll}+(-\p{Ll}+)?[.…:?!]?$")]
    private static partial Regex OneWord();

    [GeneratedRegex(@"^(SELECT|ASSOCIATORS|INSERT|UPDATE \w+ SET|HK[LC][MU]|SOFTWARE\\|Software\\|SYSTEM\\|Local\\|Global\\|https?:|ms-|shell:|\{\{|\{""|<|--?\w|/\w+[ :]|@|\$)|^[a-z]+://|</|/>|\w=\S*;|^\S+\.(exe|dll|json|txt|cpl|ps1|msc|xaml|ico|png|log)$|^[\w.\-]*[_][\w.\-]*$|^\S+\s*=\s*\S+$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ForAProgram();

    // ---- where a string is going ----

    private sealed class Walker(string file, Findings into, Dictionary<string, string> constants, HashSet<string> themeNames) : CSharpSyntaxWalker
    {
        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (WrapName(node) is { } wrap) ReadWrapped(node, wrap);

            // Carried on into: the values in a sentence can hold text of their own.
            base.VisitInvocationExpression(node);
        }

        public override void VisitLiteralExpression(LiteralExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.StringLiteralExpression)) Judge(node);
        }

        public override void VisitInterpolatedStringExpression(InterpolatedStringExpressionSyntax node)
        {
            Judge(node);
            base.VisitInterpolatedStringExpression(node);
        }

        private static string? WrapName(InvocationExpressionSyntax node)
        {
            var name = node.Expression switch
            {
                IdentifierNameSyntax plain => plain.Identifier.Text,
                MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "Words" } } member => member.Name.Identifier.Text,
                _ => null,
            };

            // A class with a Plural of its own from before this existed has two arguments.
            if (name == "Plural" && node.ArgumentList.Arguments.Count < 3) return null;
            return name is not null && Wraps.Contains(name) ? name : null;
        }

        // ---- inside Tr and Plural ----

        private void ReadWrapped(InvocationExpressionSyntax node, string wrap)
        {
            var arguments = node.ArgumentList.Arguments;
            var sentences = wrap == "Plural" ? 2 : 1;
            var first = wrap == "Plural" ? 1 : 0;

            if (arguments.Count < first + sentences) return;

            string? meaning = wrap == "TrKeywords" ? Words.SearchWords : null;
            if (arguments.Count > first + sentences)
            {
                var given = Fold(arguments[first + sentences].Expression, constants);
                if (given is not { HasValues: false })
                {
                    Complain(node, "the meaning has to be written out here, so that a translator can be told it.");
                    return;
                }

                meaning = given.Raw;
            }

            if (wrap == "Plural")
            {
                if (One(arguments[1].Expression) is not { } one || One(arguments[2].Expression) is not { } many) return;

                foreach (var name in Placeholders.ToPattern(one.English).Names)
                {
                    if (Placeholders.ToPattern(many.English).Names.Contains(name)) continue;
                    Complain(node, $"{{{name}}} is in the sentence for one and not in the sentence for many. Translations are filled from the second.");
                    return;
                }

                Found(node, one, meaning, many);
                return;
            }

            // A choice between two sentences is two sentences.
            foreach (var choice in Choices(arguments[0].Expression))
            {
                if (One(choice, whole: choice == arguments[0].Expression) is { } text) Found(choice, text, meaning, null);
            }
        }

        private Folded? One(ExpressionSyntax expression, bool whole = true)
        {
            if (Fold(expression, constants) is not { } text)
            {
                Complain(expression, "the sentence has to be written out inside Tr. What is in a variable cannot be found, and so not translated.");
                return null;
            }

            if (text.HasValues && !whole)
            {
                Complain(expression, "a sentence with values in it needs a Tr of its own, inside the ? or the switch.");
                return null;
            }

            if (text.HasValues && !text.AllDollars)
            {
                Complain(expression, "put a $ in front of every part of this sentence, or the values are filled in before it can be looked up.");
                return null;
            }

            return text;
        }

        private static IEnumerable<ExpressionSyntax> Choices(ExpressionSyntax expression) => expression switch
        {
            ConditionalExpressionSyntax either => Choices(either.WhenTrue).Concat(Choices(either.WhenFalse)),
            SwitchExpressionSyntax cases => cases.Arms.SelectMany(static arm => Choices(arm.Expression)),
            ParenthesizedExpressionSyntax inside when inside.Expression is ConditionalExpressionSyntax or SwitchExpressionSyntax => Choices(inside.Expression),
            _ => [expression],
        };

        private void Found(SyntaxNode at, Folded text, string? meaning, Folded? many)
        {
            if (!text.English.Any(char.IsLetter)) return;

            into.Texts.Add(new Text(Kind.Wrapped, file, LineOf(at), text.English)
            {
                Plural = many?.English,
                Meaning = meaning,
                HasValues = text.HasValues || many is { HasValues: true },
                Keywords = meaning == Words.SearchWords,
            });
        }

        // ---- everywhere else ----

        private void Judge(ExpressionSyntax node)
        {
            // Only the whole of "a" + b + "c", and only once.
            var whole = node;
            while (whole.Parent is ParenthesizedExpressionSyntax or BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression })
                whole = (ExpressionSyntax)whole.Parent;

            var pieces = whole.DescendantNodesAndSelf(static n => n is ParenthesizedExpressionSyntax or BinaryExpressionSyntax)
                .Where(static n => n is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } or InterpolatedStringExpressionSyntax)
                .ToList();
            if (pieces.Count == 0 || pieces[0] != node) return;

            var folded = Fold(whole, constants);
            var text = folded?.English ?? string.Concat(pieces.Select(p => Fold((ExpressionSyntax)p, constants)?.English ?? ""));
            // The program's own name is the same in every language.
            if (!text.Any(char.IsLetter) || text == "Islet") return;

            // Text("Saved", "Muted"): the second of the two is a colour.
            if (themeNames.Contains(text) &&
                whole.Parent is ArgumentSyntax { Parent: ArgumentListSyntax list } given && list.Arguments.IndexOf(given) > 0) return;

            // " minutes", on its way to being glued to a number.
            var joined = folded is null && Letters(text) > 1 && !IsForAProgram(text) && (text.Contains(' ', StringComparison.Ordinal));
            var (kind, inside) = Going(whole, joined ? "Some words" : text);
            if (kind is null || IsExcused(whole)) return;
            if (kind == Kind.Unsure && themeNames.Contains(text)) return;

            into.Texts.Add(new Text(kind.Value, file, LineOf(whole), text)
            {
                HasValues = folded is null or { HasValues: true },
                InPieces = folded is null || inside,
                HandMadePlural = HasHandMadePlural(whole),
            });
        }

        /// <summary>What becomes of it. Null is "nobody will see this and it is not a sentence".</summary>
        private (Kind? Kind, bool Inside) Going(ExpressionSyntax whole, string text)
        {
            SyntaxNode at = whole;

            while (true)
            {
                var parent = at.Parent;
                switch (parent)
                {
                    case null:
                    case AttributeArgumentSyntax:
                    case CaseSwitchLabelSyntax:
                    case ConstantPatternSyntax:
                    case BracketedArgumentListSyntax:
                    case NameColonSyntax:
                        return (null, false);

                    case ArgumentSyntax { Parent: BracketedArgumentListSyntax }:
                        return (null, false);

                    case BinaryExpressionSyntax binary when !binary.IsKind(SyntaxKind.CoalesceExpression):
                        return (null, false);

                    // The question rather than one of the answers.
                    case ConditionalExpressionSyntax either when either.Condition == at:
                    case SwitchExpressionSyntax cases when cases.GoverningExpression == at:
                        return (null, false);

                    // A word dropped into a bigger sentence goes wherever that goes.
                    case InterpolationSyntax { Parent: InterpolatedStringExpressionSyntax bigger }:
                    {
                        if (IsInsideWrap(bigger)) return (Letters(text) > 0 ? Kind.Shown : null, true);

                        SyntaxNode top = bigger;
                        while (top.Parent is ParenthesizedExpressionSyntax or BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression }) top = top.Parent;

                        var (kind, _) = Going((ExpressionSyntax)top, Fold(bigger, constants)?.English ?? "");
                        // The sentence it is in is counted already. This is what makes it harder.
                        return (kind == Kind.Shown && Letters(text) > 0 ? Kind.Shown : null, true);
                    }

                    case ArgumentSyntax argument when argument.Parent?.Parent is { } call:
                        return (Called(call, argument, text), false);

                    case ThrowExpressionSyntax or ThrowStatementSyntax:
                        return (Kind.Thrown, false);

                    case AssignmentExpressionSyntax assigned when assigned.Right == at:
                        return (Named(LastName(assigned.Left), text), false);

                    case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax variable }:
                        return (Named(variable.Identifier.Text, text), false);

                    case EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property }:
                        return (Named(property.Identifier.Text, text), false);

                    case ArrowExpressionClauseSyntax { Parent: { } member }:
                        return (Named(MemberName(member), text), false);

                    case ReturnStatementSyntax:
                        return (Named(MemberName(parent.Ancestors().FirstOrDefault(static a =>
                            a is MemberDeclarationSyntax or LocalFunctionStatementSyntax or AccessorDeclarationSyntax or LambdaExpressionSyntax)), text), false);

                    case StatementSyntax:
                    case MemberDeclarationSyntax:
                    case LambdaExpressionSyntax:
                        return (Named("", text), false);

                    default:
                        at = parent;
                        break;
                }
            }
        }

        private static Kind? Called(SyntaxNode call, ArgumentSyntax argument, string text)
        {
            var (name, receiver) = call switch
            {
                InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } =>
                    (member.Name.Identifier.Text, LastName(member.Expression)),
                InvocationExpressionSyntax { Expression: var plain } => (LastName(plain), ""),
                ObjectCreationExpressionSyntax made => (LastName(made.Type), ""),
                ConstructorInitializerSyntax => ("base", ""),
                _ => ("", ""),
            };

            if (call is InvocationExpressionSyntax wrapped && WrapName(wrapped) is not null) return null;
            if (LogNames.Contains(receiver) || name is "Log" or "Trace" || name.StartsWith("Log", StringComparison.Ordinal)) return Kind.Logged;
            if (name.EndsWith("Exception", StringComparison.Ordinal)) return IsSentence(text) ? Kind.Thrown : null;
            if (name == "nameof") return null;

            // new ShortcutAction(Id, "Tools", …): an argument with a name says what it is.
            if (argument.NameColon?.Name.Identifier.Text is { } parameter)
            {
                if (ShownNames.Contains(parameter)) return Judged(text, shown: true);
                if (CodeNames.Contains(parameter)) return null;
            }

            // string.Create(culture, $"…") goes wherever the string it makes goes.
            if (name is "Create" or "Format" or "Concat" or "Join" or "AppendLine" or "Append" or "Add" && IsSentence(text)) return Kind.Shown;

            return Named(name, text);
        }

        private static Kind? Named(string name, string text) =>
            CodeNames.Contains(name) || name.EndsWith("Id", StringComparison.Ordinal) || name.EndsWith("Key", StringComparison.Ordinal)
                || name.EndsWith("Path", StringComparison.Ordinal)
                ? null
                : Judged(text, ShownNames.Contains(name) || ShownNames.Any(s => s.Length > 3 && name.EndsWith(s, StringComparison.Ordinal)));

        private static Kind? Judged(string text, bool shown) =>
            IsSentence(text) ? Kind.Shown
            : IsWord(text) ? (shown ? Kind.Shown : Kind.Unsure)
            : null;

        private static bool IsInsideWrap(SyntaxNode node)
        {
            for (var at = node.Parent; at is not null and not StatementSyntax; at = at.Parent)
            {
                if (at is InterpolationSyntax) return false;
                if (at is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call }) return WrapName(call) is not null;
            }

            return false;
        }

        /// <summary>{(n == 1 ? "" : "s")} inside it, or itself one side of n == 1 ? "1 file" : $"{n} files".</summary>
        private static bool HasHandMadePlural(ExpressionSyntax whole) =>
            whole.DescendantNodes().OfType<ConditionalExpressionSyntax>().Any(IsPluralChoice) ||
            // Counted once: on the side for one.
            (whole.Parent is ConditionalExpressionSyntax either && IsPluralChoice(either) && either.WhenTrue == whole);

        private static bool IsPluralChoice(ConditionalExpressionSyntax either) =>
            AboutOne().IsMatch(either.Condition.ToString()) && IsText(either.WhenTrue) && IsText(either.WhenFalse);

        private static bool IsText(ExpressionSyntax expression) =>
            expression.DescendantNodesAndSelf().Any(static n =>
                n is InterpolatedStringExpressionSyntax or LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression }
                || n is MemberAccessExpressionSyntax { Name.Identifier.Text: "Empty" });

        private static string MemberName(SyntaxNode? member) => member switch
        {
            MethodDeclarationSyntax method => method.Identifier.Text,
            PropertyDeclarationSyntax property => property.Identifier.Text,
            LocalFunctionStatementSyntax function => function.Identifier.Text,
            AccessorDeclarationSyntax { Parent.Parent: PropertyDeclarationSyntax property } => property.Identifier.Text,
            _ => "",
        };

        private static string LastName(SyntaxNode? node) => node switch
        {
            IdentifierNameSyntax name => name.Identifier.Text,
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            QualifiedNameSyntax name => name.Right.Identifier.Text,
            MemberBindingExpressionSyntax member => member.Name.Identifier.Text,
            ConditionalAccessExpressionSyntax maybe => LastName(maybe.WhenNotNull),
            _ => "",
        };

        private static int Letters(string text) => text.Count(char.IsLetter);

        /// <summary>A comment on its line, or above it or the statement it is in, that says it stays English.</summary>
        private static bool IsExcused(SyntaxNode node)
        {
            var line = node.SyntaxTree.GetText().Lines.GetLineFromPosition(node.Span.End).ToString();
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0 && line.IndexOf(Excuse, comment, StringComparison.OrdinalIgnoreCase) >= 0) return true;

            for (var at = node; at is not null and not TypeDeclarationSyntax; at = at.Parent)
            {
                if (at.GetLeadingTrivia().ToFullString().Contains(Excuse, StringComparison.OrdinalIgnoreCase)) return true;
                // Not at the second half of "if (x) y();", whose comment is above the if.
                if (at is MemberDeclarationSyntax or StatementSyntax { Parent: BlockSyntax or SwitchSectionSyntax }) break;
            }

            return false;
        }

        private void Complain(SyntaxNode at, string what) => into.Problems.Add(new Problem(file, LineOf(at), what));

        private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    }

    [GeneratedRegex(@"(==|!=|is|is not)\s*1\b")]
    private static partial Regex AboutOne();
}
