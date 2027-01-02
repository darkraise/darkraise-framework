using Darkraise.Css.Cascade;
using G = Darkraise.Css.Values.CssPropertyGrammars;
using S = Darkraise.Css.Values.CssShorthands;

namespace Darkraise.Css.Values;

/// <summary>
/// A property of D3's subset. A longhand has an id (dense, for computed-style arrays), its inheritance, its initial
/// value and its grammar; a shorthand names the longhands it sets. A logical longhand has no id of its own: the element's
/// flow says which physical one it sets.
/// </summary>
internal sealed class CssProperty
{
    private readonly string? _initialText;
    private readonly CssProperty[]? _byFlow;
    private CssValue? _initial;

    internal CssProperty(string name, int id, bool inherited, string initial, Func<CssValueReader, CssValue?> grammar)
    {
        Name = name;
        Id = id;
        Inherited = inherited;
        _initialText = initial;
        Grammar = grammar;
        Longhands = [this];
    }

    // A logical longhand; byFlow is the physical one in each StyleFlow, by its Index.
    internal CssProperty(string name, CssProperty[] byFlow)
    {
        Name = name;
        Id = -1;
        _byFlow = byFlow;
        Grammar = byFlow[0].Grammar;
        Group = byFlow[0].Group;
        Longhands = [this];
    }

    internal CssProperty(string name, IReadOnlyList<CssProperty> longhands, Func<CssValueReader, CssValue?[]?> expand)
    {
        Name = name;
        Id = -1;
        Longhands = longhands;
        Expand = expand;
    }

    internal string Name { get; }

    internal int Id { get; }

    internal bool Inherited { get; }

    internal bool IsLogical => _byFlow is not null;

    // The logical property group (CSS Logical 1 §1): the physical longhands and the logical ones that set each other's
    // sides have the same one. Null for a property that has only one form.
    internal string? Group { get; set; }

    // The longhand whose value this one is in an element of the flow; itself unless it is logical.
    internal CssProperty In(StyleFlow flow) => _byFlow is null ? this : _byFlow[flow.Index];

    // What a change of the property's computed value asks of a page that is laid out: a layout, unless the property is known
    // to be read after it alone.
    internal StyleImpact Impact { get; init; } = StyleImpact.Layout;

    internal Func<CssValueReader, CssValue?>? Grammar { get; }

    internal Func<CssValueReader, CssValue?[]?>? Expand { get; }

    internal IReadOnlyList<CssProperty> Longhands { get; }

    internal bool IsShorthand => Expand is not null;

    /// <summary>The initial value, read by the property's own grammar.</summary>
    internal CssValue Initial =>
        _initial ??=
            _byFlow?[0].Initial
            ?? CssDeclarationParser.ParseLonghand(this, CssDeclarationParser.Components(_initialText!))
            ?? throw new InvalidOperationException($"the initial value of {Name} does not parse");

    public override string ToString() => Name;
}

/// <summary>
/// The properties of D3's subset and the blind pages' additions. Logical longhands stand beside <see cref="Longhands"/>, not
/// in it: the cascade writes them into the physical one of the element's flow, so a later declaration of either wins.
/// </summary>
internal static class CssProperties
{
    private static readonly Dictionary<string, CssProperty> ByName = new(StringComparer.Ordinal);
    private static readonly List<CssProperty> LonghandList = [];

    /// <summary>
    /// Properties that are read and have no effect (D4's <c>Ignored</c>): any value is accepted.
    /// </summary>
    internal static readonly IReadOnlySet<string> Ignored = new HashSet<string>(StringComparer.Ordinal)
    {
        "-webkit-font-smoothing",
        "-moz-osx-font-smoothing",
        "-ms-interpolation-mode",
        "-webkit-user-drag",
        "touch-action",
        "font-kerning",
        "text-rendering",
        "text-size-adjust",
        "print-color-adjust",
    };

    /// <summary>Whether a property is read and has no effect, as itself or as one of Chrome's aliases of it.</summary>
    internal static bool IsIgnored(string name) => Ignored.Contains(name);

    internal static CssProperty[] Longhands { get; }

    internal static IEnumerable<string> Names => ByName.Keys;

    /// <summary>A property or alias by its lowercased name.</summary>
    internal static CssProperty? Find(string name) => ByName.GetValueOrDefault(name);

