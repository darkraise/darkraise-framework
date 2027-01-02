using Darkraise.Css.Values;

namespace Darkraise.Css.Cascade;

/// <summary>The element-independent inputs of computed values.</summary>
internal sealed record StyleEnvironment(
    CssMedia Media,
    double RootFontSize,
    double ExRatio,
    double ChRatio,
    double NormalLineRatio,
    double RootLineHeight,
    Selectors.ISelectorMeter? Meter,
    ContainerUnits? Containers,
    // Set for each property a rule makes an element inherit that it would not by itself.
    bool[]? InheritedByRule,
    FontUnits Fonts,
    bool IsVertical = false
);

/// <summary>Turns cascaded values into computed values (CSS Cascade 5 §4.4): inheritance, relative units, keywords.</summary>
internal static class StyleComputer
{
    internal const double MediumFontSize = 16;

    // xx-small … xxx-large for a medium of 16 px, and for the generic monospace family's medium of 13 px (Chrome's
    // fixed font size); xxx-large is three times medium.
    private static readonly double[] KeywordSizes = [9, 10, 13, 16, 18, 24, 32, 48];
    private static readonly double[] MonospaceKeywordSizes = [9, 10, 12, 13, 16, 20, 26, 39];
    private static readonly string[] SizeKeywords =
    [
        "xx-small",
        "x-small",
        "small",
        "medium",
        "large",
        "x-large",
        "xx-large",
        "xxx-large",
    ];

    private static readonly CssProperty FontFamily = CssProperties.Find("font-family")!;
    private static readonly CssProperty FontSizeProperty = CssProperties.Find("font-size")!;
    private static readonly CssProperty FontWeight = CssProperties.Find("font-weight")!;
    private static readonly CssProperty FontStyle = CssProperties.Find("font-style")!;
    private static readonly CssProperty FontStretch = CssProperties.Find("font-stretch")!;
    private static readonly CssProperty LineHeight = CssProperties.Find("line-height")!;
    private static readonly CssProperty ColorProperty = CssProperties.Find("color")!;
    private static readonly CssProperty ColorScheme = CssProperties.Find("color-scheme")!;
    private static readonly CssProperty Display = CssProperties.Find("display")!;
    private static readonly CssProperty Position = CssProperties.Find("position")!;
    private static readonly CssProperty Float = CssProperties.Find("float")!;
    private static readonly CssProperty ListStylePosition = CssProperties.Find("list-style-position")!;
    private static readonly CssProperty Opacity = CssProperties.Find("opacity")!;
    private static readonly CssProperty[] Margins =
    [
        .. new[] { "top", "right", "bottom", "left" }.Select(side => CssProperties.Find($"margin-{side}")!),
    ];
    private static readonly CssProperty TextAlign = CssProperties.Find("text-align")!;
    private static readonly CssProperty OutlineWidth = CssProperties.Find("outline-width")!;
    private static readonly CssProperty ColumnRuleWidth = CssProperties.Find("column-rule-width")!;
    private static readonly CssProperty OutlineOffset = CssProperties.Find("outline-offset")!;

    private static readonly (CssProperty Width, CssProperty Style)[] Borders =
    [
        .. new[] { "top", "right", "bottom", "left" }.Select(side =>
            (CssProperties.Find($"border-{side}-width")!, CssProperties.Find($"border-{side}-style")!)
        ),
    ];

    // What places and sizes an svg's shape where a rule or the style attribute sets it, in place of the shape's attributes.
    internal static readonly CssProperty[] SvgPlacing =
    [
        .. "x y width height cx cy r rx ry transform transform-origin translate rotate scale"
            .Split(' ')
            .Select(name => CssProperties.Find(name)!),
    ];

    private static readonly CssProperty OverflowX = CssProperties.Find("overflow-x")!;
    private static readonly CssProperty OverflowY = CssProperties.Find("overflow-y")!;
    private static readonly CssProperty Appearance = CssProperties.Find("appearance")!;

    // What a checkbox or radio button the user agent draws takes from no rule.
    private static readonly CssProperty[] CheckEdges =
    [
        .. new[] { "top", "right", "bottom", "left" }.SelectMany(side =>
            new[]
            {
                CssProperties.Find($"padding-{side}")!,
                CssProperties.Find($"border-{side}-width")!,
                CssProperties.Find($"border-{side}-style")!,
                CssProperties.Find($"border-{side}-color")!,
            }
        ),
        .. new[] { "top-left", "top-right", "bottom-right", "bottom-left" }.Select(corner =>
            CssProperties.Find($"border-{corner}-radius")!
        ),
    ];

