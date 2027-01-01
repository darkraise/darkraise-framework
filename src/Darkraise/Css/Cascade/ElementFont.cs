using System.Runtime.CompilerServices;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>
/// Measures the fonts that <c>ex</c> and <c>ch</c> are parts of, for the styles of one engine: half an em each until layout
/// gives its measurer, as CSS Values allows when the font is unknown.
/// </summary>
/// <param name="meter">Counts the work.</param>
internal sealed class FontUnits(ISelectorMeter? meter)
{
    /// <summary>
    /// So many fonts are measured at their own size. A measurer keeps every font that it is asked for, and a script can ask for
    /// another size as often as it likes: later ones are measured at one size, and half an em stands in past as many of those.
    /// </summary>
    internal const int MostMeasured = 4096;

    private const double OneSize = 16;

    private readonly Dictionary<ElementFont, (double Ex, double Ch)> _known = [];
    private int _measured;

    private Func<ElementFont, (double Ex, double Ch)> _measure = font => (font.Size / 2, font.Size / 2);

    internal object? Measurer { get; private set; }

    internal ISelectorMeter? Meter => meter;

    // Whether any length was a part of a font since the fonts last moved.
    internal bool IsRead { get; private set; }

    internal int Generation { get; private set; }

    /// <summary>Takes another measurer.</summary>
    /// <param name="measurer">What the measures come from.</param>
    /// <param name="measure">The x-height of a font and the advance of its "0", in CSS pixels.</param>
    internal void Use(object measurer, Func<ElementFont, (double Ex, double Ch)> measure)
    {
        (Measurer, _measure) = (measurer, measure);
        Moved();
    }

    internal void Moved()
    {
        Generation++;
        IsRead = false;
        _known.Clear();
    }

    internal (double Ex, double Ch) Measure(ElementFont font)
    {
        IsRead = true;
        meter?.Step(1 + ((font.Family as CssValueList)?.Items.Count ?? 0));
        if (_measured < MostMeasured)
            return AtOwnSize(font);
        double scale = font.Size / OneSize;
        (double ex, double ch) = AtOwnSize(new ElementFont(this, font.Family, OneSize, font.Weight, font.Style, font.Stretch));
        return (ex * scale, ch * scale);
    }

    private (double Ex, double Ch) AtOwnSize(ElementFont font)
    {
        if (_known.TryGetValue(font, out (double Ex, double Ch) known))
            return known;
        if (_measured == 2 * MostMeasured)
            return (font.Size / 2, font.Size / 2);
        _measured++;
        return _known[font] = _measure(font);
    }
}

/// <summary>An element's font, measured when a length first asks: a page's font is not loaded for a style alone.</summary>
internal sealed class ElementFont(
    FontUnits units,
    CssValue family,
    double size,
    CssValue weight,
    CssValue style,
    CssValue stretch
) : IEquatable<ElementFont>
{
    // Every element may have a list of its own length to hash: what is past these only makes two of them look alike.
    private const int HashedFamilies = 8;
    private const int HashedCharacters = 64;

    private (int Generation, double Ex, double Ch)? _measured;

    internal CssValue Family => family;

    internal double Size => size;

    internal CssValue Weight => weight;

    internal CssValue Style => style;

    internal CssValue Stretch => stretch;

    internal double ExHeight => Measured().Ex;

    internal double ChWidth => Measured().Ch;

    private (int Generation, double Ex, double Ch) Measured()
    {
        if (_measured is { } known && known.Generation == units.Generation)
            return known;
        (double ex, double ch) = units.Measure(this);
        _measured = (units.Generation, ex, ch);
        return _measured.Value;
    }

    public bool Equals(ElementFont? other)
    {
        if (ReferenceEquals(this, other))
            return true;
        units.Meter?.Step(1);
        return other is not null
            && size.Equals(other.Size)
            && StyleDifference.Same(weight, other.Weight, units.Meter)
            && StyleDifference.Same(style, other.Style, units.Meter)
            && StyleDifference.Same(stretch, other.Stretch, units.Meter)
            && StyleDifference.Same(family, other.Family, units.Meter);
    }

    public override bool Equals(object? obj) => Equals(obj as ElementFont);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(size);
        foreach (CssValue value in (ReadOnlySpan<CssValue>)[weight, style, stretch])
            hash.Add(HashOf(value));
        if (family is CssValueList { Items: var families })
        {
            hash.Add(families.Count);
            for (int i = 0; i < Math.Min(families.Count, HashedFamilies); i++)
                hash.Add(HashOf(families[i]));
        }
        else
            hash.Add(HashOf(family));
        return hash.ToHashCode();
    }

    // Values that StyleDifference.Same takes for the same have the same one.
    private static int HashOf(CssValue value) =>
        value switch
        {
            CssNumericLiteral number => number.Value.GetHashCode(),
            CssString text => HashOf(text.Text),
            CssCustomIdent ident => HashOf(ident.Name),
            CssKeyword => RuntimeHelpers.GetHashCode(value),
            _ => value.GetType().GetHashCode(),
        };

    private static int HashOf(string name) =>
        HashCode.Combine(name.Length, string.GetHashCode(name.AsSpan(0, Math.Min(name.Length, HashedCharacters))));
}
