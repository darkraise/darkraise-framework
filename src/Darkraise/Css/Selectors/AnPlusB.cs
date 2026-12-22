namespace Darkraise.Css.Selectors;

// CSS Syntax §6.2's <an+b> over component values; values past an int are clamped, as Chrome keeps them.
internal static class AnPlusB
{
    internal static bool TryParse(IReadOnlyList<CssComponentValue> values, ref int i, int end, out int a, out int b)
    {
        a = 0;
        b = 0;
        if (i >= end)
            return false;
        switch (values[i])
        {
            case CssToken { Kind: CssTokenKind.Ident } ident when ident.Value.Equals("odd", StringComparison.OrdinalIgnoreCase):
                (a, b) = (2, 1);
                i++;
                return true;
            case CssToken { Kind: CssTokenKind.Ident } ident when ident.Value.Equals("even", StringComparison.OrdinalIgnoreCase):
                (a, b) = (2, 0);
                i++;
                return true;
            case CssToken { Kind: CssTokenKind.Number, IsInteger: true } number:
                b = Clamp(number.NumericValue);
                i++;
                return true;
            case CssToken { Kind: CssTokenKind.Dimension, IsInteger: true } dimension:
                a = Clamp(dimension.NumericValue);
                i++;
                return TryTail(values, ref i, end, dimension.Unit.ToLowerInvariant(), ref b);
            case CssToken { Kind: CssTokenKind.Ident } ident:
            {
                string text = ident.Value.ToLowerInvariant();
                a = 1;
                if (text.StartsWith('-'))
                {
                    a = -1;
                    text = text[1..];
                }
                i++;
                return TryTail(values, ref i, end, text, ref b);
            }
            // `+n…`: the plus sign is a delimiter, with no whitespace before the identifier.
            case CssToken { Kind: CssTokenKind.Delim, Value: "+" }
                when i + 1 < end && values[i + 1] is CssToken { Kind: CssTokenKind.Ident } ident && !ident.Value.StartsWith('-'):
                a = 1;
                i += 2;
                return TryTail(values, ref i, end, ident.Value.ToLowerInvariant(), ref b);
            default:
                return false;
        }
    }

    // What follows the coefficient: `n`, `n-` with a signless integer next, or `n-<digits>`.
    private static bool TryTail(IReadOnlyList<CssComponentValue> values, ref int i, int end, string text, ref int b)
    {
        if (text == "n")
        {
            int after = i;
            SelectorParser.SkipWhitespace(values, ref after, end);
            switch (after < end ? values[after] : null)
            {
                case CssToken { Kind: CssTokenKind.Number, IsInteger: true, HasSign: true } signed:
                    b = Clamp(signed.NumericValue);
                    i = after + 1;
                    return true;
                case CssToken { Kind: CssTokenKind.Delim, Value: "+" or "-" } sign:
                    after++;
                    SelectorParser.SkipWhitespace(values, ref after, end);
                    if (
                        after >= end
                        || values[after] is not CssToken { Kind: CssTokenKind.Number, IsInteger: true, HasSign: false } signless
                    )
                        return false;
                    b = Clamp(sign.Value == "-" ? -signless.NumericValue : signless.NumericValue);
                    i = after + 1;
                    return true;
                default:
                    return true;
            }
        }
        if (text == "n-")
        {
            int after = i;
            SelectorParser.SkipWhitespace(values, ref after, end);
            if (
                after >= end
                || values[after] is not CssToken { Kind: CssTokenKind.Number, IsInteger: true, HasSign: false } signless
            )
                return false;
            b = Clamp(-signless.NumericValue);
            i = after + 1;
            return true;
        }
        if (
            text.Length > 2
            && text.StartsWith("n-", StringComparison.Ordinal)
            && text.AsSpan(2).IndexOfAnyExceptInRange('0', '9') < 0
        )
        {
            b = Clamp(-double.Parse(text.AsSpan(2), System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }
        return false;
    }

    private static int Clamp(double value) => (int)Math.Clamp(value, int.MinValue, int.MaxValue);
}