    static CssProperties()
    {
        // Display, boxes and positioning.
        L("display", false, "inline", G.Display);
        L("color", true, "canvastext", G.Color);
        L("content", false, "normal", G.Content);
        L("counter-reset", false, "none", G.Counters(missing: 0));
        L("counter-increment", false, "none", G.Counters(missing: 1));
        L("counter-set", false, "none", G.Counters(missing: 0));
        L("quotes", true, "auto", G.Quotes);
        L("opacity", false, "1", G.Opacity);
        L("visibility", true, "visible", G.Keywords("visible hidden collapse"));
        L("cursor", true, "auto", G.Cursor);
        L("z-index", false, "auto", G.ZIndex);
        L("box-sizing", false, "content-box", G.Keywords("content-box border-box"));
        L("aspect-ratio", false, "auto", G.AspectRatio);
        L("width", false, "auto", G.Size);
        L("height", false, "auto", G.Size);
        L("min-width", false, "auto", G.Size);
        L("min-height", false, "auto", G.Size);
        L("max-width", false, "none", G.MaxSize);
        L("max-height", false, "none", G.MaxSize);
        foreach (string limit in (ReadOnlySpan<string>)["", "min-", "max-"])
        {
            Group(limit + "size", limit + "width", limit + "height");
            LogicalSize(limit + "inline-size", limit + "width", limit + "height");
            LogicalSize(limit + "block-size", limit + "height", limit + "width");
        }

        Sides("margin-{0}", false, "0", G.Margin);
        S4("margin", "margin-{0}", G.Margin);
        Logical("margin-{0}", G.Margin);
        Sides("padding-{0}", false, "0", G.NonNegativeLengthPercentage);
        S4("padding", "padding-{0}", G.NonNegativeLengthPercentage);
        Logical("padding-{0}", G.NonNegativeLengthPercentage);

        Sides("border-{0}-width", false, "medium", G.LineWidth);
        Sides("border-{0}-style", false, "none", G.LineStyle);
        Sides("border-{0}-color", false, "currentcolor", G.Color);
        S4("border-width", "border-{0}-width", G.LineWidth);
        S4("border-style", "border-{0}-style", G.LineStyle);
        S4("border-color", "border-{0}-color", G.Color);
        Logical("border-{0}-width", G.LineWidth);
        Logical("border-{0}-style", G.LineStyle);
        Logical("border-{0}-color", G.Color);
        foreach (string side in PhysicalSides)
            Shorthand($"border-{side}", [$"border-{side}-width", $"border-{side}-style", $"border-{side}-color"], S.Border(1));
        L("border-image-source", false, "none", G.ImageOrNone);
        L("border-image-slice", false, "100%", CssBorderImage.Slice);
        L("border-image-width", false, "1", CssBorderImage.Width);
        L("border-image-outset", false, "0", CssBorderImage.Outset);
        L("border-image-repeat", false, "stretch", CssBorderImage.Repeat);
        string[] image =
        [
            "border-image-source",
            "border-image-slice",
            "border-image-width",
            "border-image-outset",
            "border-image-repeat",
        ];
        Shorthand("border-image", image, CssBorderImage.Shorthand);
        Shorthand("-webkit-border-image", image, CssBorderImage.Prefixed);
        // It takes the picture away too.
        Shorthand(
            "border",
            [.. Parts("border-{0}-width"), .. Parts("border-{0}-style"), .. Parts("border-{0}-color"), .. image],
            reader => S.Border(4)(reader) is { } sides ? [.. sides, null, null, null, null, null] : null
        );
        foreach (string axis in (ReadOnlySpan<string>)["block", "inline"])
            Shorthand(
                $"border-{axis}",
                [
                    $"border-{axis}-start-width",
                    $"border-{axis}-end-width",
                    $"border-{axis}-start-style",
                    $"border-{axis}-end-style",
                    $"border-{axis}-start-color",
                    $"border-{axis}-end-color",
                ],
                S.Border(2)
            );
        foreach ((string side, string webkit, _) in LogicalSides)
        {
            Shorthand($"border-{side}", [$"border-{side}-width", $"border-{side}-style", $"border-{side}-color"], S.Border(1));
            A("-webkit-border-" + webkit, $"border-{side}");
        }

        foreach (string corner in Corners)
            L($"border-{corner}-radius", false, "0", G.Radius);
        Shorthand("border-radius", [.. Corners.Select(c => $"border-{c}-radius")], S.BorderRadius);
        Group("border-radius", [.. Corners.Select(c => $"border-{c}-radius")]);
        // Block side first, then inline side.
        foreach ((string blockSide, string inlineSide, string[] corners) in LogicalCorners)
            LogicalLonghand($"border-{blockSide}-{inlineSide}-radius", [.. corners.Select(corner => $"border-{corner}-radius")]);

        L("position", false, "static", G.Keywords("static relative absolute fixed sticky"));
        Sides("{0}", false, "auto", G.Inset);
        S4("inset", "{0}", G.Inset);
        Logical("inset-{0}", G.Inset, physical: "{0}", old: false);
        L("float", false, "none", G.Keywords("none left right inline-start inline-end"));
        L("clear", false, "none", G.Keywords("none left right both inline-start inline-end"));

        L("overflow-x", false, "visible", G.Overflow);
        L("overflow-y", false, "visible", G.Overflow);
        Shorthand("overflow", ["overflow-x", "overflow-y"], S.Overflow);

        // Flexbox, alignment and grid.
        L("flex-direction", false, "row", G.FlexDirection);
        L("flex-wrap", false, "nowrap", G.FlexWrap);
        L("flex-grow", false, "0", G.NonNegativeNumber);
        L("flex-shrink", false, "1", G.NonNegativeNumber);
        L("flex-basis", false, "auto", G.FlexBasis);
        L("order", false, "0", G.IntegerValue);
        Shorthand("flex", ["flex-grow", "flex-shrink", "flex-basis"], S.Flex);
        Shorthand("flex-flow", ["flex-direction", "flex-wrap"], S.FlexFlow);
        L("justify-content", false, "normal", G.JustifyContent);
        L("justify-items", false, "legacy", G.JustifyItems);
        L("justify-self", false, "auto", G.JustifySelf);
        L("align-content", false, "normal", G.AlignContent);
        L("align-items", false, "normal", G.AlignItems);
        L("align-self", false, "auto", G.AlignSelf);
        Shorthand(
            "place-content",
            ["align-content", "justify-content"],
            S.Place(G.AlignContent, G.JustifyContent, content: true)
        );
        Shorthand("place-items", ["align-items", "justify-items"], S.Place(G.AlignItems, G.JustifyItems, content: false));
        Shorthand("place-self", ["align-self", "justify-self"], S.Place(G.AlignSelf, G.JustifySelf, content: false));
        L("row-gap", false, "normal", G.Gap);
        L("column-gap", false, "normal", G.Gap);
        Shorthand("gap", ["row-gap", "column-gap"], S.Gap);
        A("grid-gap", "gap");
        A("grid-row-gap", "row-gap");
        A("grid-column-gap", "column-gap");

        L("grid-template-rows", false, "none", CssGridGrammars.TrackList);
        L("grid-template-columns", false, "none", CssGridGrammars.TrackList);
        L("grid-template-areas", false, "none", CssGridGrammars.Areas);
        L("grid-auto-rows", false, "auto", CssGridGrammars.AutoTracks);
        L("grid-auto-columns", false, "auto", CssGridGrammars.AutoTracks);
        L("grid-auto-flow", false, "row", CssGridGrammars.AutoFlow);
        Shorthand(
            "grid-template",
            ["grid-template-rows", "grid-template-columns", "grid-template-areas"],
            CssGridGrammars.Template
        );
        Shorthand(
            "grid",
            [
                "grid-template-rows",
                "grid-template-columns",
                "grid-template-areas",
                "grid-auto-rows",
                "grid-auto-columns",
                "grid-auto-flow",
            ],
            CssGridGrammars.Grid
        );
        L("grid-row-start", false, "auto", CssGridGrammars.Line);
        L("grid-row-end", false, "auto", CssGridGrammars.Line);
        L("grid-column-start", false, "auto", CssGridGrammars.Line);
        L("grid-column-end", false, "auto", CssGridGrammars.Line);
        Shorthand("grid-row", ["grid-row-start", "grid-row-end"], CssGridGrammars.LinePair);
        Shorthand("grid-column", ["grid-column-start", "grid-column-end"], CssGridGrammars.LinePair);
        Shorthand("grid-area", ["grid-row-start", "grid-column-start", "grid-row-end", "grid-column-end"], CssGridGrammars.Area);

        // Tables and lists.
        L("border-collapse", true, "separate", G.Keywords("separate collapse"));
        L("border-spacing", true, "0", G.BorderSpacing);
        L("table-layout", false, "auto", G.Keywords("auto fixed"));
        L("caption-side", true, "top", G.Keywords("top bottom"));
        L("vertical-align", false, "baseline", G.VerticalAlign);
        L("list-style-type", true, "disc", G.ListStyleType);
        L("list-style-position", true, "outside", G.Keywords("inside outside"));
        L("list-style-image", true, "none", G.ImageOrNone);
        Shorthand("list-style", ["list-style-type", "list-style-position", "list-style-image"], S.ListStyle);

        // Backgrounds and effects.
        L("background-color", false, "transparent", G.Color);
        L("background-image", false, "none", G.CommaList(G.ImageOrNone));
        L("background-position-x", false, "0%", G.CommaList(G.PositionAxis(horizontal: true)));
        L("background-position-y", false, "0%", G.CommaList(G.PositionAxis(horizontal: false)));
        L("background-size", false, "auto", G.CommaList(G.BackgroundSize));
        L("background-repeat", false, "repeat", G.CommaList(G.BackgroundRepeat));
        L("background-attachment", false, "scroll", G.CommaList(G.Attachment));
        L("background-origin", false, "padding-box", G.CommaList(G.VisualBox));
        L("background-clip", false, "border-box", G.CommaList(G.BackgroundClip));
        Shorthand("background-position", ["background-position-x", "background-position-y"], S.BackgroundPosition);
        Shorthand(
            "background",
            [
                "background-color",
                "background-image",
                "background-position-x",
                "background-position-y",
                "background-size",
                "background-repeat",
                "background-attachment",
                "background-origin",
                "background-clip",
            ],
            S.Background
        );
        L("box-shadow", false, "none", G.BoxShadow);
        L("text-shadow", true, "none", G.TextShadow);
        L("outline-color", false, "currentcolor", G.OutlineColor);
        L("outline-style", false, "none", G.OutlineStyle);
        L("outline-width", false, "medium", G.LineWidth);
        L("outline-offset", false, "0", G.Length);
        Shorthand("outline", ["outline-color", "outline-style", "outline-width"], S.Outline);
        L("transform", false, "none", G.Transform);
        L("transform-origin", false, "50% 50%", G.TransformOrigin);
        L("transform-box", false, "view-box", G.Keywords("view-box fill-box"));
        L("translate", false, "none", G.Translate);
        L("scale", false, "none", G.Scale);
        L("rotate", false, "none", G.Rotate);
        // Nothing is drawn with depth: it only holds what is positioned in it.
        L("perspective", false, "none", G.Perspective);
        L("clip-path", false, "none", G.ClipPath);
        L("clip", false, "auto", G.Clip);
        L("box-decoration-break", false, "slice", G.Keywords("slice clone"));
        A("-webkit-box-decoration-break", "box-decoration-break");
        L("filter", false, "none", G.Filter);
        L("backdrop-filter", false, "none", G.Filter);
        L("mix-blend-mode", false, "normal", G.Keywords(CssPropertyGrammars.BlendModes));
        L("contain", false, "none", G.Contain);
        L("content-visibility", false, "visible", G.Keywords("visible auto hidden"));
        L("will-change", false, "auto", G.WillChange);
        L("isolation", false, "auto", G.Keywords("auto isolate"));
        L("mask-image", false, "none", G.CommaList(G.ImageOrNone));
        L("-webkit-mask-position-x", false, "0%", G.CommaList(G.PositionAxis(horizontal: true)));
        L("-webkit-mask-position-y", false, "0%", G.CommaList(G.PositionAxis(horizontal: false)));
        L("mask-size", false, "auto", G.CommaList(G.BackgroundSize));
        L("mask-repeat", false, "repeat", G.CommaList(G.BackgroundRepeat));
        L("mask-origin", false, "border-box", G.CommaList(G.VisualBox));
        L("mask-clip", false, "border-box", G.CommaList(G.MaskClip));
        L("mask-composite", false, "add", G.CommaList(G.MaskComposite));
        L("mask-mode", false, "match-source", G.CommaList(G.MaskMode));
        Shorthand("mask-position", ["-webkit-mask-position-x", "-webkit-mask-position-y"], S.BackgroundPosition);
        Shorthand(
            "mask",
            [
                "mask-image",
                "-webkit-mask-position-x",
                "-webkit-mask-position-y",
                "mask-size",
                "mask-repeat",
                "mask-origin",
                "mask-clip",
                "mask-composite",
                "mask-mode",
            ],
            S.Mask
        );

        // Fonts and text.
        L("font-style", true, "normal", G.FontStyle);
        L("font-variant-caps", true, "normal", G.FontVariantCaps);
        L("font-weight", true, "normal", G.FontWeight);
        L("font-stretch", true, "normal", G.FontStretch);
        L("font-size", true, "medium", G.FontSize);
        L("line-height", true, "normal", G.LineHeight);
        L("font-family", true, "serif", G.FontFamilyList);
        L("font-variant-numeric", true, "normal", G.FontVariantNumeric);
        L("font-variant-ligatures", true, "normal", G.FontVariantLigatures);
        L("font-variant-alternates", true, "normal", G.FontVariantAlternates);
        L("font-feature-settings", true, "normal", G.FontFeatureSettings);
        L("font-variation-settings", true, "normal", G.FontVariationSettings);
        L("font-optical-sizing", true, "auto", G.Keywords("auto none"));
        Shorthand(
            "font",
            [
                "font-style",
                "font-variant-caps",
                "font-weight",
                "font-stretch",
                "font-size",
                "line-height",
                "font-family",
                "font-variant-numeric",
                "font-variant-ligatures",
                "font-variant-alternates",
                "font-feature-settings",
                "font-variation-settings",
                "font-optical-sizing",
            ],
            S.Font
        );
        Shorthand(
            "font-variant",
            ["font-variant-caps", "font-variant-numeric", "font-variant-ligatures", "font-variant-alternates"],
            S.FontVariant
        );
        L("letter-spacing", true, "normal", G.Spacing);
        L("word-spacing", true, "normal", G.Spacing);
        L("text-align", true, "start", G.TextAlign);
        L("text-indent", true, "0", G.TextIndent);
        L("text-transform", true, "none", G.Keywords("none capitalize uppercase lowercase full-width"));
        L("text-decoration-line", false, "none", G.TextDecorationLine);
        L("text-decoration-style", false, "solid", G.TextDecorationStyle);
        L("text-decoration-color", false, "currentcolor", G.Color);
        L("text-decoration-thickness", false, "auto", G.TextDecorationThickness);
        Shorthand(
            "text-decoration",
            ["text-decoration-line", "text-decoration-style", "text-decoration-color", "text-decoration-thickness"],
            S.TextDecoration
        );
        L("-webkit-text-fill-color", true, "currentcolor", G.Color);
        L("text-decoration-skip-ink", true, "auto", G.Keywords("auto none all"));
        L("text-underline-offset", true, "auto", G.Or(G.Keywords("auto"), G.LengthPercentage));
        L("white-space-collapse", true, "collapse", G.WhiteSpaceCollapse);
        L("text-wrap-mode", true, "wrap", G.TextWrapMode);
        L("text-wrap-style", true, "auto", G.TextWrapStyle);
        Shorthand("white-space", ["white-space-collapse", "text-wrap-mode"], S.WhiteSpace);
        Shorthand("text-wrap", ["text-wrap-mode", "text-wrap-style"], S.TextWrap);
        L("tab-size", true, "8", G.TabSize);
        L("text-overflow", false, "clip", G.Keywords("clip ellipsis"));
        L("-webkit-line-clamp", false, "none", G.LineClamp);
        L("-webkit-box-orient", false, "horizontal", G.Keywords("horizontal vertical inline-axis block-axis"));
        L("overflow-wrap", true, "normal", G.Keywords("normal break-word anywhere"));
        A("word-wrap", "overflow-wrap");
        L("word-break", true, "normal", G.Keywords("normal break-all keep-all break-word"));
        L("hyphens", true, "manual", G.Keywords("none manual auto"));

        // Where pages end; without effect on a screen. The older names take the values of the newer ones too.
        foreach (string side in (string[])["break-before", "break-after"])
        {
            L(
                side,
                false,
                "auto",
                G.Keywords("auto avoid always all page avoid-page left right recto verso column avoid-column region avoid-region")
            );
            A("page-" + side, side);
        }
        L("break-inside", false, "auto", G.Keywords("auto avoid avoid-page avoid-column avoid-region"));
        A("page-break-inside", "break-inside");
        A("-webkit-column-break-before", "break-before");
        A("-webkit-column-break-after", "break-after");
        A("-webkit-column-break-inside", "break-inside");

        // Columns.
        L("column-width", false, "auto", G.ColumnWidth);
        L("column-count", false, "auto", G.ColumnCount);
        L("column-fill", false, "balance", G.Keywords("balance auto balance-all"));
        L("column-span", false, "none", G.Keywords("none all"));
        L("column-rule-width", false, "medium", G.LineWidth);
        L("column-rule-style", false, "none", G.LineStyle);
        L("column-rule-color", false, "currentcolor", G.Color);
        Shorthand("columns", ["column-width", "column-count"], S.Columns);
        Shorthand("column-rule", ["column-rule-width", "column-rule-style", "column-rule-color"], S.Border(1));
        L("orphans", true, "2", G.PositiveInteger);
        L("widows", true, "2", G.PositiveInteger);

        // Replaced elements, interaction and the rest.
        L("object-fit", false, "fill", G.Keywords("fill contain cover none scale-down"));
        L("object-position", false, "50% 50%", r => CssGrammar.Position(r));
        L(
            "image-rendering",
            true,
            "auto",
            G.Keywords("auto smooth high-quality pixelated crisp-edges -webkit-optimize-contrast")
        );
        L("image-orientation", true, "from-image", G.Keywords("from-image none"));
        L("user-select", false, "auto", G.Keywords("auto text none contain all"));
        L(
            "pointer-events",
            true,
            "auto",
            G.Keywords("auto none visiblepainted visiblefill visiblestroke visible painted fill stroke all bounding-box")
        );
        L("accent-color", true, "auto", G.Or(G.Keywords("auto"), G.Color));
        // SVG paint, read when inline svg is serialized for the host's rasterizer (D13).
        L("fill", true, "black", G.Or(G.Keywords("none context-fill context-stroke"), G.Color, reader => CssGrammar.Url(reader)));
        L(
            "stroke",
            true,
            "none",
            G.Or(G.Keywords("none context-fill context-stroke"), G.Color, reader => CssGrammar.Url(reader))
        );
        L("stroke-width", true, "1px", G.StrokeWidth);
        L("fill-opacity", true, "1", G.Opacity);
        L("stroke-opacity", true, "1", G.Opacity);
        L("fill-rule", true, "nonzero", G.Keywords("nonzero evenodd"));
        L("clip-rule", true, "nonzero", G.Keywords("nonzero evenodd"));
        L("stroke-linecap", true, "butt", G.Keywords("butt round square"));
        L("stroke-linejoin", true, "miter", G.Keywords("miter round bevel"));
        L("stroke-miterlimit", true, "4", G.NonNegativeNumber);
        L("stroke-dasharray", true, "none", G.StrokeDashArray);
        L("stroke-dashoffset", true, "0px", G.StrokeDashOffset);
        string[] markers = ["marker-start", "marker-mid", "marker-end"];
        foreach (string marker in markers)
            L(marker, true, "none", G.Or(G.Keywords("none"), reader => CssGrammar.Url(reader)));
        Shorthand("marker", markers, S.Marker);
        L("text-anchor", true, "start", G.Keywords("start middle end"));
        L(
            "dominant-baseline",
            true,
            "auto",
            G.Keywords(
                "auto alphabetic middle central hanging ideographic mathematical text-before-edge text-after-edge use-script "
                    + "no-change reset-size"
            )
        );
        L(
            "alignment-baseline",
            false,
            "auto",
            G.Keywords(
                "auto baseline alphabetic middle central hanging ideographic mathematical before-edge text-before-edge "
                    + "after-edge text-after-edge"
            )
        );
        L("stop-color", false, "black", G.Color);
        L("stop-opacity", false, "1", G.Opacity);
        // The place and size of svg shapes (SVG 2 §7).
        foreach (string name in (string[])["x", "y", "cx", "cy"])
            L(name, false, "0", G.LengthPercentage);
        L("r", false, "0", G.NonNegativeLengthPercentage);
        foreach (string name in (string[])["rx", "ry"])
            L(name, false, "auto", G.Or(G.Keywords("auto"), G.NonNegativeLengthPercentage));
        L(
            "appearance",
            false,
            "none",
            G.Keywords(
                "none auto menulist-button textfield button checkbox radio listbox menulist meter progress-bar "
                    + "push-button searchfield slider-horizontal square-button textarea -internal-check -internal-line "
                    + "-internal-button"
            )
        );
        L("text-box-trim", false, "none", G.Keywords("none trim-both trim-start trim-end"));
        L("text-box-edge", true, "auto", G.TextBoxEdge);
        Shorthand("text-box", ["text-box-trim", "text-box-edge"], S.TextBox);
        // Without effect: the scroll bars lie over the content and take no room from it.
        L("scrollbar-gutter", false, "auto", G.ScrollbarGutter);
        L("scroll-behavior", false, "auto", G.Keywords("auto smooth"));
        Sides("scroll-margin-{0}", false, "0", G.Length);
        S4("scroll-margin", "scroll-margin-{0}", G.Length);
        Logical("scroll-margin-{0}", G.Length, old: false);
        Sides("scroll-padding-{0}", false, "auto", G.ScrollPadding);
        S4("scroll-padding", "scroll-padding-{0}", G.ScrollPadding);
        Logical("scroll-padding-{0}", G.ScrollPadding, old: false);
        L("color-scheme", true, "normal", G.ColorScheme);
        L("resize", false, "none", G.Keywords("none both horizontal vertical block inline"));

        // Animations: only their end state is shown (D3).
        L("transition-property", false, "all", G.TransitionProperty);
        L("transition-duration", false, "0s", G.CommaList(r => CssGrammar.Time(r, nonNegative: true)));
        L("transition-timing-function", false, "ease", G.CommaList(G.Easing));
        L("transition-delay", false, "0s", G.CommaList(G.AnimationDelay));
        L("transition-behavior", false, "normal", G.CommaList(G.Keywords("normal allow-discrete")));
        Shorthand(
            "transition",
            [
                "transition-property",
                "transition-duration",
                "transition-timing-function",
                "transition-delay",
                "transition-behavior",
            ],
            S.Transition
        );
        L("animation-name", false, "none", G.CommaList(G.AnimationName));
        L("animation-duration", false, "0s", G.CommaList(G.AnimationDuration));
        L("animation-timing-function", false, "ease", G.CommaList(G.Easing));
        L("animation-delay", false, "0s", G.CommaList(G.AnimationDelay));
        L("animation-iteration-count", false, "1", G.CommaList(G.IterationCount));
        L("animation-direction", false, "normal", G.CommaList(G.AnimationDirection));
        L("animation-fill-mode", false, "none", G.CommaList(G.FillMode));
        L("animation-play-state", false, "running", G.CommaList(G.PlayState));
        Shorthand(
            "animation",
            [
                "animation-name",
                "animation-duration",
                "animation-timing-function",
                "animation-delay",
                "animation-iteration-count",
                "animation-direction",
                "animation-fill-mode",
                "animation-play-state",
            ],
            S.Animation
        );

        L("container-name", false, "none", G.ContainerName);
        L("container-type", false, "normal", G.ContainerType);
        Shorthand("container", ["container-name", "container-type"], S.Container);

        L("ruby-align", true, "space-around", G.RubyAlign);
        L("ruby-position", true, "over", G.RubyPosition);
        L("writing-mode", true, "horizontal-tb", G.WritingMode);
        L("text-orientation", true, "mixed", G.TextOrientation);
        foreach (string prefix in (ReadOnlySpan<string>)["-webkit-", "-epub-"])
        {
            Shorthand(prefix + "writing-mode", ["writing-mode"], S.One(G.PrefixedWritingMode));
            Shorthand(prefix + "text-orientation", ["text-orientation"], S.One(G.PrefixedTextOrientation));
        }

        // It takes the keywords every property takes, and no value of its own.
        Shorthand("all", [.. LonghandList.Select(longhand => longhand.Name)], _ => null);

        // "all" leaves these out (CSS Cascade 5 §3.2). They stand last, so that the values of "all" stay at their longhands' ids.
        L("direction", true, "ltr", G.Keywords("ltr rtl"));
        L("unicode-bidi", false, "normal", G.UnicodeBidi);

        foreach (string name in WebkitAliases)
            A("-webkit-" + name, name);
        Longhands = [.. LonghandList];
    }