    // What ends a form control's own frame where the page sets it, as in Chrome, whose list lacks background-repeat.
    private static readonly CssProperty[] ControlFrame =
    [
        .. new[] { "top", "right", "bottom", "left" }.SelectMany(side =>
            new[]
            {
                CssProperties.Find($"border-{side}-width")!,
                CssProperties.Find($"border-{side}-style")!,
                CssProperties.Find($"border-{side}-color")!,
            }
        ),
        .. new[] { "top-left", "top-right", "bottom-right", "bottom-left" }.Select(corner =>
            CssProperties.Find($"border-{corner}-radius")!
        ),
        .. new[] { "color", "image", "position-x", "position-y", "size", "origin", "attachment", "clip" }.Select(part =>
            CssProperties.Find($"background-{part}")!
        ),
    ];

    private static readonly CssValue[] InitialValues = [.. CssProperties.Longhands.Select(p => p.Initial)];
    private static readonly CssKeyword InheritKeyword = CssKeyword.Of("inherit");
    private static readonly CssKeyword UnsetKeyword = CssKeyword.Of("unset");

    // The widths of lines, and the properties whose keywords stand as they are, by their ids.
    private static readonly bool[] IsLineWidth =
    [
        .. CssProperties.Longhands.Select(p =>
            p == OutlineWidth || p == ColumnRuleWidth || Array.Exists(Borders, b => b.Width == p)
        ),
    ];
    private static readonly bool[] KeepsKeywords =
    [
        .. CssProperties.Longhands.Select(p => p != FontWeight && p != LineHeight && !IsLineWidth[p.Id]),
    ];

    // CSS Pseudo-Elements 4 §2.2, as Chrome has it: the others keep what the letter would have without a rule.
    private static readonly bool[] AppliesToFirstLetter =
    [
        .. CssProperties.Longhands.Select(p =>
            p.Name.StartsWith("background-", StringComparison.Ordinal)
            || p.Name.StartsWith("border-", StringComparison.Ordinal) && p.Name != "border-collapse"
            || p.Name.StartsWith("font-", StringComparison.Ordinal)
            || p.Name.StartsWith("margin-", StringComparison.Ordinal)
            || p.Name.StartsWith("padding-", StringComparison.Ordinal)
            || p.Name.StartsWith("text-decoration-", StringComparison.Ordinal)
            || p.Name.StartsWith("text-underline-", StringComparison.Ordinal)
            || p.Name
                is "box-shadow"
                    or "color"
                    or "float"
                    or "letter-spacing"
                    or "line-height"
                    or "opacity"
                    or "perspective-origin"
                    or "text-justify"
                    or "text-shadow"
                    or "text-transform"
                    or "transform-origin"
                    or "vertical-align"
                    or "visibility"
                    or "word-spacing"
                    or "-webkit-font-smoothing"
        ),
    ];

