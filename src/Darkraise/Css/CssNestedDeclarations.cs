namespace Darkraise.Css;

/// <summary>
/// Declarations of a block that follow a nested rule. They apply in their place among the nested rules, with the
/// selector of the rule that holds them.
/// </summary>
public sealed class CssNestedDeclarations : CssRule
{
    internal CssNestedDeclarations(IReadOnlyList<CssDeclaration> declarations, CssSourcePosition position)
        : base(position) => Declarations = declarations;

    /// <summary>Gets the declarations, in order.</summary>
    public IReadOnlyList<CssDeclaration> Declarations { get; }
}
