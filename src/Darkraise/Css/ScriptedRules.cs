using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;

namespace Darkraise.Css;

/// <summary>Which interface of CSSOM a rule has.</summary>
internal enum CssRuleKind
{
    /// <summary>One that browsers do not keep.</summary>
    None,
    Style,
    Import,
    Media,
    FontFace,
    Page,
    Keyframes,
    Keyframe,
    Namespace,
    CounterStyle,
    Supports,
    LayerBlock,
    LayerStatement,
    Container,
    Property,
    Scope,
    StartingStyle,
    Declarations,
}

/// <summary>
/// A sheet's rules as a script sees them (CSSOM §6.4): those that browsers keep, and a rule with others in it. A rule is never
/// changed, but another one takes its place.
/// </summary>
internal static class ScriptedRules
{
    internal static CssRuleKind KindOf(CssRule rule, CssRule? parent) =>
        rule switch
        {
            CssStyleRule when parent is CssAtRule { Name: "keyframes" or "-webkit-keyframes" } => CssRuleKind.Keyframe,
            CssStyleRule => CssRuleKind.Style,
            CssNestedDeclarations => CssRuleKind.Declarations,
            CssAtRule at => at.Name switch
            {
                "import" when !at.HasBlock => CssRuleKind.Import,
                "namespace" when !at.HasBlock => CssRuleKind.Namespace,
                "layer" => at.HasBlock ? CssRuleKind.LayerBlock : CssRuleKind.LayerStatement,
                _ when !at.HasBlock => CssRuleKind.None,
                "media" => CssRuleKind.Media,
                "font-face" => CssRuleKind.FontFace,
                "page" => CssRuleKind.Page,
                "keyframes" or "-webkit-keyframes" => CssRuleKind.Keyframes,
                "counter-style" => CssRuleKind.CounterStyle,
                "supports" => CssRuleKind.Supports,
                "container" => CssRuleKind.Container,
                "property" => CssRuleKind.Property,
                "scope" => CssRuleKind.Scope,
                "starting-style" => CssRuleKind.StartingStyle,
                _ => CssRuleKind.None,
            },
            _ => CssRuleKind.None,
        };

    internal static bool IsGroup(CssRuleKind kind) =>
        kind
            is CssRuleKind.Style
                or CssRuleKind.Media
                or CssRuleKind.Supports
                or CssRuleKind.LayerBlock
                or CssRuleKind.Container
                or CssRuleKind.Scope
                or CssRuleKind.StartingStyle
                or CssRuleKind.Keyframes;

    /// <summary>The rules in a rule; the declarations a group in a style rule begins with are the first of them.</summary>
    internal static IReadOnlyList<CssRule> ChildrenOf(CssRule rule) =>
        rule switch
        {
            CssStyleRule style => style.Rules,
            CssAtRule { Declarations.Count: > 0 } at when IsGroup(KindOf(at, null)) => [FirstIn(at), .. at.Rules],
            CssAtRule at => at.Rules,
            _ => [],
        };

    /// <summary>How many rules stand inside each other, this one with them; the parser bounds it for what it read.</summary>
    internal static int DepthOf(CssRule rule)
    {
        int inside = 0;
        foreach (CssRule child in ChildrenOf(rule))
            inside = Math.Max(inside, DepthOf(child));
        return 1 + inside;
    }

    internal static CssRule WithChildren(CssRule rule, IReadOnlyList<CssRule> children)
    {
        CssRule next = rule switch
        {
            CssStyleRule style => new CssStyleRule(style.Prelude, style.Declarations, children, style.Position),
            CssAtRule at => new CssAtRule(at.Name, at.Prelude, at.HasBlock, [], children, at.Position),
            _ => rule,
        };
        // Its declarations are a rule of their own now, which took what they count along.
        next.Added = rule is CssAtRule { Declarations.Count: > 0 } group ? rule.Added - FirstIn(group).Added : rule.Added;
        return next;
    }

    private static CssNestedDeclarations FirstIn(CssAtRule group)
    {
        var first = new CssNestedDeclarations(group.Declarations, group.Position);
        if (group.Added > 0)
            first.Added = BytesOf(first, isWhole: false);
        return first;
    }

    // The rules of a tree nest no deeper than CssLimits.MaxNesting, which bounds the recursion of these.