    // The subset's properties Chrome 150 also takes with a -webkit- prefix; Logical adds the old logical names. Chrome
    // ignores every other prefixed name of them, as it does all of -moz-, -ms- and -o-.
    private static readonly string[] WebkitAliases =
    [
        "align-content",
        "align-items",
        "align-self",
        "animation",
        "animation-delay",
        "animation-direction",
        "animation-duration",
        "animation-fill-mode",
        "animation-iteration-count",
        "animation-name",
        "animation-play-state",
        "animation-timing-function",
        "transition",
        "transition-delay",
        "transition-duration",
        "transition-property",
        "transition-timing-function",
        "appearance",
        "background-clip",
        "background-origin",
        "background-size",
        "border-bottom-left-radius",
        "border-bottom-right-radius",
        "border-radius",
        "border-top-left-radius",
        "border-top-right-radius",
        "box-shadow",
        "box-sizing",
        "clip-path",
        "column-count",
        "column-fill",
        "column-gap",
        "column-rule",
        "column-rule-color",
        "column-rule-style",
        "column-rule-width",
        "column-span",
        "column-width",
        "columns",
        "flex",
        "flex-basis",
        "flex-direction",
        "flex-flow",
        "flex-grow",
        "flex-shrink",
        "flex-wrap",
        "filter",
        "font-feature-settings",
        "justify-content",
        "mask",
        "mask-clip",
        "mask-composite",
        "mask-image",
        "mask-origin",
        "mask-position",
        "mask-repeat",
        "mask-size",
        "opacity",
        "order",
        "transform",
        "transform-origin",
        "user-select",
    ];

