// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/svgtree/names.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Collections.Frozen;

namespace Darkraise.Graphics.Svg.Document;

/// <summary>The elements the renderer knows, and how the attributes behave.</summary>
internal static class SvgNames
{
    internal static readonly FrozenSet<string> Elements =
    [
        "a",
        "circle",
        "clipPath",
        "defs",
        "ellipse",
        "feBlend",
        "feColorMatrix",
        "feComponentTransfer",
        "feComposite",
        "feConvolveMatrix",
        "feDiffuseLighting",
        "feDisplacementMap",
        "feDistantLight",
        "feDropShadow",
        "feFlood",
        "feFuncA",
        "feFuncB",
        "feFuncG",
        "feFuncR",
        "feGaussianBlur",
        "feImage",
        "feMerge",
        "feMergeNode",
        "feMorphology",
        "feOffset",
        "fePointLight",
        "feSpecularLighting",
        "feSpotLight",
        "feTile",
        "feTurbulence",
        "filter",
        "g",
        "image",
        "line",
        "linearGradient",
        "marker",
        "mask",
        "path",
        "pattern",
        "polygon",
        "polyline",
        "radialGradient",
        "rect",
        "stop",
        "style",
        "svg",
        "switch",
        "symbol",
        "text",
        "textPath",
        "tref",
        "tspan",
        "use",
    ];

    // Attributes that a style sheet may set, and that children take over from their parents.
    private static readonly FrozenSet<string> Inherited =
    [
        "background-color",
        "clip-rule",
        "color",
        "color-interpolation",
        "color-interpolation-filters",
        "color-rendering",
        "direction",
        "fill",
        "fill-opacity",
        "fill-rule",
        "font-family",
        "font-kerning",
        "font-size",
        "font-size-adjust",
        "font-stretch",
        "font-style",
        "font-variant",
        "font-weight",
        "glyph-orientation-horizontal",
        "glyph-orientation-vertical",
        "image-rendering",
        "isolation",
        "letter-spacing",
        "marker-end",
        "marker-mid",
        "marker-start",
        "mask-type",
        "mix-blend-mode",
        "paint-order",
        "shape-rendering",
        "stroke",
        "stroke-dasharray",
        "stroke-dashoffset",
        "stroke-linecap",
        "stroke-linejoin",
        "stroke-miterlimit",
        "stroke-opacity",
        "stroke-width",
        "text-anchor",
        "text-overflow",
        "text-rendering",
        "unicode-bidi",
        "vector-effect",
        "visibility",
        "white-space",
        "word-spacing",
        "writing-mode",
    ];

    // Attributes that a style sheet may set and that hold for their element alone.
    private static readonly FrozenSet<string> Own =
    [
        "alignment-baseline",
        "baseline-shift",
        "clip-path",
        "display",
        "dominant-baseline",
        "filter",
        "flood-color",
        "flood-opacity",
        "lighting-color",
        "mask",
        "opacity",
        "overflow",
        "stop-color",
        "stop-opacity",
        "text-decoration",
        "transform",
        "transform-origin",
    ];

    // What "inherit" stands for where no parent has a value. An empty value says that there is none.
    private static readonly FrozenDictionary<string, string> Initial = new Dictionary<string, string>
    {
        ["alignment-baseline"] = "",
        ["baseline-shift"] = "baseline",
        ["clip-path"] = "none",
        ["clip-rule"] = "nonzero",
        ["color"] = "",
        ["color-interpolation-filters"] = "linearRGB",
        ["direction"] = "ltr",
        ["display"] = "inline",
        ["dominant-baseline"] = "",
        ["fill"] = "black",
        ["fill-opacity"] = "1",
        ["fill-rule"] = "nonzero",
        ["filter"] = "none",
        ["flood-color"] = "black",
        ["flood-opacity"] = "1",
        ["font-family"] = "",
        ["font-kerning"] = "",
        ["font-size"] = "medium",
        ["font-stretch"] = "normal",
        ["font-style"] = "normal",
        ["font-variant"] = "normal",
        ["font-weight"] = "normal",
        ["image-rendering"] = "auto",
        ["kerning"] = "",
        ["letter-spacing"] = "normal",
        ["marker-end"] = "none",
        ["marker-mid"] = "none",
        ["marker-start"] = "none",
        ["mask"] = "none",
        ["opacity"] = "1",
        ["overflow"] = "visible",
        ["shape-rendering"] = "auto",
        ["stop-color"] = "black",
        ["stop-opacity"] = "1",
        ["stroke"] = "none",
        ["stroke-dasharray"] = "none",
        ["stroke-dashoffset"] = "0",
        ["stroke-linecap"] = "butt",
        ["stroke-linejoin"] = "miter",
        ["stroke-miterlimit"] = "4",
        ["stroke-opacity"] = "1",
        ["stroke-width"] = "1",
        ["text-anchor"] = "start",
        ["text-decoration"] = "none",
        ["text-rendering"] = "auto",
        ["visibility"] = "visible",
        ["word-spacing"] = "normal",
        ["writing-mode"] = "lr-tb",
    }.ToFrozenDictionary();

    internal static bool IsStyle(string attribute) => Inherited.Contains(attribute) || Own.Contains(attribute);

    internal static bool IsInherited(string attribute) => Inherited.Contains(attribute);

    /// <summary>Whether an attribute may be <c>inherit</c>, and what that means without a parent that has it.</summary>
    internal static bool TryGetInitial(string attribute, out string value)
    {
        bool found = Initial.TryGetValue(attribute, out string? initial);
        value = initial ?? "";
        return found;
    }
}