    internal static ComputedStyle Compute(
        CascadedValues cascaded,
        VarResolver variables,
        IReadOnlyDictionary<string, CustomValue> custom,
        ComputedStyle? parent,
        bool isRoot,
        Selectors.CssPseudoElement pseudo,
        StyleEnvironment environment,
        CssIssueLog issues
    )
    {
        CssValue?[] specified = cascaded.Specified;
        Dictionary<CascadeDeclaration, CssParsedDeclaration?>? substituted = null;
        for (int id = 0; id < specified.Length; id++)
            specified[id] =
                pseudo == Selectors.CssPseudoElement.FirstLetter && !AppliesToFirstLetter[id]
                    ? CssProperties.Longhands[id].Inherited
                        ? InheritKeyword
                        : InitialValues[id]
                    : Specified(cascaded, id, variables, ref substituted, issues);
        // A header cell (HTML §15.3.8): centred under a parent whose alignment is the initial one, else aligned as it is.
        if (specified[TextAlign.Id] is CssKeyword { Name: "-internal-center" })
            specified[TextAlign.Id] = CssKeyword.Of(
                parent is null || parent.Get(TextAlign) is CssKeyword { Name: "start" } ? "center" : "inherit"
            );

        if (specified[TextAlign.Id] is CssKeyword { Name: "match-parent" or "-webkit-match-parent" })
            specified[TextAlign.Id] = MatchParent(parent);

        var values = new CssValue[specified.Length];

        // The font family and size come first: em, ex and ch, and the monospace size, read them.
        values[FontFamily.Id] = Inherit(specified, FontFamily, parent, environment) ?? specified[FontFamily.Id]!;
        bool monospace = IsMonospace(values[FontFamily.Id]);
        (double fontSize, int keyword, double factor) = ComputeFontSize(
            specified[FontSizeProperty.Id],
            parent,
            monospace,
            environment,
            isRoot
        );
        values[FontSizeProperty.Id] = CssNumeric.Px(fontSize);

        double rootFontSize = isRoot ? fontSize : environment.RootFontSize;
        var lengths = new CssLengthContext(
            fontSize,
            rootFontSize,
            fontSize * environment.ExRatio,
            fontSize * environment.ChRatio,
            environment.Media.ViewportWidth,
            environment.Media.ViewportHeight
        )
        {
            Meter = environment.Meter,
            DevicePixelRatio = environment.Media.DevicePixelRatio,
            Zoom = environment.Media.Zoom,
            Containers = environment.Containers,
            IsVertical = environment.IsVertical,
            LineHeight = parent?.Lengths.LineHeight ?? MediumFontSize * environment.NormalLineRatio,
            RootLineHeight = isRoot ? MediumFontSize * environment.NormalLineRatio : environment.RootLineHeight,
        };
        foreach (CssProperty part in (ReadOnlySpan<CssProperty>)[FontWeight, FontStyle, FontStretch])
            values[part.Id] =
                Inherit(specified, part, parent, environment) ?? ComputeValue(part, specified[part.Id]!, parent, lengths, false);
        var font = new ElementFont(
            environment.Fonts,
            values[FontFamily.Id],
            fontSize,
            values[FontWeight.Id],
            values[FontStyle.Id],
            values[FontStretch.Id]
        );
        lengths = lengths with { Font = font.Equals(parent?.Lengths.Font) ? parent!.Lengths.Font : font };
        // An lh in the line height itself is the parent's.
        values[LineHeight.Id] =
            Inherit(specified, LineHeight, parent, environment)
            ?? ComputeValue(LineHeight, specified[LineHeight.Id]!, parent, lengths, false);
        double lineHeight = values[LineHeight.Id] switch
        {
            CssNumericLiteral { Unit: CssUnit.None } number => number.Value * fontSize,
            CssNumericLiteral length => length.Value,
            _ => fontSize * environment.NormalLineRatio,
        };
        lengths = lengths with { LineHeight = lineHeight, RootLineHeight = isRoot ? lineHeight : environment.RootLineHeight };

        values[ColorScheme.Id] = Inherit(specified, ColorScheme, parent, environment) ?? specified[ColorScheme.Id]!;
        bool dark = UsesDark(values[ColorScheme.Id], environment.Media);
        CssColor parentColor = parent?.Color ?? CssColor.Black;
        CssValue colorValue = Inherit(specified, ColorProperty, parent, environment) ?? specified[ColorProperty.Id]!;
        environment.Meter?.Step((colorValue as CssColorValue)?.Size ?? 0);
        CssColor color = colorValue is CssColorValue c ? c.Resolve(parentColor, dark) : parentColor;
        values[ColorProperty.Id] = new CssAbsoluteColor(color);

        for (int id = 0; id < values.Length; id++)
        {
            if (values[id] is not null)
                continue;
            CssProperty property = CssProperties.Longhands[id];
            values[id] =
                Inherit(specified, property, parent, environment)
                ?? ComputeValue(property, specified[id]!, parent, lengths, dark);
        }

        StyleFlow flow = cascaded.Flow;
        bool keptHorizontal =
            !flow.IsVertical && FlowProperties.ModeOf(values[FlowProperties.WritingMode.Id]) != WritingMode.Horizontal;
        if (keptHorizontal)
            values[FlowProperties.WritingMode.Id] = FlowProperties.KeywordOf(WritingMode.Horizontal);

        AdjustControl(values, cascaded, lengths, dark);
        FixBorderWidths(values, environment.Media.DevicePixelRatio);
        (values[OverflowX.Id], values[OverflowY.Id]) = values[Display.Id] is CssKeyword { Name: "table" or "inline-table" }
            ? TableOverflow(values[OverflowX.Id], values[OverflowY.Id])
            : (
                BesideOverflow(values[OverflowX.Id], values[OverflowY.Id]),
                BesideOverflow(values[OverflowY.Id], values[OverflowX.Id])
            );
        bool originallyInline =
            values[Display.Id] is CssKeyword { Name: var original } && original.StartsWith("inline", StringComparison.Ordinal);
        bool isPositioned = values[Position.Id] is CssKeyword { Name: "absolute" or "fixed" };
        if (isPositioned)
            values[Float.Id] = Float.Initial;
        bool isTakenOut = isPositioned || values[Float.Id] is not CssKeyword { Name: "none" };
        values[Display.Id] = Blockify(values[Display.Id], isTakenOut, parent, isRoot);
        // CSS Writing Modes 4 §3.2: a box in another mode than what it is in is no part of its line.
        WritingMode around = parent?.ModeAroundChildren ?? WritingMode.Horizontal;
        if (flow.Mode != around && values[Display.Id] is CssKeyword { Name: "inline" })
            values[Display.Id] = CssKeyword.Of("inline-block");
        // Chrome computes an outside marker as an inline block.
        if (pseudo == Selectors.CssPseudoElement.Marker && values[ListStylePosition.Id] is CssKeyword { Name: "outside" })
            values[Display.Id] = CssKeyword.Of("inline-block");

        bool blockifiesChildren = values[Display.Id] switch
        {
            CssKeyword { Name: "flex" or "inline-flex" or "grid" or "inline-grid" } => true,
            CssKeyword { Name: "contents" } => parent?.BlockifiesChildren == true,
            _ => false,
        };
        int declared = 0;
        for (int i = 0; i < SvgPlacing.Length; i++)
            if (cascaded.Slots[SvgPlacing[i].Id].IsSet)
                declared |= 1 << i;
        int ownMargins = 0;
        for (int side = 0; side < Margins.Length; side++)
            if (
                cascaded.Slots[Margins[side].Id].IsAuthor
                && (side % 2 == 0 || flow.IsVertical || around != WritingMode.Horizontal)
            )
                ownMargins |= 1 << side;
        return new ComputedStyle(
            values,
            custom,
            fontSize,
            keyword,
            factor,
            color,
            dark,
            lengths,
            blockifiesChildren,
            originallyInline
        )
        {
            DeclaredPlacing = declared,
            KeepsControlFrame = KeepsControlFrame(values, cascaded),
            OwnMargins = ownMargins,
            PassedCustomProperties = variables.Passed,
            KeptHorizontal = keptHorizontal,
            ModeAroundChildren = values[Display.Id] is CssKeyword { Name: "contents" } ? around : flow.Mode,
            CustomBytes = variables.TableBytes,
            ValueBytes = OwnBytes(values, cascaded, parent, out List<CssValue>? large),
            LargeValues = large ?? [],
        };
    }

