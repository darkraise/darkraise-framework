using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>css-parse</c> target: the input, read as UTF-8, is parsed as a style sheet under the default
/// <see cref="CssLimits"/>, and every rule, declaration and component value of the result is visited; every style
/// rule's selector is parsed, nested rules under their parent's, and matched against each element of a small page. Each
/// declaration is read by the grammar of its property and of its descriptor, and each at-rule's condition is asked.
/// </summary>
/// <remarks>
/// The parser recovers from any malformed CSS, so any exception is a crash. The nesting cap bounds its recursion; a
/// sheet past the cap is skipped without recursion.
/// </remarks>
public static class CssParseTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the parser.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "css-parse",
            ["Darkraise.Css"],
            [
                "src/Darkraise/Css",
                "tests/Darkraise.Imaging.Testing/Fuzzing/CssParseTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "css-parse.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        string css = Encoding.UTF8.GetString(input.Span);
        context.MarkIdentifyDone();

        StyleSheet sheet = StyleSheet.Parse(css, null, context.CancellationToken);
        _ = Visit(sheet.Rules);
        ReadValues(sheet.Rules, context.CancellationToken);
        MatchSelectors(sheet.Rules, parent: null, context.CancellationToken);
    }

    private static void ReadValues(IReadOnlyList<CssRule> rules, CancellationToken cancellationToken)
    {
        foreach (CssRule rule in rules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rule is CssAtRule at)
                ReadCondition(at);
            (IReadOnlyList<CssDeclaration> declarations, IReadOnlyList<CssRule> nested) = rule switch
            {
                CssStyleRule style => (style.Declarations, style.Rules),
                CssAtRule group => (group.Declarations, group.Rules),
                CssNestedDeclarations own => (own.Declarations, []),
                _ => ([], []),
            };
            foreach (CssDeclaration declaration in declarations)
            {
                _ = CssDeclarationParser.Parse(declaration.Name, declaration.Value).Values.Count;
                if (rule is CssAtRule)
                    _ = CssDescriptors.Parse(declaration.Name, declaration.Value)?.ToString();
            }
            ReadValues(nested, cancellationToken);
        }
    }

    private static void ReadCondition(CssAtRule rule)
    {
        _ = MediaQueryList.Parse(rule.Prelude).Matches(CssMedia.Default);
        _ = ContainerQuery.Parse(rule.Prelude, null).HasUnknown;
        _ = SupportsCondition.Evaluate(rule.Prelude);
        _ = RegisteredProperty.Read(rule);
    }

    private static void MatchSelectors(IReadOnlyList<CssRule> rules, CssSelector? parent, CancellationToken cancellationToken)
    {
        foreach (CssRule rule in rules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (rule)
            {
                case CssStyleRule style:
                    if (CssSelector.ParseRule(style.Prelude, parent) is not { } selector)
                        break;
                    foreach (HtmlElement element in Page.Elements)
                        _ = selector.Matches(element, Page.State);
                    _ = selector.ToString();
                    MatchSelectors(style.Rules, selector, cancellationToken);
                    break;
                case CssAtRule at:
                    MatchSelectors(at.Rules, parent, cancellationToken);
                    break;
            }
        }
    }

    private static int Visit(IReadOnlyList<CssRule> rules)
    {
        int count = 0;
        foreach (CssRule rule in rules)
        {
            count += rule switch
            {
                CssStyleRule style => Visit(style.Prelude) + Visit(style.Declarations) + Visit(style.Rules),
                CssAtRule at => Visit(at.Prelude) + Visit(at.Declarations) + Visit(at.Rules),
                CssNestedDeclarations nested => Visit(nested.Declarations),
                _ => 0,
            };
        }
        return count;
    }

    private static int Visit(IReadOnlyList<CssDeclaration> declarations) =>
        declarations.Sum(declaration => declaration.Name.Length + Visit(declaration.Value));

    private static int Visit(IReadOnlyList<CssComponentValue> values) =>
        values.Sum(value =>
            value switch
            {
                CssFunction function => 1 + Visit(function.Arguments),
                CssSimpleBlock block => 1 + Visit(block.Contents),
                CssToken token => 1 + token.Value.Length + token.Unit.Length,
                _ => 0,
            }
        );

    // Nested, so that only a run initializes it: FuzzTargets.All does not, before SharpFuzz maps its trace memory.
    private static class Page
    {
        internal static readonly HtmlElement[] Elements =
        [
            .. HtmlDocument
                .Parse(
                    "<main id=m class='a b' lang=en-GB><ul><li>1</li><li class=a hidden>2</li></ul>"
                        + "<p><input type=checkbox checked><select><option>x</option></select></p><div></div></main>"
                )
                .DescendantElements(),
        ];

        internal static readonly SelectorContext State = new()
        {
            Hovered = Elements[^1],
            Focused = Elements[^3],
            FocusVisible = true,
            Target = Elements[5],
        };
    }
}
