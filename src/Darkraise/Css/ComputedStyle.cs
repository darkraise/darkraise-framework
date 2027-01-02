using System.Numerics;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;

namespace Darkraise.Css;

/// <summary>
/// An element's computed style: one value per property after the cascade, inheritance and <c>var()</c>, with relative
/// lengths in pixels. Equal elements under the same parent share one instance. It is immutable.
/// </summary>
public sealed partial class ComputedStyle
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
        Flow = new StyleFlow(
            values[FlowProperties.Direction.Id] is CssKeyword { Name: "rtl" },
            FlowProperties.ModeOf(values[FlowProperties.WritingMode.Id])
        );
    }

    // Which way the element's own lines run. A box asks its LayoutBox.Flow: the root's is that of the body.
    internal StyleFlow Flow { get; }

    // Whether the element would be vertical but for its display, or for a host that sets no vertical text.
    internal bool KeptHorizontal { get; init; }

    // The mode of the box its children stand in, which for display: contents is that of the box around it.
    internal WritingMode ModeAroundChildren { get; init; }

    internal IReadOnlyDictionary<string, CustomValue> CustomProperties { get; }

    // Those that the children have without declarations of their own.
    internal IReadOnlyDictionary<string, CustomValue> PassedCustomProperties
    {
        get => _passed ?? CustomProperties;
        init => _passed = value;
    }

    private readonly IReadOnlyDictionary<string, CustomValue>? _passed;

    // The properties of StyleComputer.SvgPlacing the cascade set, as bits.
    internal int DeclaredPlacing { get; init; }

    // Whether a rule or the style attribute sets one of StyleComputer.SvgPlacing, so that the attribute of its name does not.
    internal bool IsDeclared(CssProperty property)
    {
        if (DeclaredPlacing == 0)
            return false;
        for (int i = 0; i < StyleComputer.SvgPlacing.Length; i++)
            if (StyleComputer.SvgPlacing[i] == property)
                return (DeclaredPlacing & 1 << i) != 0;
        return false;
    }

    // A form control the user agent draws, whose border and background no rule of the page sets.
    internal bool KeepsControlFrame { get; init; }

    // Whether the page sets the margin rather than the user agent, whose margins quirks mode drops at the edges of a cell.
    internal bool HasOwnMarginTop => (OwnMargins & 1) != 0;

    internal bool HasOwnMarginBottom => (OwnMargins & 1 << 2) != 0;

    // The sides whose margin the page sets, as bits from the top clockwise. Those at the left and right are noted only where the
    // text is vertical: nothing else asks for them.
    internal int OwnMargins { get; init; }

    // The style of a file input's button (::file-selector-button), for layout and painting; null for any other element.
    internal ComputedStyle? FileButton { get; set; }

    // The table of custom properties this style made rather than took from its parent, as VarResolver measures it.
    internal long CustomBytes { get; init; }

    // The values this style has to itself, apart from the large ones that elements of one style attribute share.
    internal long ValueBytes { get; init; }

    internal IReadOnlyList<CssValue> LargeValues { get; init; } = [];

    internal long Bytes => CssMemory.Object + (8L * _values.Length) + CustomBytes + ValueBytes;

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

    // Of the longhands, by their ids.
    internal ReadOnlySpan<CssValue> Values => _values;

    internal CssColor ResolveColor(CssValue? value)
    {
        if (value is not CssColorValue color)
            return Color;
        Step(color.Size);
        return color.Resolve(Color, UsesDarkScheme);
    }

    // Tells the page's meter of a walk over so many parts of a value: every box of the style may make it.
    internal void Step(int parts)
    {
        if (parts > 1)
            Lengths.Meter?.Step(parts);
    }

    // The matrix of the transform list, and the border box size it was made for unless it is the same for every size: the
    // boxes that share a style mostly share it too.
    internal (float Width, float Height, bool AnySize, Matrix3x2 Matrix)? TransformMatrix { get; set; }

    /// <summary>
    /// Gets a property's value as Chrome's <c>getComputedStyle()</c> writes it for a value that does not depend on
    /// layout: lengths in pixels (<c>16px</c>), colours as <c>rgb()</c> or <c>rgba()</c>, a numeric
    /// <c>line-height</c> in pixels; a custom property (<c>--name</c>) as its substituted tokens.
    /// </summary>
    /// <param name="propertyName">A longhand, physical or logical, <c>white-space</c> or a custom property name.</param>
    /// <returns>The value, or an empty string for any other shorthand, an unknown property or an unset custom property.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="propertyName"/> is null.</exception>
    public string GetPropertyValue(string propertyName)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        if (propertyName.StartsWith("--", StringComparison.Ordinal))
            return CustomProperties.TryGetValue(propertyName, out CustomValue? custom)
                ? CssComponentWriter.Write(custom.Values)
                : "";
        return CssProperties.Find(propertyName.ToLowerInvariant()) switch
        {
            { IsShorthand: false } property => CssValueWriter.Write(property, Get(property.In(Flow)), this),
            { Name: "white-space" } shorthand => CssShorthandWriter.Write(shorthand, Get, this),
            _ => "",
        };
    }
}