    // CSS Text 3 §6.1: the parent's alignment as the parent shows it, whichever way the element itself runs. Chrome leaves the
    // root at start.
    private static CssKeyword MatchParent(ComputedStyle? parent) =>
        parent is null
            ? CssKeyword.Of("start")
            : parent.Get(TextAlign) switch
            {
                CssKeyword { Name: "start" } => CssKeyword.Of(parent.Flow.IsRightToLeft ? "right" : "left"),
                CssKeyword { Name: "end" } => CssKeyword.Of(parent.Flow.IsRightToLeft ? "left" : "right"),
                _ => CssKeyword.Of("inherit"),
            };

    // As in Chrome, a table hides what overflows if both axes do, clips it on either one, and never scrolls it.
    private static (CssValue X, CssValue Y) TableOverflow(CssValue x, CssValue y) =>
        (x, y)
            is
                (CssKeyword { Name: "hidden" }, CssKeyword { Name: "hidden" })
                or
                (CssKeyword { Name: "visible" or "clip" }, CssKeyword { Name: "visible" or "clip" })
            ? (x, y)
            : (CssKeyword.Of("visible"), CssKeyword.Of("visible"));

    // CSS Overflow 3 §3.1: an axis cannot show or merely clip what overflows while the other one can scroll.
    private static CssValue BesideOverflow(CssValue value, CssValue other) =>
        (value, other) switch
        {
            (_, CssKeyword { Name: "visible" or "clip" }) => value,
            (CssKeyword { Name: "visible" }, _) => CssKeyword.Of("auto"),
            (CssKeyword { Name: "clip" }, _) => CssKeyword.Of("hidden"),
            _ => value,
        };

    // What the values take that neither the parent, nor a sheet's rule, nor a property's initial value holds. The large
    // ones of an attribute, whose declarations other elements may share, are listed instead.
    private static long OwnBytes(CssValue[] values, CascadedValues cascaded, ComputedStyle? parent, out List<CssValue>? large)
    {
        large = null;
        long bytes = 0;
        for (int id = 0; id < values.Length; id++)
        {
            CssValue value = values[id];
            CascadeSlot slot = cascaded.Slots[id];
            bool declared = ReferenceEquals(value, slot.Value);
            if (
                ReferenceEquals(value, InitialValues[id])
                || ReferenceEquals(value, parent?.Get(CssProperties.Longhands[id]))
                || (declared && !slot.IsAttribute)
            )
                continue;
            long size = CssMemory.Of(value);
            if (declared && size > CssMemory.Shared)
                (large ??= []).Add(value);
            else
                bytes += size;
        }
        return bytes;
    }

