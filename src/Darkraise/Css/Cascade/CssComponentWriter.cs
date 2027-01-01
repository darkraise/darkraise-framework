using System.Globalization;
using System.Text;
using Darkraise.Css.Selectors;

namespace Darkraise.Css.Cascade;

/// <summary>Component values written back as CSS text: custom property values and report subjects.</summary>
internal static class CssComponentWriter
{
    internal static string Write(IReadOnlyList<CssComponentValue> values, int maxLength = int.MaxValue)
    {
        var builder = new StringBuilder();
        foreach (CssComponentValue value in values)
        {
            Write(builder, value);
            if (builder.Length > maxLength)
                return builder.ToString(0, maxLength) + "…";
        }
        return builder.ToString();
    }

    // The length of the text a value writes, without building it: the size var() substitution is held to.
    internal static int Length(CssComponentValue value) =>
        value switch
        {
            CssFunction function => function.Name.Length + 2 + Length(function.Arguments),
            CssSimpleBlock block => 2 + Length(block.Contents),
            CssToken token => TokenLength(token),
            _ => 0,
        };

    internal static int Length(IReadOnlyList<CssComponentValue> values)
    {
        int length = 0;
        foreach (CssComponentValue value in values)
            length += Length(value);
        return length;
    }

    private static int TokenLength(CssToken token) =>
        token.Kind switch
        {
            CssTokenKind.Ident or CssTokenKind.Delim or CssTokenKind.UnicodeRange => token.Value.Length,
            CssTokenKind.AtKeyword or CssTokenKind.Hash => token.Value.Length + 1,
            CssTokenKind.String => token.Value.Length + 2,
            CssTokenKind.Url => token.Value.Length + 7,
            CssTokenKind.Number or CssTokenKind.Percentage or CssTokenKind.Dimension => Number(token).Length + token.Unit.Length,
            CssTokenKind.Cdo => 4,
            CssTokenKind.Cdc => 3,
            _ => 1,
        };

    private static void Write(StringBuilder builder, CssComponentValue value)
    {
        switch (value)
        {
            case CssFunction function:
                CssSerializer.WriteIdentifier(builder, function.Name);
                builder.Append('(');
                foreach (CssComponentValue argument in function.Arguments)
                    Write(builder, argument);
                builder.Append(')');
                break;
            case CssSimpleBlock block:
                (char open, char close) = block.Opening switch
                {
                    CssTokenKind.OpenBracket => ('[', ']'),
                    CssTokenKind.OpenBrace => ('{', '}'),
                    _ => ('(', ')'),
                };
                builder.Append(open);
                foreach (CssComponentValue item in block.Contents)
                    Write(builder, item);
                builder.Append(close);
                break;
            case CssToken token:
                WriteToken(builder, token);
                break;
        }
    }

    private static void WriteToken(StringBuilder builder, CssToken token)
    {
        switch (token.Kind)
        {
            case CssTokenKind.Ident:
                CssSerializer.WriteIdentifier(builder, token.Value);
                break;
            case CssTokenKind.AtKeyword:
                CssSerializer.WriteIdentifier(builder.Append('@'), token.Value);
                break;
            case CssTokenKind.Hash:
                // A colour's digits need no escape, which an identifier's first one would get.
                builder.Append('#');
                if (token.Value.All(char.IsAsciiHexDigit))
                    builder.Append(token.Value);
                else
                    CssSerializer.WriteIdentifier(builder, token.Value);
                break;
            case CssTokenKind.String:
                CssSerializer.WriteString(builder, token.Value);
                break;
            case CssTokenKind.Url:
                // Quoted, as Chrome writes it: the address can hold what would end an unquoted one.
                CssSerializer.WriteString(builder.Append("url("), token.Value);
                builder.Append(')');
                break;
            case CssTokenKind.Delim:
            case CssTokenKind.UnicodeRange:
                builder.Append(token.Value);
                break;
            case CssTokenKind.Number:
                builder.Append(Number(token));
                break;
            case CssTokenKind.Percentage:
                builder.Append(Number(token)).Append('%');
                break;
            case CssTokenKind.Dimension:
                CssSerializer.WriteIdentifier(builder.Append(Number(token)), token.Unit);
                break;
            case CssTokenKind.Whitespace:
                builder.Append(' ');
                break;
            default:
                builder.Append(
                    token.Kind switch
                    {
                        CssTokenKind.Colon => ":",
                        CssTokenKind.Semicolon => ";",
                        CssTokenKind.Comma => ",",
                        CssTokenKind.Cdo => "<!--",
                        CssTokenKind.Cdc => "-->",
                        CssTokenKind.OpenBracket => "[",
                        CssTokenKind.CloseBracket => "]",
                        CssTokenKind.OpenParenthesis => "(",
                        CssTokenKind.CloseParenthesis => ")",
                        CssTokenKind.OpenBrace => "{",
                        CssTokenKind.CloseBrace => "}",
                        _ => "",
                    }
                );
                break;
        }
    }

    private static string Number(CssToken token)
    {
        string text = token.NumericValue.ToString("R", CultureInfo.InvariantCulture);
        return token.HasSign && token.NumericValue >= 0 ? "+" + text : text;
    }
}