    private static readonly string[] PhysicalSides = ["top", "right", "bottom", "left"];

    // Each logical side with its old name, and the physical side it is in each flow, by StyleFlow.Index.
    private static readonly (string Name, string Webkit, string[] Sides)[] LogicalSides =
    [
        ("block-start", "before", ["top", "top", "right", "right", "left", "left"]),
        ("block-end", "after", ["bottom", "bottom", "left", "left", "right", "right"]),
        ("inline-start", "start", ["left", "right", "top", "bottom", "top", "bottom"]),
        ("inline-end", "end", ["right", "left", "bottom", "top", "bottom", "top"]),
    ];

    private static readonly string[] Corners = ["top-left", "top-right", "bottom-right", "bottom-left"];

    // Each corner by its block side and its inline side, and the physical one it is in each flow, by StyleFlow.Index.
    private static readonly (string Block, string Inline, string[] Corners)[] LogicalCorners =
    [
        ("start", "start", ["top-left", "top-right", "top-right", "bottom-right", "top-left", "bottom-left"]),
        ("start", "end", ["top-right", "top-left", "bottom-right", "top-right", "bottom-left", "top-left"]),
        ("end", "start", ["bottom-left", "bottom-right", "top-left", "bottom-left", "top-right", "bottom-right"]),
        ("end", "end", ["bottom-right", "bottom-left", "bottom-left", "top-left", "bottom-right", "top-right"]),
    ];