    // The specified value: the cascaded value with var() substituted, or the defaulting keyword (CSS Cascade 5 §7).
    private static CssValue? Specified(
        CascadedValues cascaded,
        int id,
        VarResolver variables,
        ref Dictionary<CascadeDeclaration, CssParsedDeclaration?>? substituted,
        CssIssueLog issues
    )
    {
        CssValue? value = cascaded.Resolve(id, variables, ref substituted, issues);
        CssProperty property = CssProperties.Longhands[id];
        if (value is null or CssKeyword { Name: "unset" })
            return property.Inherited ? InheritKeyword : InitialValues[id];
        if (value is CssKeyword { Name: "initial" })
            return InitialValues[id];
        return value;
    }

    // A slot's value, a pending one substituted and parsed once for all its longhands; unset when that fails.
    internal static CssValue? Resolve(
        CascadeSlot slot,
        int id,
        StyleFlow flow,
        VarResolver variables,
        ref Dictionary<CascadeDeclaration, CssParsedDeclaration?>? substituted,
        CssIssueLog issues
    )
    {
        if (slot.Pending is not { } pending)
            return slot.Value;
        substituted ??= new(ReferenceEqualityComparer.Instance);
        if (!substituted.TryGetValue(pending, out CssParsedDeclaration? parsed))
        {
            variables.ClearFailure();
            IReadOnlyList<CssComponentValue>? tokens = variables.Substitute(pending.Raw);
            parsed = tokens is null ? null : CssDeclarationParser.Parse(pending.Name, tokens, pending.Location.Source);
            if (parsed is not { Status: CssDeclarationStatus.Valid })
            {
                parsed = null;
                issues.AddOnce(
                    CssIssueKind.InvalidVariable,
                    variables.FailureSubject is { } subject ? $"{pending.Name}: {subject}" : pending.Name,
                    pending.Location
                );
            }
            substituted[pending] = parsed;
        }
        if (parsed is null)
            return UnsetKeyword;
        if (id < parsed.Values.Count && parsed.Values[id].Property.Id == id)
            return parsed.Values[id].Value;
        foreach (CssPropertyValue value in parsed.Values)
            if (value.Property.In(flow).Id == id)
                return value.Value;
        return UnsetKeyword;
    }

    // The parent's computed value for an inherit keyword, else null; at the root inherit is the initial value, which
    // is then computed like any specified value.
    private static CssValue? Inherit(
        CssValue?[] specified,
        CssProperty property,
        ComputedStyle? parent,
        StyleEnvironment environment
    )
    {
        if (specified[property.Id] is not CssKeyword { Name: "inherit" })
            return null;
        if (!property.Inherited && environment.InheritedByRule is { } inherited)
            inherited[property.Id] = true;
        if (parent is not null)
            return parent.Get(property);
        specified[property.Id] = InitialValues[property.Id];
        return null;
    }

    private static bool IsMonospace(CssValue family) =>
        family is CssKeyword { Name: "monospace" } || family is CssValueList { Items: [CssKeyword { Name: "monospace" }] };

    private static (double Size, int Keyword, double Factor) ComputeFontSize(
        CssValue? specified,
        ComputedStyle? parent,
        bool monospace,
        StyleEnvironment environment,
        bool isRoot
    )
    {
        double[] table = monospace ? MonospaceKeywordSizes : KeywordSizes;
        // The root's parent is the initial value, medium.
        int parentKeyword = parent?.FontSizeKeyword ?? 3;
        double parentFactor = parent?.FontSizeFactor ?? 1;
        double parentSize = parent?.FontSize ?? MediumFontSize;
        bool parentFromKeyword = parentKeyword >= 0;

        (double, int, double) FromKeyword(int keyword, double factor) => (table[keyword] * factor, keyword, factor);
        (double, int, double) Relative(double ratio) =>
            parentFromKeyword ? FromKeyword(parentKeyword, parentFactor * ratio) : (parentSize * ratio, -1, 1);

        switch (specified)
        {
            case null:
            case CssKeyword { Name: "inherit" }:
                return Relative(1);
            case CssKeyword { Name: "larger" }:
                return Relative(1.2);
            case CssKeyword { Name: "smaller" }:
                return Relative(1 / 1.2);
            case CssKeyword keyword when Array.IndexOf(SizeKeywords, keyword.Name) is >= 0 and var index:
                return FromKeyword(index, 1);
            case CssNumericLiteral { Unit: CssUnit.Em } em:
                return Relative(em.Value);
            case CssNumericLiteral { Unit: CssUnit.Percent } percent:
                return Relative(percent.Value / 100);
            case CssNumeric numeric:
                // em and % in a font size are the parent's; rem is the root's, and the root's own rem is medium.
                double root = isRoot ? MediumFontSize : environment.RootFontSize;
                var context = new CssLengthContext(
                    parentSize,
                    root,
                    parentSize * environment.ExRatio,
                    parentSize * environment.ChRatio,
                    environment.Media.ViewportWidth,
                    environment.Media.ViewportHeight
                )
                {
                    Meter = environment.Meter,
                    Containers = environment.Containers,
                    Font = parent?.Lengths.Font,
                    LineHeight = parent?.Lengths.LineHeight ?? MediumFontSize * environment.NormalLineRatio,
                    RootLineHeight = isRoot ? MediumFontSize * environment.NormalLineRatio : environment.RootLineHeight,
                    IsVertical = environment.IsVertical,
                };
                return (Math.Max(0, numeric.Resolve(context, parentSize)), -1, 1);
            default:
                return Relative(1);
        }
    }

