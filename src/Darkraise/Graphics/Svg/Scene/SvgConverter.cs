// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/converter.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Graphics.Svg.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

/// <summary>Turns a document's elements into what is to be drawn: every attribute, unit and link resolved.</summary>
internal sealed partial class SvgConverter
{
    private const int MaxDepth = 512;

    private readonly SvgTree _tree;
    private readonly SvgOptions _options;
    private readonly SvgWork _work;
    private readonly SvgFontStore _fontStore;
    private readonly SvgFonts _fonts;

    // The elements being converted that others name, so that one that names itself is not followed for ever.
    private readonly HashSet<SvgNode> _open = [];
    private int _depth;

    private SvgConverter(SvgTree tree, SvgOptions options, SvgFontStore fonts, SvgWork work)
    {
        _tree = tree;
        _options = options;
        _work = work;
        _fontStore = fonts;
        _fonts = new SvgFonts(fonts, work.Limits.Graphics, work.CancellationToken);
    }

    /// <summary>The scene of a document whose root is a given number of pixels wide and high.</summary>
    internal static SvgGroup Convert(SvgTree tree, SizeD size, SvgOptions options, SvgFontStore fonts, SvgWork work)
    {
        var converter = new SvgConverter(tree, options, fonts, work);
        SvgNode svg = tree.Root;
        SvgViewBox view = svg.ViewBox ?? new SvgViewBox(new RectD(0, 0, size.Width, size.Height), svg.Aspect);
        Matrix3x2D transform = view.FitInto(size.Width, size.Height);
        var root = new SvgGroup { Transform = transform, RootTransform = transform };
        if (!converter.IsShown(svg))
            return root;
        if (svg.Get("background-color") is { } background && SvgColors.Parse(background) is { } color)
        {
            var fill = new SvgFill(new SvgSolid(color with { A = 255 }), color.A / 255d, FillRule.NonZero);
            root.Children.Add(SvgShape.Rectangle(view.Area).With(fill, null));
        }

        converter.AddElement(svg, new State(view.Area), root);
        root.Measure();
        converter.ResolvePaints(root, Matrix3x2D.Identity, null, null);
        return root;
    }

    private void AddChildren(SvgNode node, State state, SvgGroup parent)
    {
        _work.Charge(node.Children.Count);
        foreach (SvgNode child in node.Elements)
            AddElement(child, state, parent);
    }

    private void AddElement(SvgNode node, State state, SvgGroup parent)
    {
        bool isDrawn =
            node.Name
            is "circle"
                or "ellipse"
                or "image"
                or "line"
                or "path"
                or "polygon"
                or "polyline"
                or "rect"
                or "text"
                or "use"
                or "g"
                or "switch"
                or "svg";
        if (!isDrawn || !IsShown(node))
            return;
        Enter();
        _work.Charge(node.InheritedLength);
        switch (node.Name)
        {
            case "use":
                AddUse(node, state, parent);
                break;
            case "switch":
                if (node.Elements.FirstOrDefault(IsConditionMet) is { } child)
                    AddGroup(node, state, false, parent, group => AddElement(child, state, group));
                break;
            default:
                AddGroup(node, state, false, parent, group => AddContent(node, state, group));
                break;
        }

        _depth--;
    }

    private void AddContent(SvgNode node, State state, SvgGroup parent)
    {
        switch (node.Name)
        {
            case "image":
                AddImage(node, state, parent);
                break;
            case "text":
                AddText(node, state, parent);
                break;
            case "svg" when node.Parent is not null:
                AddInnerSvg(node, state, parent);
                break;
            case "svg" or "g":
                AddChildren(node, state, parent);
                break;
            default:
                if (GetPath(node, state) is { } path)
                    AddShape(node, path, state, parent);
                break;
        }
    }

    // The shapes and texts of a clip; other elements mean nothing there.
    private void AddClipChildren(SvgNode clip, State state, SvgGroup parent)
    {
        _work.Charge(clip.Children.Count);
        foreach (SvgNode node in clip.Elements)
        {
            bool isPart =
                node.Name
                is "circle"
                    or "ellipse"
                    or "path"
                    or "polygon"
                    or "polyline"
                    or "rect"
                    or "text"
                    or "use"
                    or "image"
                    or "line";
            if (!isPart || !IsShown(node))
                continue;
            Enter();
            _work.Charge(node.InheritedLength);
            if (node.Name == "use")
                AddUse(node, state, parent);
            else if (node.Name is not ("image" or "line"))
                AddGroup(node, state, false, parent, group => AddContent(node, state, group));
            _depth--;
        }
    }

