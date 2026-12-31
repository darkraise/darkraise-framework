namespace Darkraise.Css;

/// <summary>A style rule: a selector prelude and a block of declarations and nested rules.</summary>
public sealed class CssStyleRule : CssRule
{
    internal CssStyleRule(
        IReadOnlyList<CssComponentValue> prelude,
        IReadOnlyList<CssDeclaration> declarations,
        IReadOnlyList<CssRule> rules,
        CssSourcePosition position
    )
        : base(position)
    {
        Prelude = prelude;
        Declarations = declarations;
        Rules = rules;
    }

    // Its selectors, where they were read already and stand in no other rule.
    internal CssSelector? KnownSelector => Read is { Parent: null } read ? read.Selector : null;

    /// <summary>Gets the component values before the block: the selector list, not yet parsed.</summary>
    public IReadOnlyList<CssComponentValue> Prelude { get; }

    /// <summary>Gets the declarations before the block's first nested rule.</summary>
    public IReadOnlyList<CssDeclaration> Declarations { get; }

    /// <summary>
    /// Gets the nested rules in order; declarations that follow a nested rule are a <see cref="CssNestedDeclarations"/>.
    /// </summary>
    public IReadOnlyList<CssRule> Rules { get; }
}