    private static bool UsesDark(CssValue scheme, CssMedia media)
    {
        if (scheme is not CssValueList list)
            return scheme is CssKeyword { Name: "dark" };
        bool light = false;
        bool dark = false;
        foreach (CssValue item in list.Items)
        {
            light |= item is CssKeyword { Name: "light" };
            dark |= item is CssKeyword { Name: "dark" };
        }
        return dark && (!light || media.ColorScheme == CssColorScheme.Dark);
    }

    private static CssValue ComputeValue(
        CssProperty property,
        CssValue specified,
        ComputedStyle? parent,
        in CssLengthContext lengths,
        bool dark
    )
    {
        if (specified is CssKeyword && KeepsKeywords[property.Id])
            return specified;
        if (property == FontWeight)
            return CssNumeric.Number(Weight(specified, parent?.Get(FontWeight)));
        if (property == LineHeight)
        {
            return specified switch
            {
                CssNumericLiteral { Kind: CssNumericKind.Number } number => number,
                CssNumeric { Kind: CssNumericKind.Number } number => CssNumeric.Number(number.Resolve(lengths, 0)),
                // Chrome takes the whole part of a percentage here, and of no other one.
                CssNumericLiteral { Unit: CssUnit.Percent } percent => CssNumeric.Px(
                    Math.Truncate(percent.Value) * lengths.FontSize / 100
                ),
                CssNumeric numeric => CssNumeric.Px(numeric.Resolve(lengths, lengths.FontSize)),
                _ => specified,
            };
        }
        if (property == Opacity && specified is CssNumeric opacity)
            return CssNumeric.Number(
                Math.Clamp(opacity.HasPercent ? opacity.Resolve(lengths, 1) : opacity.Resolve(lengths, 0), 0, 1)
            );
        if (IsLineWidth[property.Id])
            return CssNumeric.Px(LineWidth(specified, lengths));
        return Absolutize(specified, lengths, dark);
    }

    private static double Weight(CssValue specified, CssValue? parentWeight)
    {
        double parent = parentWeight is CssNumericLiteral literal ? literal.Value : 400;
        return specified switch
        {
            CssKeyword { Name: "normal" } => 400,
            CssKeyword { Name: "bold" } => 700,
            CssKeyword { Name: "bolder" } => parent < 350 ? 400
            : parent < 550 ? 700
            : parent < 900 ? 900
            : parent,
            CssKeyword { Name: "lighter" } => parent < 100 ? parent
            : parent < 550 ? 100
            : parent < 750 ? 400
            : 700,
            CssNumeric number => Math.Clamp(number.Resolve(default, 0), 1, 1000),
            _ => 400,
        };
    }

    private static double LineWidth(CssValue specified, in CssLengthContext lengths) =>
        specified switch
        {
            CssKeyword { Name: "thin" } => 1,
            CssKeyword { Name: "medium" } => 3,
            CssKeyword { Name: "thick" } => 5,
            CssNumeric numeric => Math.Max(0, numeric.Resolve(lengths, 0)),
            _ => 3,
        };

