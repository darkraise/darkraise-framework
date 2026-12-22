using System.Globalization;
using System.Text;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;

namespace Darkraise.Css;

/// <summary>
/// An element's computed style: one value per property after the cascade, inheritance and <c>var()</c>, with relative
/// lengths in pixels. Equal elements under the same parent share one instance. It is immutable.
/// </summary>
public sealed class ComputedStyle
{
    private readonly CssValue[] _values;

    internal ComputedStyle(
        CssValue[] values,
        IReadOnlyDictionary<string, CustomValue> custom,
        double fontSize,
        int fontSizeKeyword,
        double fontSizeFactor,
        CssColor color,
        bool usesDarkScheme,
        CssLengthContext lengths,
        bool blockifiesChildren,
        bool originallyInline = false
    )
    {
        BlockifiesChildren = blockifiesChildren;
        OriginallyInline = originallyInline;
        _values = values;
        CustomProperties = custom;
        FontSize = fontSize;
        FontSizeKeyword = fontSizeKeyword;
        FontSizeFactor = fontSizeFactor;
        Color = color;
        UsesDarkScheme = usesDarkScheme;
        Lengths = lengths;
    }

    internal IReadOnlyDictionary<string, CustomValue> CustomProperties { get; }

    // The table of custom properties this style made rather than took from its parent, as VarResolver measures it.
    internal long CustomBytes { get; init; }

    internal IReadOnlyList<IReadOnlyList<CssComponentValue>> LargeCustomValues { get; init; } = [];

    internal long Bytes => CssMemory.Object + (8L * _values.Length) + CustomBytes;

    internal double FontSize { get; }

    // The size keyword the font size derives from through em, % and larger/smaller (-1: none) and the factor applied
    // to it, so a change to or from the monospace family recomputes it as Chrome does.
    internal int FontSizeKeyword { get; }

    internal double FontSizeFactor { get; }

    internal CssColor Color { get; }

    // A flex or grid container, or display: contents inside one: its children are blockified.
    internal bool BlockifiesChildren { get; }

    // The display was inline-level before blockification: an absolutely positioned box's static position is then on
    // its line rather than at the start of the next one.
    internal bool OriginallyInline { get; }

    internal bool UsesDarkScheme { get; }

    // What the element's remaining relative values (percentages, gradient lengths) resolve against.
    internal CssLengthContext Lengths { get; }

    internal CssValue Get(CssProperty property) => _values[property.Id];

    internal CssColor ResolveColor(CssValue value) => value is CssColorValue color ? color.Resolve(Color, UsesDarkScheme) : Color;

    /// <summary>
    /// Gets a property's value as Chrome's <c>getComputedStyle()</c> writes it for a value that does not depend on
    /// layout: lengths in pixels (<c>16px</c>), colours as <c>rgb()</c> or <c>rgba()</c>, a numeric
    /// <c>line-height</c> in pixels; a custom property (<c>--name</c>) as its substituted tokens.
    /// </summary>
    /// <param name="propertyName">A longhand, a logical alias or a custom property name.</param>
    /// <returns>The value, or an empty string for a shorthand, an unknown property or an unset custom property.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="propertyName"/> is null.</exception>
    public string GetPropertyValue(string propertyName)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        if (propertyName.StartsWith("--", StringComparison.Ordinal))
            return CustomProperties.TryGetValue(propertyName, out CustomValue? custom)
                ? CssComponentWriter.Write(custom.Values)
                : "";
        return CssProperties.Find(propertyName.ToLowerInvariant()) is { IsShorthand: false } property
            ? ComputedValueWriter.Write(this, property)
            : "";
    }
}

/// <summary>Computed values written as Chrome's <c>getComputedStyle()</c> writes them.</summary>
internal static class ComputedValueWriter
{
    private static readonly CssProperty LineHeight = CssProperties.Find("line-height")!;
    private static readonly CssProperty BoxShadow = CssProperties.Find("box-shadow")!;

    internal static string Write(ComputedStyle style, CssProperty property)
    {
        CssValue value = style.Get(property);
        if (property == LineHeight && value is CssNumericLiteral { Unit: CssUnit.None } number)
            return Number(number.Value * style.FontSize) + "px";
        var builder = new StringBuilder();
        Write(builder, value, style, property == BoxShadow);
        return builder.ToString();
    }

