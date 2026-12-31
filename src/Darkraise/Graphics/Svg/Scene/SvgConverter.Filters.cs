// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/filter.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    // The filters that are the same for every element that names them.
    private readonly Shared<SvgFilter> _filters = new();

    // What a filter made by a function takes in memory, in numbers of eight bytes.
    private const int FunctionSize = 80;

    // The filters of an element; null when it names some and none can be used, which hides it.
    private List<SvgFilter>? GetFilters(SvgNode node, string value, State state, RectD? box)
    {
        var filters = new List<SvgFilter>();
        bool isBroken = false;
        _work.ChargeReading(value);
        var reader = new SvgReader(value);
        while (!reader.IsDone())
        {
            reader.SkipSpaces();
            if (reader.StartsWith("url("))
            {
                // One mistake and the whole list counts as none.
                if (!reader.TryReadUrl(out ReadOnlySpan<char> id))
                    return [];
                if (!_tree.TryFind(id.ToString(), out SvgNode? link))
                    isBroken = true;
                else if (_open.Contains(link))
                    continue;
                else if (GetFilter(link, state, box) is { } filter)
                    Add(filter, 1);
                else
                    isBroken = true;
                continue;
            }

            string name = reader.TakeName().ToString();
            if (!reader.TryTakeAfterSpaces('(') || ReadFunction(ref reader, name, node, state) is not { } step)
                return [];
            if (!reader.TryTakeAfterSpaces(')'))
                return [];
            if (box is not { } bounds)
                continue;
            // A function has no region: this one is wide enough for what it is used for.
            double margin = step is SvgFilterBlur or SvgFilterShadow ? 0.5 : 0.1;
            RectD region = WithinUnit(new RectD(-margin, -margin, 1 + (2 * margin), 1 + (2 * margin)), bounds);
            if (Grow(region, step) is { } wide)
                Add(new SvgFilter(wide, [step with { Region = wide }]), FunctionSize);
        }

        return filters.Count == 0 && isBroken ? null : filters;

        void Add(SvgFilter filter, int size)
        {
            _work.AddNumbers(size);
            filters.Add(filter);
        }
    }

    // The region with the room that a blur and a shadow need.
    private static RectD? Grow(RectD region, SvgFilterStep step)
    {
        (double left, double top, double right, double bottom) = step switch
        {
            SvgFilterBlur blur => (3 * blur.DeviationX, 3 * blur.DeviationY, 3 * blur.DeviationX, 3 * blur.DeviationY),
            SvgFilterShadow shadow => (
                (3 * shadow.DeviationX) - shadow.X,
                (3 * shadow.DeviationY) - shadow.Y,
                (3 * shadow.DeviationX) + shadow.X,
                (3 * shadow.DeviationY) + shadow.Y
            ),
            _ => (0, 0, 0, 0),
        };
        (left, top) = (Math.Max(left, 0), Math.Max(top, 0));
        var wide = new RectD(
            region.X - left,
            region.Y - top,
            region.Width + left + Math.Max(right, 0),
            region.Height + top + Math.Max(bottom, 0)
        );
        return double.IsFinite(wide.X + wide.Y + wide.Width + wide.Height) ? wide : null;
    }

    private SvgFilter? GetFilter(SvgNode node, State state, RectD? box)
    {
        if (node.Name != "filter")
            return null;
        bool isRelative = IsBoxRelative(Owner(node, "filterUnits").Get("filterUnits"), true),
            isStepRelative = IsBoxRelative(Owner(node, "primitiveUnits").Get("primitiveUnits"), false),
            isShared = !isRelative && !isStepRelative;
        if (isShared && _filters.TryGet(node, state, out SvgFilter? known))
            return known;
        _work.Charge(node.Length);
        state = state.ForShared();
        SvgLength corner = SvgLength.Percent(-10),
            size = SvgLength.Percent(120);
        var region = new RectD(Number("x", corner), Number("y", corner), Number("width", size), Number("height", size));
        if (!region.HasArea() || (box is null && !isShared))
            return null;
        if (isRelative)
            region = WithinUnit(region, box!.Value);
        SvgNode? holder = null;
        foreach (SvgNode link in Links(node))
        {
            if (link.Name != "filter")
                return null;
            if (link.Children.Count > 0)
            {
                holder = link;
                break;
            }
        }

        if (holder is null)
            return null;
        Enter();
        _open.Add(node);
        List<SvgFilterStep> steps = GetSteps(holder, region, isStepRelative ? box : null, state);
        _open.Remove(node);
        _depth--;
        if (steps.Count == 0)
            return null;
        var filter = new SvgFilter(region, steps);
        if (isShared)
            _filters.Add(node, state, filter);
        return filter;

        double Number(string attribute, SvgLength otherwise) =>
            GetLength(Owner(node, attribute), attribute, isRelative, state, otherwise);
    }

    // Reads the arguments of a filter function.
    private static SvgFilterStep? ReadFunction(ref SvgReader reader, string name, SvgNode node, State state)
    {
        reader.SkipSpaces();
        bool isEmpty = reader.Current == ')';
        switch (name)
        {
            case "blur":
                SvgLength deviation = default;
                if (!isEmpty && !TryReadPlainLength(ref reader, false, out deviation))
                    return null;
                double radius = ToUser(deviation, node, "dx", state);
                return new SvgFilterBlur(SvgFilter.Source, radius, radius);
            case "drop-shadow":
                return ReadShadow(ref reader, node, state);
            case "hue-rotate":
                double angle = 0;
                return isEmpty || reader.TryReadAngle(out angle, needsUnit: true) ? Matrix(HueRotation(angle)) : null;
        }

        double amount = 1;
        if (!isEmpty && (!reader.TryReadShare(out amount) || amount < 0))
            return null;
        float all = (float)amount,
            share = (float)Math.Min(amount, 1),
            rest = 1 - share;
        return name switch
        {
            "brightness" => Transfer(Linear(all, 0)),
            "contrast" => Transfer(Linear(all, 0.5f - (0.5f * all))),
            "invert" => Transfer(Table([share, 1 - share])),
            "opacity" => new SvgFilterTransfer(SvgFilter.Source, [null, null, null, MakeTable(Table([0, share]))]),
            "saturate" => Matrix(Saturation(all)),
            "grayscale" => Matrix([
                0.2126f + (0.7874f * rest),
                0.7152f - (0.7152f * rest),
                0.0722f - (0.0722f * rest),
                0,
                0,
                0.2126f - (0.2126f * rest),
                0.7152f + (0.2848f * rest),
                0.0722f - (0.0722f * rest),
                0,
                0,
                0.2126f - (0.2126f * rest),
                0.7152f - (0.7152f * rest),
                0.0722f + (0.9278f * rest),
                0,
                0,
                .. AlphaRow,
            ]),
            "sepia" => Matrix([
                0.393f + (0.607f * rest),
                0.769f - (0.769f * rest),
                0.189f - (0.189f * rest),
                0,
                0,
                0.349f - (0.349f * rest),
                0.686f + (0.314f * rest),
                0.168f - (0.168f * rest),
                0,
                0,
                0.272f - (0.272f * rest),
                0.534f - (0.534f * rest),
                0.131f + (0.869f * rest),
                0,
                0,
                .. AlphaRow,
            ]),
            _ => null,
        };

        static SvgFilterMatrix Matrix(float[] values) => new(SvgFilter.Source, values);

        static SvgFilterTransfer Transfer(Func<float, float> function)
        {
            byte[] table = MakeTable(function);
            return new SvgFilterTransfer(SvgFilter.Source, [table, table, table, null]);
        }
    }

    private static SvgFilterShadow? ReadShadow(ref SvgReader reader, SvgNode node, State state)
    {
        ColorRgba? color = TryReadShadowColor(ref reader, node);
        if (!TryReadPlainLength(ref reader, true, out SvgLength x) || !TryReadPlainLength(ref reader, true, out SvgLength y))
            return null;
        int start = reader.Position;
        if (!TryReadPlainLength(ref reader, false, out SvgLength deviation))
        {
            reader.Position = start;
            deviation = default;
        }

        color ??= TryReadShadowColor(ref reader, node) ?? node.Find("color")?.GetColor("color") ?? SvgColors.Black;
        double radius = ToUser(deviation, node, "dx", state);
        return new SvgFilterShadow(
            SvgFilter.Source,
            ToUser(x, node, "dx", state),
            ToUser(y, node, "dy", state),
            radius,
            radius,
            color.Value
        );
    }

    private static ColorRgba? TryReadShadowColor(ref SvgReader reader, SvgNode node)
    {
        reader.SkipSpaces();
        if (reader.TryTake("currentColor"))
            return node.Find("color")?.GetColor("color") ?? SvgColors.Black;
        int start = reader.Position;
        if (SvgColors.TryRead(ref reader, out ColorRgba color))
            return color;
        reader.Position = start;
        return null;
    }

    private static bool TryReadPlainLength(ref SvgReader reader, bool mayBeNegative, out SvgLength length)
    {
        reader.SkipSpaces();
        return reader.TryReadLength(out length) && length.Unit != SvgUnit.Percent && (mayBeNegative || length.Number >= 0);
    }
}
