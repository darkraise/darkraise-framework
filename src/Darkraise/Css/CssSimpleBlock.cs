namespace Darkraise.Css;

/// <summary>A block in parentheses, square brackets or braces inside a prelude or a value.</summary>
public sealed class CssSimpleBlock : CssComponentValue
{
    internal CssSimpleBlock(CssTokenKind opening, IReadOnlyList<CssComponentValue> contents)
    {
        Opening = opening;
        Contents = contents;
    }

    /// <summary>
    /// Gets the token that opens the block: <see cref="CssTokenKind.OpenParenthesis"/>,
    /// <see cref="CssTokenKind.OpenBracket"/> or <see cref="CssTokenKind.OpenBrace"/>.
    /// </summary>
    public CssTokenKind Opening { get; }

    /// <summary>Gets the component values between the opening and closing tokens.</summary>
    public IReadOnlyList<CssComponentValue> Contents { get; }
}