    /// <summary>The bytes a rule takes, about, with what is read from it again; of it alone, or with the rules in it.</summary>
    internal static long BytesOf(CssRule rule, bool isWhole)
    {
        (IReadOnlyList<CssComponentValue> prelude, IReadOnlyList<CssDeclaration> declarations, IReadOnlyList<CssRule> rules) =
            rule switch
            {
                CssStyleRule style => (style.Prelude, style.Declarations, style.Rules),
                CssAtRule at => (at.Prelude, at.Declarations, at.Rules),
                CssNestedDeclarations nested => ([], nested.Declarations, []),
                _ => (Array.Empty<CssComponentValue>(), Array.Empty<CssDeclaration>(), Array.Empty<CssRule>()),
            };
        long bytes = 4 * CssMemory.Object + CssMemory.Of(prelude);
        foreach (CssDeclaration declaration in declarations)
            bytes += CssMemory.Object + CssMemory.Of(declaration.Name) + CssMemory.Of(declaration.Value);
        bytes *= 2;
        if (isWhole)
            foreach (CssRule child in rules)
                bytes += BytesOf(child, isWhole: true);
        return bytes;
    }

    /// <summary>Counts what a script wrote: the rule and those in it.</summary>
    internal static void Count(CssRule rule)
    {
        rule.Added = BytesOf(rule, isWhole: false);
        foreach (CssRule child in RulesIn(rule))
            Count(child);
    }

    /// <summary>What a script wrote of a rule and of those in it, in bytes.</summary>
    internal static long AddedIn(CssRule rule)
    {
        long bytes = rule.Added;
        foreach (CssRule child in RulesIn(rule))
            bytes += AddedIn(child);
        return bytes;
    }

    private static IReadOnlyList<CssRule> RulesIn(CssRule rule) =>
        rule switch
        {
            CssStyleRule style => style.Rules,
            CssAtRule at => at.Rules,
            _ => [],
        };

    /// <summary>
    /// The rules without those that browsers drop: of an unknown name, with a selector that cannot be read, or at a place where they
    /// may not stand. The same list when it has none.
    /// </summary>
    internal static IReadOnlyList<CssRule> Kept(
        IReadOnlyList<CssRule> rules,
        ISelectorMeter? meter,
        CssRule? parent = null,
        CssSelector? around = null
    )
    {
        List<CssRule>? kept = null;
        // Imports come before the others, and namespaces before all but these.
        int stage = 0;
        for (int i = 0; i < rules.Count; i++)
        {
            meter?.Step(1);
            CssRule? rule = Keep(rules[i], meter, parent, around, ref stage);
            if (kept is null && !ReferenceEquals(rule, rules[i]))
                kept = [.. rules.Take(i)];
            if (kept is not null && rule is not null)
                kept.Add(rule);
        }
        return kept ?? rules;
    }

    private static CssRule? Keep(CssRule rule, ISelectorMeter? meter, CssRule? parent, CssSelector? around, ref int stage)
    {
        CssRuleKind kind = KindOf(rule, parent);
        switch (kind)
        {
            case CssRuleKind.None:
                return null;
            case CssRuleKind.Import:
                return parent is null && stage == 0 ? rule : null;
            case CssRuleKind.Namespace:
                if (parent is not null || stage > 1)
                    return null;
                stage = 1;
                return rule;
            case CssRuleKind.LayerStatement:
                return rule;
        }
        stage = 2;
        if (kind is CssRuleKind.Keyframe or CssRuleKind.Declarations)
            return rule;
        CssSelector? inside = around;
        if (rule is CssStyleRule style)
        {
            meter?.Step(style.Prelude.Count);
            inside = (around is null ? style.KnownSelector : null) ?? CssSelector.ParseRule(style.Prelude, around);
            if (inside is null)
                return null;
        }
        if (!IsGroup(kind) || kind == CssRuleKind.Keyframes)
            return rule;
        IReadOnlyList<CssRule> children = rule is CssStyleRule own ? own.Rules : ((CssAtRule)rule).Rules;
        IReadOnlyList<CssRule> kept = Kept(children, meter, rule, inside);
        return ReferenceEquals(kept, children) ? rule
            : rule is CssAtRule at ? new CssAtRule(at.Name, at.Prelude, at.HasBlock, at.Declarations, kept, at.Position)
            : WithChildren(rule, kept);
    }
}
