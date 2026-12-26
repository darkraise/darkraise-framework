// Origin: https://github.com/linebender/simplecss/blob/v0.2.2/src/lib.rs
// Version: simplecss 0.2.2, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Syntax;

namespace Darkraise.Graphics.Svg.Document;

internal readonly record struct SvgDeclaration(string Name, string Value, bool IsImportant);

/// <summary>The rules of a document's <c>style</c> elements: CSS 2.1 selectors, without the rules that begin with <c>@</c>.</summary>
internal sealed class SvgStyleSheet
{
    private readonly List<Rule> _rules = [];

    internal static SvgStyleSheet Read(SvgXmlElement root, SvgWork work)
    {
        var sheet = new SvgStyleSheet();
        foreach (SvgXmlElement element in root.Descendants())
        {
            if (element.Name != "style" || element.Get("type") is not (null or "text/css"))
                continue;
            sheet.Add(string.Concat(element.Children.Where(child => child.IsText).Select(child => child.Text)), work);
        }

        // OrderBy keeps the order of the file among rules that weigh the same.
        Rule[] sorted = [.. sheet._rules.OrderBy(rule => rule.Weight)];
        sheet._rules.Clear();
        sheet._rules.AddRange(sorted);
        return sheet;
    }

    /// <summary>The declarations that hold for an element, the ones that win last.</summary>
    internal IEnumerable<SvgDeclaration> For(SvgXmlElement element, SvgWork work)
    {
        foreach (Rule rule in _rules)
        {
            if (!Matches(rule.Parts, rule.Parts.Count - 1, element, work))
                continue;
            foreach (SvgDeclaration declaration in rule.Declarations)
            {
                work.Charge(64 + declaration.Value.Length);
                yield return declaration;
            }
        }
    }

    /// <summary>The declarations of a <c>style</c> attribute.</summary>
    internal static List<SvgDeclaration> ParseDeclarations(string text)
    {
        var css = new SvgReader(text);
        var declarations = new List<SvgDeclaration>();
        while (SkipBlanks(ref css) && !css.AtEnd && TryReadDeclaration(ref css, out SvgDeclaration declaration))
            declarations.Add(declaration);
        return declarations;
    }

    private void Add(string text, SvgWork work)
    {
        work.Charge(text.Length * 16L);
        var css = new SvgReader(text);
        while (SkipBlanks(ref css) && !css.AtEnd)
        {
            int start = css.Position;
            if (css.TryTake('@'))
                SkipAtRule(ref css);
            else
                ReadRuleSet(ref css);
            // Something that is no statement at all.
            if (css.Position == start)
                css.Position++;
        }
    }

    private static void SkipAtRule(ref SvgReader css)
    {
        if (css.TakeIdentifier().IsEmpty)
            return;
        SkipTo(ref css, ";{");
        if (!css.TryTake(';'))
        {
            css.TryTake('{');
            SkipBlock(ref css);
        }
    }

    private void ReadRuleSet(ref SvgReader css)
    {
        var selectors = new List<List<Part>>();
        do
        {
            css.TryTake(',');
            if (ReadSelector(ref css) is { } selector)
                selectors.Add(selector);
            css.SkipSpaces();
        } while (css.Current == ',');
        SkipTo(ref css, "{");
        css.TryTake('{');
        var declarations = new List<SvgDeclaration>();
        while (!css.AtEnd && css.Current != '}')
        {
            if (!TryReadDeclaration(ref css, out SvgDeclaration declaration))
            {
                SkipBlock(ref css);
                break;
            }

            declarations.Add(declaration);
        }

        css.TryTake('}');
        if (declarations.Count == 0)
            return;
        foreach (List<Part> selector in selectors)
            _rules.Add(new Rule(selector, WeightOf(selector), declarations));
    }

    // Goes past the bracket that ends the block the reader is in.
    private static void SkipBlock(ref SvgReader css)
    {
        for (int open = 0; !css.AtEnd; css.Position++)
        {
            if (css.Current == '{')
                open++;
            else if (css.Current == '}' && open-- == 0)
                break;
        }

        css.TryTake('}');
    }

