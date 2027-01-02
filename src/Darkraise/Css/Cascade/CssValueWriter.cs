using System.Globalization;
using System.Text;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>
/// A longhand's value as Chrome writes it: with a style, the computed value (colours as <c>rgb()</c>); without one,
/// the specified value, whose units, colour names and position keywords stay the author's.
/// </summary>
internal sealed class CssValueWriter
{
    private readonly StringBuilder _text = new();
    private readonly string _property;
    private readonly ComputedStyle? _style;

    private CssValueWriter(string property, ComputedStyle? style)
    {
        _property = property;
        _style = style;
    }

    internal static string Write(CssProperty property, CssValue value, ComputedStyle? style)
    {
        if (value is CssKeyword { Name: var name })
            return name switch
            {
                "row dense" => "dense",
                // legacy says something only to the children of an element that adds a side to it.
                "legacy" when style is not null => "normal",
                _ => name,
            };
        if (style is not null && value is CssNumericLiteral { Unit: CssUnit.None } number)
        {
            if (property.Name == "line-height")
                return Number(number.Value * style.FontSize) + "px";
            if (property.Name is "opacity" or "fill-opacity" or "stroke-opacity" or "stop-opacity")
                return Number(Math.Clamp(number.Value, 0, 1));
        }
        var writer = new CssValueWriter(property.In(default).Name, style);
        writer.Value(value);
        return writer._text.ToString();
    }

    // A number, length or other numeric value on its own, as it is specified.
    internal static string Specified(CssNumeric value)
    {
        var writer = new CssValueWriter("", null);
        writer.Numeric(value);
        return writer._text.ToString();
    }

