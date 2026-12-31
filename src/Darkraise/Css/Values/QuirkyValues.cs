using System.Buffers;
using System.Globalization;

namespace Darkraise.Css.Values;

/// <summary>
/// What a document in quirks mode reads where a value is not valid (Quirks Mode Standard §3.1 and §3.2): a colour without its
/// <c>#</c> and a length without its unit, outside of functions, in the properties that old pages wrote so.
/// </summary>
internal static class QuirkyValues
{
    private static readonly HashSet<string> Colours = new(StringComparer.Ordinal)
    {
        "background-color",
        "border-color",
        "border-top-color",
        "border-right-color",
        "border-bottom-color",
        "border-left-color",
        "color",
    };

    private static readonly HashSet<string> Lengths = new(StringComparer.Ordinal)
    {
        "background-position",
        "border-spacing",
        "border-top-width",
        "border-right-width",
        "border-bottom-width",
        "border-left-width",
        "border-width",
        "bottom",
        "clip",
        "font-size",
        "height",
        "left",
        "letter-spacing",
        "margin-right",
        "margin-left",
        "margin-top",
        "margin-bottom",
        "margin",
        "max-height",
        "max-width",
        "min-height",
        "min-width",
        "padding-top",
        "padding-bottom",
        "padding-left",
        "padding-right",
        "padding",
        "right",
        "text-indent",
        "top",
        "vertical-align",
        "width",
        "word-spacing",
    };

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    /// <summary>The value with what it leaves out put in; null where that makes no difference.</summary>
    internal static IReadOnlyList<CssComponentValue>? Read(string property, IReadOnlyList<CssComponentValue> value)
    {
        Func<CssToken, CssToken?>? read =
            Colours.Contains(property) ? Colour
            : Lengths.Contains(property) ? Length
            : null;
        if (read is null)
            return null;
        CssComponentValue[]? changed = null;
        for (int i = 0; i < value.Count; i++)
            if (value[i] is CssToken token && read(token) is { } better)
                (changed ??= [.. value])[i] = better;
        return changed;
    }

    private static CssToken? Length(CssToken token) =>
        token.Kind == CssTokenKind.Number ? CssToken.Dimension(token.NumericValue, token.IsInteger, "px") : null;

    private static CssToken? Colour(CssToken token)
    {
        string? digits = token.Kind switch
        {
            CssTokenKind.Ident => token.Value,
            // The zeros a number began with are gone.
            CssTokenKind.Number
            or CssTokenKind.Dimension when token is { IsInteger: true, HasSign: false, NumericValue: >= 0 and < 1_000_000 } => (
                (int)token.NumericValue
            ).ToString(CultureInfo.InvariantCulture) + token.Unit,
            _ => null,
        };
        if (digits is null)
            return null;
        if (token.Kind != CssTokenKind.Ident)
            digits = digits.PadLeft(6, '0');
        return digits.Length is 3 or 6 && digits.AsSpan().IndexOfAnyExcept(HexDigits) < 0
            ? CssToken.Hash(digits, isId: false)
            : null;
    }
}