    private static bool TryReadDeclaration(ref SvgReader css, out SvgDeclaration declaration)
    {
        declaration = default;
        if (!SkipBlanks(ref css))
            return false;
        css.TryTake('*');
        string name = css.TakeIdentifier().ToString();
        if (name.Length == 0 || !SkipBlanks(ref css) || !css.TryTake(':') || !SkipBlanks(ref css))
            return false;
        int start = css.Position,
            end = start;
        while (TrySkipTerm(ref css))
        {
            end = css.Position;
            if (!SkipBlanks(ref css))
                return false;
        }

        css.Position = end;
        string value = css.Since(start).Trim().ToString();
        if (!SkipBlanks(ref css))
            return false;
        bool isImportant = false;
        if (css.TryTake('!'))
        {
            if (!SkipBlanks(ref css))
                return false;
            isImportant = css.TryTake("important");
        }

        do
        {
            if (!SkipBlanks(ref css))
                return false;
        } while (css.TryTake(';'));

        declaration = new SvgDeclaration(name, value, isImportant);
        return value.Length > 0;
    }

    private static bool TrySkipTerm(ref SvgReader css)
    {
        switch (css.Current)
        {
            case '#':
                css.Position++;
                if (css.TakeIdentifier().IsEmpty)
                {
                    while (char.IsAsciiHexDigit(css.Current))
                        css.Position++;
                }

                return true;
            case '+' or '-' or '.' or (>= '0' and <= '9'):
                css.Position++;
                SkipDigits(ref css);
                if (css.TryTake('.'))
                    SkipDigits(ref css);
                if (!css.TryTake('%'))
                    css.TakeIdentifier();
                return true;
            case '\'' or '"':
                return css.TryReadString(out _);
            case ',':
                css.Position++;
                return true;
            default:
                if (css.TakeIdentifier().IsEmpty)
                    return false;
                if (css.Current != '(')
                    return true;
                SkipTo(ref css, ")");
                return css.TryTake(')');
        }
    }

    private static void SkipDigits(ref SvgReader css)
    {
        while (char.IsAsciiDigit(css.Current))
            css.Position++;
    }

    private static void SkipTo(ref SvgReader css, string any)
    {
        int next = css.Rest.IndexOfAny(any);
        css.Position += next < 0 ? css.Rest.Length : next;
    }

    // Goes past spaces and comments; false for a comment without an end.
    private static bool SkipBlanks(ref SvgReader css)
    {
        while (true)
        {
            SkipSpaces(ref css);
            if (!css.StartsWith("/*"))
                return true;
            if (!TrySkipComment(ref css))
                return false;
        }
    }

    private static bool TrySkipComment(ref SvgReader css)
    {
        int end = css.Rest[2..].IndexOf("*/");
        css.Position += end < 0 ? css.Rest.Length : end + 4;
        return end >= 0;
    }

    private static void SkipSpaces(ref SvgReader css)
    {
        while (SvgReader.IsSpace(css.Current) || css.Current == '\f')
            css.Position++;
    }

    // One selector up to its comma or bracket; null, with the reader where the mistake is, for one that cannot be read.
    private static List<Part>? ReadSelector(ref SvgReader css)
    {
        var parts = new List<Part>();
        Relation relation = Relation.None;
        // Whether a simple selector has to come next.
        bool isOpen = true;
        while (!css.AtEnd && css.Current is not (',' or '{'))
        {
            char c = css.Current;
            if (SvgReader.IsSpace(c) || c == '\f' || c == '/')
            {
                if (!SkipBlanks(ref css))
                    return null;
                if (css.Current == '/')
                    return null;
                if (!isOpen && !css.AtEnd && css.Current is not ('>' or '+' or ',' or '{') && c != '/')
                    (relation, isOpen) = (Relation.Descendant, true);
                continue;
            }

            if (c is '>' or '+')
            {
                if (isOpen)
                    return null;
                css.Position++;
                (relation, isOpen) = (c == '>' ? Relation.Child : Relation.NextSibling, true);
                continue;
            }

            if (c == '*' || !(c is '#' or '.' or '[' or ':'))
            {
                string name = "";
                if (c == '*')
                    css.Position++;
                else if ((name = css.TakeIdentifier().ToString()).Length == 0)
                    return null;
                if (!isOpen)
                    return null;
                parts.Add(new Part(relation, name, []));
                isOpen = false;
                continue;
            }

            if (ReadTest(ref css) is not { } test)
                return null;
            if (isOpen)
                parts.Add(new Part(relation, "", []));
            isOpen = false;
            parts[^1].Tests.Add(test);
        }

        return isOpen ? null : parts;
    }

