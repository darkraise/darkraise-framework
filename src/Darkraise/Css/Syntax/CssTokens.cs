using Darkraise.Css.Selectors;

namespace Darkraise.Css.Syntax;

/// <summary>Component values compared by what they say.</summary>
internal static class CssTokens
{
    // Blocks nest no deeper than the parser lets them.
    internal static bool Same(
        IReadOnlyList<CssComponentValue> before,
        IReadOnlyList<CssComponentValue> after,
        ISelectorMeter? meter
    )
    {
        if (ReferenceEquals(before, after))
            return true;
        if (before.Count != after.Count)
            return false;
        meter?.Step(before.Count);
        for (int i = 0; i < before.Count; i++)
        {
            bool same =
                ReferenceEquals(before[i], after[i])
                || (before[i], after[i]) switch
                {
                    (CssToken a, CssToken b) => (a.Kind, a.Value, a.Unit, a.IsInteger, a.HasSign, a.IsIdHash)
                        == (b.Kind, b.Value, b.Unit, b.IsInteger, b.HasSign, b.IsIdHash)
                        && a.NumericValue.Equals(b.NumericValue),
                    (CssFunction a, CssFunction b) => a.Name == b.Name && Same(a.Arguments, b.Arguments, meter),
                    (CssSimpleBlock a, CssSimpleBlock b) => a.Opening == b.Opening && Same(a.Contents, b.Contents, meter),
                    _ => false,
                };
            if (!same)
                return false;
        }
        return true;
    }
}