    // What a page's rules do not change on a form control, one whose user agent rules give it an appearance, while it
    // keeps one (Chrome's LayoutTheme): it is a block or an inline block, a checkbox or radio button has no padding or
    // border, and a drop-down select keeps the normal line height, as a button input does while it has the user agent's frame.
    private static void AdjustControl(CssValue[] values, CascadedValues cascaded, in CssLengthContext lengths, bool dark)
    {
        string used = (values[Appearance.Id] as CssKeyword)?.Name ?? "none";
        if (used.StartsWith("-internal-", StringComparison.Ordinal))
            values[Appearance.Id] = CssKeyword.Of("auto");
        if (used == "none" || cascaded.UserAgentAppearance is not CssKeyword { Name: not "none" } control)
            return;
        if (values[Display.Id] is CssKeyword { Name: var display })
            values[Display.Id] = display switch
            {
                "list-item" or "table" => CssKeyword.Of("block"),
                "inline" or "inline-table" => CssKeyword.Of("inline-block"),
                _ when display.StartsWith("table-", StringComparison.Ordinal) => CssKeyword.Of("inline-block"),
                _ => values[Display.Id],
            };
        if (control.Name == "-internal-line" || control.Name == "-internal-button" && KeepsControlFrame(values, cascaded))
            values[LineHeight.Id] = InitialValues[LineHeight.Id];
        if (control.Name == "-internal-check")
            foreach (CssProperty property in CheckEdges)
                values[property.Id] = Absolutize(InitialValues[property.Id], lengths, dark);
    }

    private static bool KeepsControlFrame(CssValue[] values, CascadedValues cascaded) =>
        cascaded.UserAgentAppearance is CssKeyword { Name: not "none" }
        && values[Appearance.Id] is not CssKeyword { Name: "none" }
        && Array.TrueForAll(ControlFrame, property => !cascaded.IsAuthorSet(property.Id));

    // A border whose style draws nothing has no width; a width, and an outline's distance on either side of the edge, is
    // rounded down to whole device pixels, less than a pixel rounding up to one (CSS Values 4 §6.1.3, as Chrome computes it).
    private static void FixBorderWidths(CssValue[] values, double devicePixelRatio)
    {
        foreach ((CssProperty width, CssProperty style) in Borders)
            values[width.Id] = Snap(
                values[width.Id],
                values[style.Id] is CssKeyword { Name: "none" or "hidden" },
                devicePixelRatio
            );
        // Chrome keeps an outline's width when its style is none.
        values[OutlineWidth.Id] = Snap(values[OutlineWidth.Id], none: false, devicePixelRatio);
        values[OutlineOffset.Id] = Snap(values[OutlineOffset.Id], none: false, devicePixelRatio);
    }

    private static CssNumericLiteral Snap(CssValue length, bool none, double devicePixelRatio)
    {
        double value = length is CssNumericLiteral literal ? literal.Value : 0;
        if (none || value == 0)
            return CssNumeric.Zero;
        // The decimals drop what multiplying leaves below a whole number: 20 px at 1.15 are 22.999999999999996.
        double pixels = Math.Max(1, Math.Floor(Math.Round(Math.Abs(value) * devicePixelRatio, 6)));
        return CssNumeric.Px(Math.CopySign(pixels, value) / devicePixelRatio);
    }

    // CSS Display §2.7: the root, absolutely positioned boxes, floats and flex and grid items are block-level; a child of a
    // display: contents element is an item of the box its parent's children join.
    private static CssValue Blockify(CssValue display, bool isTakenOut, ComputedStyle? parent, bool isRoot)
    {
        if (display is not CssKeyword { Name: var name } || name == "none")
            return display;
        bool blockify = isRoot || isTakenOut || parent?.BlockifiesChildren == true;
        if (!blockify || (name == "contents" && !isRoot))
            return display;
        string block = name switch
        {
            "inline"
            or "inline-block"
            or "contents"
            or "table-row-group"
            or "table-header-group"
            or "table-footer-group"
            or "table-row"
            or "table-cell"
            or "table-column-group"
            or "table-column"
            or "table-caption"
            or "ruby-text" => "block",
            "ruby" => "block ruby",
            "inline-flex" => "flex",
            "inline-grid" => "grid",
            "inline-table" => "table",
            _ => name,
        };
        return block == name ? display : CssKeyword.Of(block);
    }