    // Chrome writes at most six significant digits.
    internal static string Number(double value)
    {
        if (value == 0)
            return "0";
        string text = value.ToString("G6", CultureInfo.InvariantCulture);
        if (!text.Contains('E', StringComparison.Ordinal))
            return text;
        text = value.ToString("0.#####", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    // A math function of constants, folded: it is still written as a calc().
    internal static string Folded(CssNumericLiteral value)
    {
        string unit = Unit(value.Unit);
        if (double.IsFinite(value.Value))
            return $"calc({Number(value.Value)}{unit})";
        string number =
            double.IsNaN(value.Value) ? "NaN"
            : value.Value > 0 ? "infinity"
            : "-infinity";
        return unit.Length == 0 ? $"calc({number})" : $"calc({number} * 1{unit})";
    }

    private static string Unit(CssUnit unit) =>
        unit switch
        {
            CssUnit.None => "",
            CssUnit.Percent => "%",
            _ => unit.ToString().ToLowerInvariant(),
        };

    private void Value(CssValue value)
    {
        switch (value)
        {
            case CssNumeric numeric:
                Numeric(numeric);
                break;
            case CssColorValue color:
                Color(color);
                break;
            case CssString family when _property == "font-family" && IsIdentifier(family.Text):
                _text.Append(family.Text);
                break;
            case CssString text:
                CssSerializer.WriteString(_text, text.Text);
                break;
            case CssUrl { Set: { } set } when _style is not null:
                Set(set);
                break;
            case CssGradient { Set: { } set } when _style is not null:
                Set(set);
                break;
            case CssImageSet set:
                Set(set);
                break;
            case CssUrl url:
                CssSerializer.WriteString(_text.Append("url("), url.Address);
                _text.Append(')');
                break;
            case CssCustomIdent name:
                CssSerializer.WriteIdentifier(_text, name.Name);
                break;
            case CssLineNames names:
                _text.Append('[');
                for (int i = 0; i < names.Names.Count; i++)
                    CssSerializer.WriteIdentifier(i == 0 ? _text : _text.Append(' '), names.Names[i]);
                _text.Append(']');
                break;
            case CssShadow shadow:
                Shadow(shadow);
                break;
            case CssPosition position:
                Join([position.X, position.Y], " ");
                break;
            case CssGradient gradient:
                Gradient(gradient);
                break;
            case CssFunctionValue function:
                Function(function);
                break;
            case CssValueList { Separator: CssSeparator.Space } list:
                Join(Shortest(list.Items), " ");
                break;
            case CssValueList list:
                Join(list.Items, list.Separator == CssSeparator.Comma ? ", " : " / ");
                break;
            default:
                _text.Append(value.ToString());
                break;
        }
    }

    private void Set(CssImageSet set)
    {
        _text.Append("image-set(");
        for (int i = 0; i < set.Options.Count; i++)
        {
            CssImageSet.Option option = set.Options[i];
            Value(option.Image, i == 0 ? "" : ", ");
            _text.Append(' ').Append(_style is null ? option.Written : Number(option.Density) + "dppx");
            if (option.Type is not { } type)
                continue;
            CssSerializer.WriteString(_text.Append(" type("), type);
            _text.Append(')');
        }
        _text.Append(')');
    }

    private void Join(IReadOnlyList<CssValue> values, string separator)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0)
                _text.Append(separator);
            Value(values[i]);
        }
    }

    private string TextOf(CssValue value)
    {
        int start = _text.Length;
        Value(value);
        string text = _text.ToString(start, _text.Length - start);
        _text.Length = start;
        return text;
    }

    private bool Same(CssValue a, CssValue b) => ReferenceEquals(a, b) || TextOf(a) == TextOf(b);

    // The parts of a value that say something: the ones a reader would fill in the same way are left out.
    private IReadOnlyList<CssValue> Shortest(IReadOnlyList<CssValue> items)
    {
        switch (_property)
        {
            case "background-repeat" or "mask-repeat":
                return items switch
                {
                    [CssKeyword { Name: "repeat" }, CssKeyword { Name: "no-repeat" }] => [CssKeyword.Of("repeat-x")],
                    [CssKeyword { Name: "no-repeat" }, CssKeyword { Name: "repeat" }] => [CssKeyword.Of("repeat-y")],
                    [CssKeyword x, CssKeyword y] when x == y => [x],
                    _ => items,
                };
            case "background-size" or "mask-size":
                return items is [_, CssKeyword { Name: "auto" }] ? [items[0]] : items;
            case "border-spacing":
            case "border-top-left-radius":
            case "border-top-right-radius":
            case "border-bottom-right-radius":
            case "border-bottom-left-radius":
                return Same(items[0], items[1]) ? [items[0]] : items;
            case "border-image-slice" when items is [.., CssKeyword fill]:
                return [.. Fewest([.. items.Take(items.Count - 1)]), fill];
            case "border-image-slice" or "border-image-width" or "border-image-outset":
                return Fewest(items);
            case "scale":
                if (items is not [_, _, CssNumericLiteral { Value: 1 }])
                    return items;
                return Same(items[0], items[1]) ? [items[0]] : [items[0], items[1]];
            case "translate":
                if (!IsMissing(items[2]))
                    return items;
                return items[1] is CssNumericLiteral { Value: 0, Unit: CssUnit.Px } ? [items[0]] : [items[0], items[1]];
            case "transform-origin":
                return IsMissing(items[2]) ? [items[0], items[1]] : items;
            case "font-feature-settings":
                return items is [CssString tag, CssNumericLiteral { Value: 1 }] ? [tag] : items;
            default:
                // span 1 a
                return items is [CssKeyword { Name: "span" } span, CssNumericLiteral { Value: 1 }, CssCustomIdent name]
                    ? [span, name]
                    : items;
        }
    }

    // Of one to four sides: a value that is the same as the one it would copy says nothing.
    private IReadOnlyList<CssValue> Fewest(IReadOnlyList<CssValue> sides)
    {
        int count = sides.Count;
        while (count > 1 && Same(sides[count - 1], sides[count == 2 ? 0 : count - 3]))
            count--;
        return [.. sides.Take(count)];
    }

    // A length left out is the shared zero; a computed value leaves any zero out.
    private bool IsMissing(CssValue length) =>
        ReferenceEquals(length, CssNumeric.Zero) || (_style is not null && length is CssNumericLiteral { Value: 0 });

    private void Color(CssColorValue color)
    {
        if (_style is not null)
            _text.Append(color.Resolve(_style.Color, _style.UsesDarkScheme).ToString());
        else if (color is CssAbsoluteColor { Name: { } name })
            _text.Append(name);
        else if (color is CssColorMix mix)
            Mix(mix);
        else if (color is CssLightDark scheme)
        {
            _text.Append("light-dark(");
            Color(scheme.Light);
            _text.Append(", ");
            Color(scheme.Dark);
            _text.Append(')');
        }
        else
            _text.Append(color.ToString());
    }

    private void Mix(CssColorMix mix)
    {
        string space = mix.Space switch
        {
            CssMixSpace.Srgb => "srgb",
            CssMixSpace.SrgbLinear => "srgb-linear",
            CssMixSpace.Lab => "lab",
            CssMixSpace.XyzD65 => "xyz-d65",
            CssMixSpace.XyzD50 => "xyz-d50",
            CssMixSpace.Hsl => "hsl",
            CssMixSpace.Hwb => "hwb",
            CssMixSpace.Lch => "lch",
            CssMixSpace.Oklch => "oklch",
            _ => "oklab",
        };
        string method = mix.Hue switch
        {
            CssHueMethod.Longer => " longer hue",
            CssHueMethod.Increasing => " increasing hue",
            CssHueMethod.Decreasing => " decreasing hue",
            _ => "",
        };
        double first = (1 - mix.SecondWeight) * mix.AlphaMultiplier * 100;
        double second = mix.SecondWeight * mix.AlphaMultiplier * 100;
        _text.Append("color-mix(in ").Append(space).Append(method).Append(", ");
        Color(mix.First);
        if (mix.AlphaMultiplier != 1 || first != 50)
            _text.Append(' ').Append(Number(first)).Append('%');
        _text.Append(", ");
        Color(mix.Second);
        if (mix.AlphaMultiplier != 1)
            _text.Append(' ').Append(Number(second)).Append('%');
        _text.Append(')');
    }

    private void Shadow(CssShadow shadow)
    {
        if (_style is not null || shadow.Color is not CssCurrentColor)
        {
            Color(shadow.Color);
            _text.Append(' ');
        }
        bool spread = _style is null ? !ReferenceEquals(shadow.Spread, CssNumeric.Zero) : _property == "box-shadow";
        bool blur = _style is not null || spread || !ReferenceEquals(shadow.Blur, CssNumeric.Zero);
        Join(
            spread ? [shadow.OffsetX, shadow.OffsetY, shadow.Blur, shadow.Spread]
                : blur ? [shadow.OffsetX, shadow.OffsetY, shadow.Blur]
                : [shadow.OffsetX, shadow.OffsetY],
            " "
        );
        if (shadow.Inset)
            _text.Append(" inset");
    }

    private void Function(CssFunctionValue function)
    {
        _text.Append(FunctionName(function.Name)).Append('(');
        IReadOnlyList<CssValue> arguments = function.Arguments;
        if (_property is "filter" or "backdrop-filter" && _style is not null && function.Name is not "drop-shadow")
            FilterAmount(function.Name, arguments);
        else if (function.Name == "inset")
        {
            _text.Append(CssShorthandWriter.Sides([.. ((CssValueList)arguments[0]).Items.Select(TextOf)]));
            if (arguments.Count > 1)
                _text.Append(" round ").Append(Radii([.. ((CssValueList)arguments[1]).Items]));
        }
        else if (function.Name is "circle" or "ellipse")
        {
            var radii = (CssValueList)arguments[0];
            if (radii.Items.Any(radius => radius is not CssKeyword { Name: "closest-side" }))
                Value(radii);
            if (arguments.Count > 1)
            {
                _text.Append(_text[^1] == '(' ? "at " : " at ");
                Value(arguments[1]);
            }
        }
        else if (function.Name == "steps" && arguments is [_, CssKeyword { Name: "end" or "jump-end" }])
            Value(arguments[0]);
        else
            Join(arguments, ", ");
        _text.Append(')');
    }

    // A computed filter names the amount that was left out, and has a number for a percentage.
    private void FilterAmount(string name, IReadOnlyList<CssValue> arguments)
    {
        if (arguments is not [CssNumeric amount])
            _text.Append(
                name switch
                {
                    "blur" => "0px",
                    "hue-rotate" => "0deg",
                    _ => "1",
                }
            );
        else if (amount.IsLiteral(out double value, out CssUnit unit) && unit == CssUnit.Percent)
            _text.Append(Number(Math.Max(value, 0) / 100));
        // What a math function came to is held to what may be written plainly.
        else if (value < 0 && name != "hue-rotate")
            _text.Append(name == "blur" ? "0px" : "0");
        else
            Value(amount);
    }

    // A transform function's name as it is written; the grammars keep every name in lower case.
    private static string FunctionName(string name) =>
        name switch
        {
            "translatex" => "translateX",
            "translatey" => "translateY",
            "translatez" => "translateZ",
            "scalex" => "scaleX",
            "scaley" => "scaleY",
            "scalez" => "scaleZ",
            "rotatez" => "rotateZ",
            "skewx" => "skewX",
            "skewy" => "skewY",
            _ => name,
        };

    /// <summary>The corners' radii, each a pair, as <c>border-radius</c> writes them.</summary>
    internal static string Radii(CssProperty property, IReadOnlyList<CssValue> corners, ComputedStyle? style) =>
        new CssValueWriter(property.In(default).Name, style).Radii(corners);

    private string Radii(IReadOnlyList<CssValue> corners)
    {
        string horizontal = CssShorthandWriter.Sides([.. corners.Select(c => TextOf(((CssValueList)c).Items[0]))]);
        string vertical = CssShorthandWriter.Sides([.. corners.Select(c => TextOf(((CssValueList)c).Items[1]))]);
        return horizontal == vertical ? horizontal : $"{horizontal} / {vertical}";
    }

    private void Gradient(CssGradient gradient)
    {
        if (gradient.Repeating)
            _text.Append("repeating-");
        _text.Append(
            gradient.Kind switch
            {
                CssGradientKind.Linear => "linear-gradient(",
                CssGradientKind.Radial => "radial-gradient(",
                _ => "conic-gradient(",
            }
        );
        int start = _text.Length;
        switch (gradient.Kind)
        {
            case CssGradientKind.Linear:
                Direction(gradient);
                break;
            case CssGradientKind.Radial:
                if (gradient.RadiusX is { } radius)
                    Join(gradient.Circle ? [radius] : [radius, gradient.RadiusY!], " ");
                else
                {
                    if (gradient.Circle)
                        _text.Append("circle");
                    if (gradient.SizeKeyword != "farthest-corner")
                        _text.Append(gradient.Circle ? " " : "").Append(gradient.SizeKeyword);
                }
                break;
            default:
                if (gradient.Angle is not CssNumericLiteral { Value: 0 })
                    Value(gradient.Angle!, "from ");
                break;
        }
        if (gradient.Kind != CssGradientKind.Linear && !IsCenter(gradient.Position))
            Value(gradient.Position, _text.Length > start ? " at " : "at ");
        bool first = _text.Length == start;
        foreach (CssColorStop stop in gradient.Stops)
        {
            if (!first)
                _text.Append(", ");
            first = false;
            if (stop.Color is not null)
                Color(stop.Color);
            if (stop.Position is not null)
                Value(stop.Position, stop.Color is null ? "" : " ");
        }
        _text.Append(')');
    }

    private void Value(CssValue value, string before)
    {
        _text.Append(before);
        Value(value);
    }

    private void Direction(CssGradient gradient)
    {
        if (gradient.Angle is { } angle)
        {
            if (angle is not CssNumericLiteral { Value: 180, Unit: CssUnit.Deg } || (_style is null && angle.Written is not null))
                Value(angle);
            return;
        }
        if (gradient is { SideX: 0, SideY: 1 })
            return;
        _text.Append("to");
        if (gradient.SideX != 0)
            _text.Append(gradient.SideX < 0 ? " left" : " right");
        if (gradient.SideY != 0)
            _text.Append(gradient.SideY < 0 ? " top" : " bottom");
    }

    private static bool IsCenter(CssPosition position) =>
        position
            is {
                X: CssNumericLiteral { Value: 50, Unit: CssUnit.Percent },
                Y: CssNumericLiteral { Value: 50, Unit: CssUnit.Percent }
            };

    private void Numeric(CssNumeric value)
    {
        if (_style is null && value.Written is { } written)
            _text.Append(written);
        else if (
            value is CssNumericSum or CssNumericProduct
            || value is CssNumericFunction { Function: CssMathFunction.Product or CssMathFunction.Quotient }
        )
        {
            _text.Append("calc(");
            Term(value);
            _text.Append(')');
        }
        else
            Term(value);
    }

    // Inside a math function, where a nested sum needs no calc() of its own.
    private void Term(CssNumeric value)
    {
        switch (value)
        {
            case CssNumericLiteral literal:
                _text.Append(Number(literal.Value)).Append(Unit(literal.Unit));
                break;
            case CssNumericSum sum:
                Sum(sum);
                break;
            case CssNumericProduct product:
                Product(product.Term, product.Factor);
                break;
            case CssNumericMinMax minMax:
                Arguments(minMax.IsMax ? "max(" : "min(", minMax.Arguments);
                break;
            case CssNumericClamp clamp:
                Arguments("clamp(", [clamp.Minimum, clamp.Value, clamp.Maximum]);
                break;
            case CssNumericFunction function:
                Arguments(function.Opening, function.Arguments, function.Separator);
                break;
        }
    }

    private void Arguments(string open, IReadOnlyList<CssNumeric> arguments, string separator = ", ")
    {
        _text.Append(open);
        for (int i = 0; i < arguments.Count; i++)
        {
            if (i > 0)
                _text.Append(separator);
            Term(arguments[i]);
        }
        _text.Append(')');
    }

    private void Product(CssNumeric term, double factor)
    {
        if (factor != 1)
            _text.Append(Number(factor)).Append(" * ");
        bool nested = factor != 1 && term is CssNumericSum;
        if (nested)
            _text.Append('(');
        Term(term);
        if (nested)
            _text.Append(')');
    }

    // CSS Values 4 §10.13: the percentage, the lengths by unit, then the rest, each like unit once.
    private void Sum(CssNumericSum sum)
    {
        var units = new SortedDictionary<string, double>(StringComparer.Ordinal);
        var others = new List<CssNumeric>();
        foreach (CssNumeric term in sum.Terms)
            if (term is CssNumericLiteral literal)
                units[Unit(literal.Unit)] = units.GetValueOrDefault(Unit(literal.Unit)) + literal.Value;
            else
                others.Add(term);
        bool first = true;
        foreach ((string unit, double value) in units)
        {
            if (!first)
                _text.Append(value < 0 ? " - " : " + ");
            _text.Append(Number(first ? value : Math.Abs(value))).Append(unit);
            first = false;
        }
        foreach (CssNumeric term in others)
        {
            CssNumeric inner = term is CssNumericProduct product ? product.Term : term;
            double factor = (term as CssNumericProduct)?.Factor ?? 1;
            if (!first)
                _text.Append(factor < 0 ? " - " : " + ");
            double shown = first ? factor : Math.Abs(factor);
            first = false;
            if (shown != 1)
                _text.Append('(');
            Product(inner, shown);
            if (shown != 1)
                _text.Append(')');
        }
    }

    // Chrome writes a font family name that is one identifier unquoted.
    private static bool IsIdentifier(string name)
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
}