    // Where one of these properties does need a layout, StyleDifference says so.
    private static StyleImpact ImpactOf(string name) =>
        name switch
        {
            "scroll-behavior" or "scrollbar-gutter" => StyleImpact.Paint,
            "color" or "opacity" or "visibility" or "cursor" or "z-index" => StyleImpact.Paint,
            "box-shadow" or "text-shadow" or "clip-path" or "clip" => StyleImpact.Paint,
            "text-decoration-line" or "text-decoration-style" => StyleImpact.Paint,
            "text-decoration-color" or "text-decoration-thickness" or "text-underline-offset" => StyleImpact.Paint,
            "-webkit-text-fill-color" => StyleImpact.Paint,
            "object-fit" or "object-position" or "image-rendering" => StyleImpact.Paint,
            "user-select" or "pointer-events" or "accent-color" or "color-scheme" => StyleImpact.Paint,
            "fill" or "stroke" or "stroke-width" or "x" or "y" or "cx" or "cy" or "r" or "rx" or "ry" => StyleImpact.Paint,
            "transform" or "transform-origin" or "transform-box" or "translate" or "rotate" or "scale" => StyleImpact.Overflow,
            "filter" or "backdrop-filter" => StyleImpact.Overflow,
            "mix-blend-mode" or "isolation" => StyleImpact.Paint,
            "container-name" => StyleImpact.None,
            _ when name.StartsWith("mask-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("-webkit-mask-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("animation-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("transition-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("scroll-margin-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("scroll-padding-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("background-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("column-rule-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("outline-", StringComparison.Ordinal) => StyleImpact.Paint,
            _ when name.StartsWith("border-", StringComparison.Ordinal)
                    && (
                        name.EndsWith("-color", StringComparison.Ordinal)
                        || name.EndsWith("-radius", StringComparison.Ordinal)
                        || name.StartsWith("border-image-", StringComparison.Ordinal)
                    ) => StyleImpact.Paint,
            _ => StyleImpact.Layout,
        };

    private static void L(string name, bool inherited, string initial, Func<CssValueReader, CssValue?> grammar)
    {
        var property = new CssProperty(name, LonghandList.Count, inherited, initial, grammar) { Impact = ImpactOf(name) };
        LonghandList.Add(property);
        ByName.Add(name, property);
    }

    private static void Shorthand(string name, string[] longhands, Func<CssValueReader, CssValue?[]?> expand) =>
        ByName.Add(name, new CssProperty(name, [.. longhands.Select(l => ByName[l])], expand));

    private static void A(string alias, string target) => ByName.Add(alias, ByName[target]);

    private static string[] Parts(string pattern) =>
        [.. PhysicalSides.Select(side => pattern.Replace("{0}", side, StringComparison.Ordinal))];

    private static void Sides(string pattern, bool inherited, string initial, Func<CssValueReader, CssValue?> grammar)
    {
        foreach (string side in PhysicalSides)
            L(pattern.Replace("{0}", side, StringComparison.Ordinal), inherited, initial, grammar);
    }

    private static void S4(string name, string pattern, Func<CssValueReader, CssValue?> grammar) =>
        Shorthand(name, Parts(pattern), S.Box4(grammar));

    // The logical forms of a side pattern: the start and end longhands, the -block and -inline shorthands over them, and the
    // old names.
    private static void Logical(string pattern, Func<CssValueReader, CssValue?> grammar, string? physical = null, bool old = true)
    {
        physical ??= pattern;
        Group(pattern, Parts(physical));
        foreach ((string side, string webkit, string[] sides) in LogicalSides)
        {
            string name = Named(pattern, side);
            LogicalLonghand(name, [.. sides.Select(one => Named(physical, one))]);
            if (old)
                A("-webkit-" + Named(pattern, webkit), name);
        }
        foreach (string axis in (ReadOnlySpan<string>)["block", "inline"])
            Shorthand(Named(pattern, axis), [Named(pattern, axis + "-start"), Named(pattern, axis + "-end")], S.Pair(grammar));
    }

    private static string Named(string pattern, string side) => pattern.Replace("{0}", side, StringComparison.Ordinal);

    private static void Group(string group, params string[] longhands)
    {
        foreach (string longhand in longhands)
            ByName[longhand].Group = group;
    }

    // byFlow: the physical longhand in each flow, by StyleFlow.Index.
    private static void LogicalLonghand(string name, string[] byFlow) =>
        ByName.Add(name, new CssProperty(name, [.. byFlow.Select(physical => ByName[physical])]));

    // A size along the lines or across them.
    private static void LogicalSize(string name, string horizontal, string vertical) =>
        LogicalLonghand(name, [horizontal, horizontal, vertical, vertical, vertical, vertical]);
}
