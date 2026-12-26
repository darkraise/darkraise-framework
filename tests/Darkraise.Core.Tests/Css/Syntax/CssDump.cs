using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Syntax;

namespace Darkraise.Tests.Css.Syntax;

// A compact text form of tokens and component values, so a test states what it expects in one string.
internal static class CssDump
{
    internal static string Tokens(string css) =>
        string.Concat(CssTokenizer.Tokenize(css, CancellationToken.None).Tokens.Select(Token));

    internal static string Values(IEnumerable<CssComponentValue> values) => string.Concat(values.Select(Value));

    internal static string Value(CssComponentValue value) =>
        value switch
        {
            CssFunction function => $"<fn {function.Name}>{Values(function.Arguments)}<)>",
            CssSimpleBlock block => block.Opening switch
            {
                CssTokenKind.OpenParenthesis => $"({Values(block.Contents)})",
                CssTokenKind.OpenBracket => $"[{Values(block.Contents)}]",
                _ => $"{{{Values(block.Contents)}}}",
            },
            CssToken token => Token(token),
            _ => throw new ArgumentException(value.GetType().Name),
        };

    internal static string Declaration(CssDeclaration declaration) =>
        $"{declaration.Name}:{Values(declaration.Value)}{(declaration.Important ? "!" : "")};";

    internal static string Rules(IEnumerable<CssRule> rules) => string.Join(" ", rules.Select(Rule));

    internal static string Rule(CssRule rule)
    {
        var text = new StringBuilder();
        switch (rule)
        {
            case CssStyleRule style:
                text.Append(Values(style.Prelude)).Append('{');
                Body(text, style.Declarations, style.Rules);
                text.Append('}');
                break;
            case CssAtRule at:
                text.Append('@').Append(at.Name).Append(Values(at.Prelude));
                if (at.HasBlock)
                {
                    text.Append('{');
                    Body(text, at.Declarations, at.Rules);
                    text.Append('}');
                }
                else
                {
                    text.Append(';');
                }
                break;
            case CssNestedDeclarations nested:
                text.Append("nested{").Append(string.Concat(nested.Declarations.Select(Declaration))).Append('}');
                break;
        }
        return text.ToString();
    }

    private static void Body(StringBuilder text, IReadOnlyList<CssDeclaration> declarations, IReadOnlyList<CssRule> rules)
    {
        text.Append(string.Concat(declarations.Select(Declaration)));
        if (rules.Count > 0)
            text.Append(declarations.Count > 0 ? " " : "").Append(Rules(rules));
    }

    private static string Token(CssToken token) =>
        token.Kind switch
        {
            CssTokenKind.Ident => $"<ident {token.Value}>",
            CssTokenKind.Function => $"<fn {token.Value}>",
            CssTokenKind.AtKeyword => $"<@{token.Value}>",
            CssTokenKind.Hash => $"<hash {token.Value}{(token.IsIdHash ? " id" : "")}>",
            CssTokenKind.String => $"<string {token.Value}>",
            CssTokenKind.BadString => "<bad-string>",
            CssTokenKind.Url => $"<url {token.Value}>",
            CssTokenKind.BadUrl => "<bad-url>",
            CssTokenKind.Delim => $"<delim {token.Value}>",
            CssTokenKind.Number => $"<number {Number(token)}>",
            CssTokenKind.Percentage => $"<percentage {Number(token)}>",
            CssTokenKind.Dimension => $"<dimension {Number(token)} {token.Unit}>",
            CssTokenKind.Whitespace => "< >",
            CssTokenKind.Cdo => "<cdo>",
            CssTokenKind.Cdc => "<cdc>",
            CssTokenKind.Colon => "<:>",
            CssTokenKind.Semicolon => "<;>",
            CssTokenKind.Comma => "<,>",
            CssTokenKind.OpenBracket => "<[>",
            CssTokenKind.CloseBracket => "<]>",
            CssTokenKind.OpenParenthesis => "<(>",
            CssTokenKind.CloseParenthesis => "<)>",
            CssTokenKind.OpenBrace => "<{>",
            CssTokenKind.CloseBrace => "<}>",
            _ => throw new ArgumentOutOfRangeException(nameof(token)),
        };

    private static string Number(CssToken token) =>
        token.NumericValue.ToString("R", CultureInfo.InvariantCulture) + (token.IsInteger ? "i" : "");
}