    private void Enter()
    {
        _work.AddElement();
        SvgWork.CheckStack();
        if (++_depth > MaxDepth)
            throw new Darkraise.IO.LimitExceededException(
                $"The SVG document's elements refer to each other more than {MaxDepth} deep."
            );
    }

    // Adds a group for an element, or its content alone when nothing makes a group necessary.
    private void AddGroup(
        SvgNode node,
        State state,
        bool isNeeded,
        SvgGroup parent,
        Action<SvgGroup> addContent,
        Action<SvgGroup>? finish = null
    )
    {
        if (CreateGroup(node, state, isNeeded, parent, addContent) is not { } group)
            return;
        finish?.Invoke(group);
        parent.Children.Add(group);
    }

    private SvgGroup? CreateGroup(SvgNode node, State state, bool isNeeded, SvgGroup parent, Action<SvgGroup> addContent)
    {
        double opacity = state.IsInClip ? 1 : node.GetOpacity("opacity") ?? 1;
        Matrix3x2D transform = GetTransform(node, "transform", state);
        PaintBlend blend = ParseBlend(node.Get("mix-blend-mode"));
        bool isIsolated = node.Get("isolation") == "isolate";
        var group = new SvgGroup
        {
            Transform = transform,
            RootTransform = parent.RootTransform * transform,
            Opacity = opacity,
            Blend = blend,
            IsIsolated = isIsolated,
        };
        addContent(group);

        Box bounds = group.GetChildBounds();
        RectD? box = bounds.HasArea() ? bounds.ToRect() : null;
        if (TryGetReference(node, "clip-path", out SvgNode? clip))
        {
            group.Clip = GetClip(clip, state, box);
            // An element with a clip that cannot be used is not shown at all.
            if (group.Clip is null)
                return null;
        }

        if (!state.IsInClip)
        {
            if (TryGetReference(node, "mask", out SvgNode? mask))
            {
                group.Mask = GetMask(mask, state, box);
                if (group.Mask is null)
                    return null;
            }

            if (node.Get("filter") is { } filter && filter != "none")
            {
                if (GetFilters(node, filter, state, box) is not { } filters)
                    return null;
                group.Filters = filters;
            }
        }

        bool isGroup = isNeeded || group.NeedsLayer || node.Name is "g" or "use" || transform != Matrix3x2D.Identity;
        if (!isGroup)
        {
            parent.Children.AddRange(group.Children);
            return null;
        }

        group.Measure();
        return group;
    }

    // The element a url() names. One that is being converted already names itself, which counts as "none".
    private bool TryGetReference(
        SvgNode node,
        string attribute,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SvgNode? target
    ) => _tree.TryFind(node.GetUrl(attribute), out target) && !_open.Contains(target);

    private bool IsShown(SvgNode node) =>
        node.Get("display") != "none"
        && !(ParseTransform(node, "transform") is { } matrix && !SvgTransforms.IsValid(matrix))
        && IsConditionMet(node);

    private bool IsConditionMet(SvgNode node)
    {
        if (node.Has("requiredExtensions"))
            return false;
        if (node.Get("requiredFeatures") is { } features)
        {
            _work.ChargeReading(features);
            if (!features.Split(' ').All(Features.Contains))
                return false;
        }

        if (node.Get("systemLanguage") is not { } languages)
            return true;
        _work.ChargeReading(languages);
        foreach (string language in languages.Split(','))
        {
            string wanted = language.Trim();
            int region = wanted.IndexOf('-');
            if (_options.Languages.Contains(wanted) || (region >= 0 && _options.Languages.Contains(wanted[..region])))
                return true;
        }

        return false;
    }

    private Matrix3x2D? ParseTransform(SvgNode node, string attribute)
    {
        if (node.Get(attribute) is not { } text)
            return null;
        _work.ChargeReading(text);
        return SvgTransforms.Parse(text);
    }

    // A transform that cannot be used counts as none.
    private Matrix3x2D GetTransform(SvgNode node, string attribute, State state)
    {
        Matrix3x2D matrix = ParseTransform(node, attribute) is { } own && SvgTransforms.IsValid(own) ? own : Matrix3x2D.Identity;
        if (node.Get("transform-origin") is not { } text || SvgTransforms.ParseOrigin(text) is not { } origin)
            return matrix;
        double x = ToUser(origin.X, node, "width", state),
            y = ToUser(origin.Y, node, "height", state);
        return Matrix3x2D.Translation(x, y) * matrix * Matrix3x2D.Translation(-x, -y);
    }