    // Without a style the value is a specified one, whose colours stay as they are written.
    internal static void Write(StringBuilder builder, CssValue value, ComputedStyle? style, bool boxShadow)
    {
        switch (value)
        {
            case CssNumericLiteral literal:
                builder.Append(Number(literal.Value)).Append(Unit(literal.Unit));
                break;
            case CssNumeric math:
                builder.Append(math is CssNumericMinMax or CssNumericClamp ? "" : "calc").Append(math.ToString());
                break;
            case CssColorValue color:
                builder.Append(Color(color, style));
                break;
            case CssString text when IsIdentifierSequence(text.Text):
                builder.Append(text.Text);
                break;
            case CssString text:
                Selectors.CssSerializer.WriteString(builder, text.Text);
                break;
            case CssShadow shadow:
                builder.Append(Color(shadow.Color, style)).Append(' ');
                Write(builder, shadow.OffsetX, style, boxShadow);
                builder.Append(' ');
                Write(builder, shadow.OffsetY, style, boxShadow);
                builder.Append(' ');
                Write(builder, shadow.Blur, style, boxShadow);
                if (boxShadow)
                {
                    builder.Append(' ');
                    Write(builder, shadow.Spread, style, boxShadow);
                }
                if (shadow.Inset)
                    builder.Append(" inset");
                break;
            case CssPosition position:
                Write(builder, position.X, style, boxShadow);
                builder.Append(' ');
                Write(builder, position.Y, style, boxShadow);
                break;
            case CssValueList list:
                string separator = list.Separator switch
                {
                    CssSeparator.Comma => ", ",
                    CssSeparator.Slash => " / ",
                    _ => " ",
                };
                for (int i = 0; i < list.Items.Count; i++)
                {
                    if (i > 0)
                        builder.Append(separator);
                    Write(builder, list.Items[i], style, boxShadow);
                }
                break;
            default:
                builder.Append(value.ToString());
                break;
        }
    }

    private static string Color(CssColorValue color, ComputedStyle? style) =>
        (style is null ? color.ToString() : color.Resolve(style.Color, style.UsesDarkScheme).ToString()) ?? "";

    // Chrome writes a font family name that is one identifier unquoted.
    private static bool IsIdentifierSequence(string name)
    {
        if (
            name.Length == 0
            || char.IsAsciiDigit(name[0])
            || (name[0] == '-' && (name.Length == 1 || char.IsAsciiDigit(name[1])))
        )
            return false;
        foreach (char c in name)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' || c >= 0x80))
                return false;
        return true;
    }

    // Chrome writes at most six significant digits.
    internal static string Number(double value)
    {
        if (value == 0)
            return "0";
        string text = value.ToString("G6", CultureInfo.InvariantCulture);
        return text.Contains('E', StringComparison.Ordinal) ? value.ToString("0.#####", CultureInfo.InvariantCulture) : text;
    }

    private static string Unit(CssUnit unit) =>
        unit switch
        {
            CssUnit.None => "",
            CssUnit.Percent => "%",
            _ => unit.ToString().ToLowerInvariant(),
        };
}

/// <summary>Writes a declared value as an inline style's property gives it back.</summary>
internal static class SpecifiedValueWriter
{
    // A keyword or a colour's name is written lowercase, as it is, not as what it stands for; a number and any other
    // colour in one form; the rest as it was written.
    internal static string Write(CssValue value, IReadOnlyList<CssComponentValue> written) =>
        value switch
        {
            CssKeyword or CssColorValue when written is [CssToken { Kind: CssTokenKind.Ident } name] =>
                name.Value.ToLowerInvariant(),
            CssNumericLiteral or CssColorValue or CssUrl => Write(value),
            _ => CssComponentWriter.Write(written),
        };

    internal static string Write(CssValue value)
    {
        var builder = new StringBuilder();
        if (value is CssUrl url)
        {
            Selectors.CssSerializer.WriteString(builder.Append("url("), url.Address);
            return builder.Append(')').ToString();
        }
        ComputedValueWriter.Write(builder, value, null, boxShadow: true);
        return builder.ToString();
    }
}