    /// <summary>A specified value with its relative lengths in px and its colours resolved where they can be.</summary>
    internal static CssValue Absolutize(CssValue value, CssLengthContext lengths, bool dark)
    {
        switch (value)
        {
            case CssNumeric numeric:
                return Absolutize(numeric, lengths);
            case CssColorValue color:
                lengths.Meter?.Step(color.Size);
                return ComputeColor(color, dark);
            case CssValueList list:
            {
                lengths.Meter?.Step(list.Items.Count);
                CssValue[]? items = null;
                for (int i = 0; i < list.Items.Count; i++)
                {
                    CssValue item = Absolutize(list.Items[i], lengths, dark);
                    if (!ReferenceEquals(item, list.Items[i]))
                        (items ??= [.. list.Items])[i] = item;
                }
                return items is null ? list : new CssValueList(items, list.Separator);
            }
            case CssFunctionValue function:
            {
                CssValue[]? arguments = null;
                for (int i = 0; i < function.Arguments.Count; i++)
                {
                    CssValue argument = Absolutize(function.Arguments[i], lengths, dark);
                    if (!ReferenceEquals(argument, function.Arguments[i]))
                        (arguments ??= [.. function.Arguments])[i] = argument;
                }
                return arguments is null ? function : new CssFunctionValue(function.Name, arguments);
            }
            case CssShadow shadow:
                lengths.Meter?.Step(shadow.Color.Size);
                return new CssShadow(
                    Absolutize(shadow.OffsetX, lengths),
                    Absolutize(shadow.OffsetY, lengths),
                    Absolutize(shadow.Blur, lengths),
                    Absolutize(shadow.Spread, lengths),
                    ComputeColor(shadow.Color, dark),
                    shadow.Inset
                );
            case CssGradient gradient:
                lengths.Containers?.Read(gradient, lengths);
                return gradient;
            case CssImageSet set:
                lengths.Meter?.Step(set.Options.Count);
                return Absolutize(set.Choose(lengths.DevicePixelRatio), lengths, dark);
            case CssPosition position:
                return new CssPosition(Absolutize(position.X, lengths), Absolutize(position.Y, lengths));
            default:
                return value;
        }
    }

    internal static CssNumeric Absolutize(CssNumeric numeric, CssLengthContext lengths)
    {
        switch (numeric)
        {
            case CssNumericLiteral literal:
                if (literal.Unit is CssUnit.None or CssUnit.Percent or CssUnit.Px or CssUnit.Fr or CssUnit.Deg or CssUnit.S)
                    return literal;
                return literal.Kind switch
                {
                    CssNumericKind.Length => CssNumeric.Px(literal.Resolve(lengths, 0)),
                    _ => Canonical(literal),
                };
            case { HasPercent: false, Kind: CssNumericKind.Length }:
                return CssNumeric.Px(numeric.Resolve(lengths, 0));
            case { HasPercent: false, Kind: CssNumericKind.Number }:
                return CssNumeric.Number(numeric.Resolve(lengths, 0));
            case CssNumericSum sum:
                lengths.Meter?.Step(sum.Terms.Count);
                return new CssNumericSum(Absolutize(sum.Terms, lengths), sum.Kind);
            case CssNumericProduct product:
                return new CssNumericProduct(Absolutize(product.Term, lengths), product.Factor);
            case CssNumericMinMax minMax:
                lengths.Meter?.Step(minMax.Arguments.Count);
                return new CssNumericMinMax(minMax.IsMax, Absolutize(minMax.Arguments, lengths), minMax.Kind);
            case CssNumericClamp clamp:
                return new CssNumericClamp(
                    Absolutize(clamp.Minimum, lengths),
                    Absolutize(clamp.Value, lengths),
                    Absolutize(clamp.Maximum, lengths),
                    clamp.Kind
                );
            case CssNumericFunction function:
                lengths.Meter?.Step(function.Arguments.Count);
                return new CssNumericFunction(function.Function, Absolutize(function.Arguments, lengths), function.Kind);
            default:
                return numeric;
        }
    }

    private static CssNumeric[] Absolutize(IReadOnlyList<CssNumeric> values, CssLengthContext lengths)
    {
        var absolute = new CssNumeric[values.Count];
        for (int i = 0; i < absolute.Length; i++)
            absolute[i] = Absolutize(values[i], lengths);
        return absolute;
    }

    private static CssNumericLiteral Canonical(CssNumericLiteral literal)
    {
        (double value, CssUnit unit) = CssUnits.Canonical(literal.Value, literal.Unit);
        return new CssNumericLiteral(value, unit);
    }

    // A colour that needs no currentColor resolves now (a system colour by the element's scheme); one that does keeps
    // it, so an inherited value takes the inheriting element's colour (CSS Color 4 §6.4).
    private static CssColorValue ComputeColor(CssColorValue color, bool dark) =>
        color switch
        {
            CssAbsoluteColor => color,
            CssCurrentColor => color,
            CssColorMix mix when NeedsCurrentColor(mix) => color,
            CssLightDark scheme => ComputeColor(scheme.Of(dark), dark),
            _ => new CssAbsoluteColor(color.Resolve(CssColor.Black, dark)),
        };

    private static bool NeedsCurrentColor(CssColorValue color) =>
        color switch
        {
            CssCurrentColor => true,
            CssColorMix mix => NeedsCurrentColor(mix.First) || NeedsCurrentColor(mix.Second),
            CssLightDark scheme => NeedsCurrentColor(scheme.Light) || NeedsCurrentColor(scheme.Dark),
            _ => false,
        };
}
