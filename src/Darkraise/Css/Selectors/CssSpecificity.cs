namespace Darkraise.Css.Selectors;

/// <summary>A selector's specificity (Selectors Level 4 §17): ids, then classes, attributes and pseudo-classes, then types.</summary>
internal readonly record struct CssSpecificity(int Ids, int Classes, int Types) : IComparable<CssSpecificity>
{
    internal static readonly CssSpecificity Class = new(0, 1, 0);

    internal static readonly CssSpecificity Type = new(0, 0, 1);

    public int CompareTo(CssSpecificity other) =>
        Ids != other.Ids ? Ids.CompareTo(other.Ids)
        : Classes != other.Classes ? Classes.CompareTo(other.Classes)
        : Types.CompareTo(other.Types);

    public static CssSpecificity operator +(CssSpecificity left, CssSpecificity right) =>
        new(left.Ids + right.Ids, left.Classes + right.Classes, left.Types + right.Types);

    public static bool operator <(CssSpecificity left, CssSpecificity right) => left.CompareTo(right) < 0;

    public static bool operator >(CssSpecificity left, CssSpecificity right) => left.CompareTo(right) > 0;

    public static bool operator <=(CssSpecificity left, CssSpecificity right) => left.CompareTo(right) <= 0;

    public static bool operator >=(CssSpecificity left, CssSpecificity right) => left.CompareTo(right) >= 0;

    internal static CssSpecificity Max(IEnumerable<ComplexSelector> selectors)
    {
        CssSpecificity max = default;
        foreach (ComplexSelector selector in selectors)
            if (selector.Specificity > max)
                max = selector.Specificity;
        return max;
    }

    public override string ToString() => $"({Ids},{Classes},{Types})";
}
