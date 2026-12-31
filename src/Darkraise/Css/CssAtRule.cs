namespace Darkraise.Css;

/// <summary>An at-rule such as <c>@media</c>, <c>@font-face</c> or <c>@import</c>, with or without a block.</summary>
public sealed class CssAtRule : CssRule
{
    internal CssAtRule(
        string name,
        IReadOnlyList<CssComponentValue> prelude,
        bool hasBlock,
        IReadOnlyList<CssDeclaration> declarations,
        IReadOnlyList<CssRule> rules,
        CssSourcePosition position
    )
        : base(position)
    {
        Name = name;
        Prelude = prelude;
        HasBlock = hasBlock;
        Declarations = declarations;
        Rules = rules;
    }

    // What the cascade read the whole of it into: the condition of a container, a registered property or keyframes.
    internal object? Meaning { get; set; }

    /// <summary>Gets the name without the at sign, ASCII-lowercased.</summary>
    public string Name { get; }

    /// <summary>Gets the component values between the name and the block or semicolon.</summary>
    public IReadOnlyList<CssComponentValue> Prelude { get; }

    /// <summary>Gets whether the rule has a block; one ended by a semicolon, a closing brace or the sheet has none.</summary>
    public bool HasBlock { get; }

    /// <summary>Gets the declarations before the block's first rule (those of <c>@font-face</c>, for instance).</summary>
    public IReadOnlyList<CssDeclaration> Declarations { get; }

    /// <summary>
    /// Gets the block's rules in order; declarations that follow a rule are a <see cref="CssNestedDeclarations"/>.
    /// </summary>
    public IReadOnlyList<CssRule> Rules { get; }
}
