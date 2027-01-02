using Darkraise.Css.Selectors;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>A container's content box in CSS pixels, as the last layout made it; null on an axis it is not contained on.</summary>
internal readonly record struct ContainerSize(double? Width, double? Height);

/// <summary>An element with a <c>container-type</c> or a <c>container-name</c>, as its descendants' rules and units ask it.</summary>
internal sealed class ContainerState
{
    private static readonly CssProperty ContainerType = CssProperties.Find("container-type")!;
    private static readonly CssProperty ContainerName = CssProperties.Find("container-name")!;

    private readonly IReadOnlyList<CssValue> _names;
    private int _unitsOf = -1;
    private ContainerUnits? _units;

    internal ContainerState(ComputedStyle style, ContainerState? outer)
    {
        Style = style;
        Outer = outer;
        string type = ((CssKeyword)style.Get(ContainerType)).Name;
        bool isVertical = style.Flow.IsVertical;
        HasWidth = type == "size" || type != "normal" && !isVertical;
        HasHeight = type == "size" || type != "normal" && isVertical;
        _names = (style.Get(ContainerName) as CssValueList)?.Items ?? [];
    }

    internal ComputedStyle Style { get; private set; }

    // Takes a new style of the element where that is the same container; false where it is another.
    internal bool Take(ComputedStyle style, ContainerState? outer)
    {
        if (
            !ReferenceEquals(outer, Outer)
            || Style.Flow.IsVertical != style.Flow.IsVertical
            || !StyleDifference.Same(Style.Get(ContainerType), style.Get(ContainerType), meter: null)
            || !StyleDifference.Same(Style.Get(ContainerName), style.Get(ContainerName), meter: null)
        )
            return false;
        Style = style;
        return true;
    }

    // The nearest one around it.
    internal ContainerState? Outer { get; }

    // The axes it is contained on, whose size it can be asked for.
    internal bool HasWidth { get; }

    internal bool HasHeight { get; }

    internal ContainerSize Size { get; set; }

    internal bool IsNamed(string name, ISelectorMeter? meter)
    {
        meter?.Step(_names.Count / 16);
        foreach (CssValue item in _names)
            if (item is CssCustomIdent { Name: var own } && own == name)
                return true;
        return false;
    }

    internal static bool IsContainer(ComputedStyle style) =>
        style.Get(ContainerType) is not CssKeyword { Name: "normal" }
        || style.Get(ContainerName) is not CssKeyword { Name: "none" };

    // What the container units of its descendants are of, made again when any container has taken another size since.
    internal ContainerUnits UnitsAt(int sizes, ContainerUnitUse use, ISelectorMeter? meter)
    {
        if (_units is not null && _unitsOf == sizes)
            return _units;
        double? width = null;
        double? height = null;
        for (ContainerState? at = this; at is not null && (width is null || height is null); at = at.Outer)
        {
            meter?.Step(1);
            if (at.HasWidth)
                width ??= at.Size.Width;
            if (at.HasHeight)
                height ??= at.Size.Height;
        }
        _unitsOf = sizes;
        return _units = new ContainerUnits(width, height, use);
    }
}

/// <summary>Whether a style of the document has read a container unit: from then on it follows the sizes of its containers.</summary>
internal sealed class ContainerUnitUse
{
    internal bool IsUsed { get; set; }
}

/// <summary>
/// The width and height that <c>cqw</c> and <c>cqh</c> are parts of; null on an axis no container around has a size on, where they
/// are those of the viewport.
/// </summary>
internal sealed class ContainerUnits(double? width, double? height, ContainerUnitUse use) : IEquatable<ContainerUnits>
{
    internal double? Width => Read(width);

    internal double? Height => Read(height);

    private double? Read(double? size)
    {
        use.IsUsed = true;
        return size;
    }

    // A gradient keeps its lengths until it is drawn: one in container units is found when its style is made.
    internal void Read(CssGradient gradient, in CssLengthContext lengths)
    {
        if (use.IsUsed)
            return;
        lengths.Meter?.Step(gradient.Stops.Count);
        gradient.Angle?.Resolve(lengths, 0);
        gradient.RadiusX?.Resolve(lengths, 0);
        gradient.RadiusY?.Resolve(lengths, 0);
        gradient.Position.X.Resolve(lengths, 0);
        gradient.Position.Y.Resolve(lengths, 0);
        foreach (CssColorStop stop in gradient.Stops)
            stop.Position?.Resolve(lengths, 0);
    }

    // Sizes nothing reads are no difference between two styles.
    private (double?, double?) Compared => use.IsUsed ? (width, height) : default;

    public bool Equals(ContainerUnits? other) => other is not null && Compared == other.Compared;

    public override bool Equals(object? obj) => obj is ContainerUnits other && Equals(other);

    // It would change with the first use.
    public override int GetHashCode() => 0;
}