    private static PaintBlend ParseBlend(string? name) =>
        name switch
        {
            "multiply" => PaintBlend.Multiply,
            "screen" => PaintBlend.Screen,
            "overlay" => PaintBlend.Overlay,
            "darken" => PaintBlend.Darken,
            "lighten" => PaintBlend.Lighten,
            "color-dodge" => PaintBlend.ColorDodge,
            "color-burn" => PaintBlend.ColorBurn,
            "hard-light" => PaintBlend.HardLight,
            "soft-light" => PaintBlend.SoftLight,
            "difference" => PaintBlend.Difference,
            "exclusion" => PaintBlend.Exclusion,
            "hue" => PaintBlend.Hue,
            "saturation" => PaintBlend.Saturation,
            "color" => PaintBlend.Color,
            "luminosity" => PaintBlend.Luminosity,
            _ => PaintBlend.Normal,
        };

    /// <summary>What an element is converted under.</summary>
    /// <param name="ViewBox">What percentages are measured in.</param>
    private sealed record State(RectD ViewBox)
    {
        /// <summary>Whether the element is part of a clip: only its shape counts.</summary>
        internal bool IsInClip { get; init; }

        /// <summary>What has been looked at of this state.</summary>
        internal Influence Influence { get; init; } = new();

        /// <summary>The markers the element lies in.</summary>
        internal IReadOnlyList<SvgNode> Markers { get; init; } = [];

        /// <summary>What <c>context-fill</c> stands for.</summary>
        internal SvgFill? ContextFill { get; init; }

        internal SvgStroke? ContextStroke { get; init; }

        /// <summary>The size a <c>use</c> gives the <c>svg</c> it names.</summary>
        internal double? UseWidth { get; init; }

        internal double? UseHeight { get; init; }

        internal SizeD ViewSize => new(ViewBox.Width, ViewBox.Height);

        /// <summary>The state for an element that others name, which may come to the same for all of them.</summary>
        internal State ForShared() =>
            this with
            {
                Influence = new Influence(Influence),
                // The size is that of one svg, and the element does not lie in it.
                UseWidth = null,
                UseHeight = null,
            };
    }

    private static readonly HashSet<string> Features =
    [
        "http://www.w3.org/TR/SVG11/feature#SVGDOM-static",
        "http://www.w3.org/TR/SVG11/feature#SVG-static",
        "http://www.w3.org/TR/SVG11/feature#CoreAttribute",
        "http://www.w3.org/TR/SVG11/feature#Structure",
        "http://www.w3.org/TR/SVG11/feature#BasicStructure",
        "http://www.w3.org/TR/SVG11/feature#ContainerAttribute",
        "http://www.w3.org/TR/SVG11/feature#ConditionalProcessing",
        "http://www.w3.org/TR/SVG11/feature#Image",
        "http://www.w3.org/TR/SVG11/feature#Style",
        "http://www.w3.org/TR/SVG11/feature#Shape",
        "http://www.w3.org/TR/SVG11/feature#Text",
        "http://www.w3.org/TR/SVG11/feature#BasicText",
        "http://www.w3.org/TR/SVG11/feature#PaintAttribute",
        "http://www.w3.org/TR/SVG11/feature#BasicPaintAttribute",
        "http://www.w3.org/TR/SVG11/feature#OpacityAttribute",
        "http://www.w3.org/TR/SVG11/feature#GraphicsAttribute",
        "http://www.w3.org/TR/SVG11/feature#BasicGraphicsAttribute",
        "http://www.w3.org/TR/SVG11/feature#Marker",
        "http://www.w3.org/TR/SVG11/feature#Gradient",
        "http://www.w3.org/TR/SVG11/feature#Pattern",
        "http://www.w3.org/TR/SVG11/feature#Clip",
        "http://www.w3.org/TR/SVG11/feature#BasicClip",
        "http://www.w3.org/TR/SVG11/feature#Mask",
        "http://www.w3.org/TR/SVG11/feature#Filter",
        "http://www.w3.org/TR/SVG11/feature#BasicFilter",
        "http://www.w3.org/TR/SVG11/feature#XlinkAttribute",
    ];
}