    private static Test? ReadTest(ref SvgReader css)
    {
        char kind = css.Current;
        css.Position++;
        string name = css.TakeIdentifier().ToString();
        if (name.Length == 0)
            return null;
        switch (kind)
        {
            case '#':
                return new Test(TestKind.Equals, "id", name);
            case '.':
                return new Test(TestKind.HasWord, "class", name);
            case ':':
                if (name == "lang")
                {
                    SkipTo(ref css, ")");
                    return css.TryTake(')') ? new Test(TestKind.Never, "", "") : null;
                }

                return name switch
                {
                    "first-child" => new Test(TestKind.IsFirst, "", ""),
                    "link" or "visited" or "hover" or "active" or "focus" => new Test(TestKind.Never, "", ""),
                    _ => null,
                };
        }

        if (css.TryTake(']'))
            return new Test(TestKind.Exists, name, "");
        TestKind test = css.Current switch
        {
            '~' => TestKind.HasWord,
            '|' => TestKind.HasPrefix,
            _ => TestKind.Equals,
        };
        if (test != TestKind.Equals)
            css.Position++;
        if (!css.TryTake('='))
            return null;
        ReadOnlySpan<char> value;
        if (css.Current is '\'' or '"')
        {
            if (!css.TryReadString(out value))
                return null;
        }
        else
        {
            value = css.TakeIdentifier();
        }

        return css.TryTake(']') ? new Test(test, name, value.ToString()) : null;
    }

    private static (int Ids, int Tests, int Names) WeightOf(List<Part> parts)
    {
        (int ids, int tests, int names) = (0, 0, 0);
        foreach (Part part in parts)
        {
            names += part.Name.Length > 0 ? 1 : 0;
            foreach (Test test in part.Tests)
            {
                if (test.Name == "id")
                    ids++;
                else
                    tests++;
            }
        }

        return (ids, tests, names);
    }

    private static bool Matches(List<Part> parts, int index, SvgXmlElement element, SvgWork work)
    {
        SvgWork.CheckStack();
        Part part = parts[index];
        work.Charge(4 + (part.Tests.Count * (8L + element.Attributes.Count)));
        if (part.Name.Length > 0 && element.Name != part.Name)
            return false;
        foreach (Test test in part.Tests)
        {
            if (!test.Holds(element, work))
                return false;
        }

        switch (part.Relation)
        {
            case Relation.Child:
                return element.Parent is { } parent && Matches(parts, index - 1, parent, work);
            case Relation.NextSibling:
                return element.Previous is { } previous && Matches(parts, index - 1, previous, work);
            case Relation.Descendant:
                for (SvgXmlElement? outer = element.Parent; outer is not null; outer = outer.Parent)
                {
                    if (Matches(parts, index - 1, outer, work))
                        return true;
                }

                return false;
            default:
                return true;
        }
    }

    // How a part of a selector stands to the part before it.
    private enum Relation
    {
        None,
        Descendant,
        Child,
        NextSibling,
    }

    private enum TestKind
    {
        Exists,
        Equals,
        HasWord,
        HasPrefix,
        IsFirst,
        Never,
    }

    private sealed record Test(TestKind Kind, string Name, string Value)
    {
        internal bool Holds(SvgXmlElement element, SvgWork work)
        {
            switch (Kind)
            {
                case TestKind.IsFirst:
                    return element.Previous is null;
                case TestKind.Never:
                    return false;
            }

            if (element.Get(Name) is not { } value)
                return false;
            work.Charge(value.Length);
            switch (Kind)
            {
                case TestKind.Equals:
                    return value == Value;
                case TestKind.HasPrefix:
                    return value.StartsWith(Value, StringComparison.Ordinal)
                        && (value.Length == Value.Length || value[Value.Length] == '-');
                case TestKind.HasWord:
                    foreach (Range word in value.AsSpan().Split(' '))
                    {
                        if (value.AsSpan(word).SequenceEqual(Value))
                            return true;
                    }

                    return false;
                default:
                    return true;
            }
        }
    }

    // One simple selector; an empty name stands for any element.
    private sealed record Part(Relation Relation, string Name, List<Test> Tests);

    private sealed record Rule(List<Part> Parts, (int Ids, int Tests, int Names) Weight, List<SvgDeclaration> Declarations);
}
