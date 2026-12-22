namespace Darkraise.Css;

/// <summary>A rule of a style sheet: a <see cref="CssStyleRule"/>, a <see cref="CssAtRule"/> or a <see cref="CssNestedDeclarations"/>.</summary>
public abstract class CssRule
{
    private protected CssRule(CssSourcePosition position) => Position = position;

    internal CssSourcePosition Position { get; }
}
