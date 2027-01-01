// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/use_node.rs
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
    private static readonly SvgLength Whole = SvgLength.Percent(100);

    private void AddUse(SvgNode node, State state, SvgGroup parent)
    {
        if (node.Elements.FirstOrDefault() is not { } child || (state.IsInClip && child.Name == "symbol"))
            return;
        _work.Charge(child.Length);
        var context = new SvgPaintContext(false);
        State inner = state with
        {
            ContextFill = GetFill(node, true, state) is { } fill ? fill with { Context = context } : null,
            ContextStroke = GetStroke(node, true, state) is { } stroke ? stroke with { Context = context } : null,
        };
        Matrix3x2D outer = GetTransform(node, "transform", state);
        Matrix3x2D place = Matrix3x2D.Translation(GetLength(node, "x", inner), GetLength(node, "y", inner));
        if (child.Name != "symbol")
        {
            if (child.Name == "svg")
            {
                inner = inner with
                {
                    UseWidth = node.Has("width") ? GetLength(node, "width", inner, Whole) : null,
                    UseHeight = node.Has("height") ? GetLength(node, "height", inner, Whole) : null,
                };
            }

            AddPlaced(node, outer * place, inner, true, parent);
            return;
        }

        RectD view = inner.ViewBox with
        {
            Width = node.Has("width") ? GetLength(node, "width", inner, Whole) : inner.ViewBox.Width,
            Height = node.Has("height") ? GetLength(node, "height", inner, Whole) : inner.ViewBox.Height,
        };
        if (view.HasArea())
            inner = inner with { ViewBox = view };
        if (GetViewTransform(node, child, inner) is { } fit)
            place *= fit;
        if (GetClipArea(node, child, inner) is { } area)
        {
            SvgGroup clipped = CreateClipped(area, outer, parent);
            AddGroup(
                node,
                inner,
                true,
                clipped,
                group => AddPlaced(child, place, inner, false, group),
                group => group.Transform = Matrix3x2D.Identity
            );
            if (clipped.Children.Count == 0)
                return;
            clipped.IsContext = true;
            clipped.Measure();
            parent.Children.Add(clipped);
            return;
        }

        AddGroup(
            node,
            inner,
            false,
            parent,
            group => AddPlaced(child, outer * place, inner, false, group),
            group =>
            {
                group.IsContext = true;
                group.Transform = Matrix3x2D.Identity;
            }
        );
    }

    private void AddInnerSvg(SvgNode node, State state, SvgGroup parent)
    {
        Matrix3x2D outer = GetTransform(node, "transform", state);
        double x = GetLength(node, "x", state),
            y = GetLength(node, "y", state);
        Matrix3x2D place = Matrix3x2D.Translation(x, y);
        if (GetViewTransform(node, node, state) is { } fit)
            place *= fit;
        (double width, double height) = GetSize(node, state);
        var area = new RectD(x, y, width, height);
        State inner = state with { ViewBox = node.ViewBox?.Area ?? (area.HasArea() ? area : state.ViewBox) };
        if (GetClipArea(node, node, state) is { } clip)
        {
            SvgGroup clipped = CreateClipped(clip, outer, parent);
            AddPlaced(node, place, inner, false, clipped);
            clipped.Measure();
            parent.Children.Add(clipped);
        }
        else
        {
            AddPlaced(node, outer * place, inner, false, parent);
        }
    }

    private static SvgGroup CreateClipped(RectD area, Matrix3x2D transform, SvgGroup parent) =>
        new()
        {
            Transform = transform,
            RootTransform = parent.RootTransform,
            Clip = CreateClip(area),
        };

    private static SvgClip CreateClip(RectD area)
    {
        var root = new SvgGroup { Children = [SvgShape.Rectangle(area)] };
        root.Measure();
        return new SvgClip(root, Matrix3x2D.Identity, null);
    }

    // Adds an element's children where a matrix puts them.
    private void AddPlaced(SvgNode node, Matrix3x2D transform, State state, bool isContext, SvgGroup parent)
    {
        Matrix3x2D before = parent.RootTransform;
        parent.RootTransform = before * transform;
        AddGroup(
            node,
            state,
            transform != Matrix3x2D.Identity,
            parent,
            group =>
            {
                if (state.IsInClip)
                    AddClipChildren(node, state, group);
                else
                    AddChildren(node, state, group);
            },
            group =>
            {
                group.IsContext = isContext;
                group.Transform = transform;
            }
        );
        parent.RootTransform = before;
    }

    private static (double Width, double Height) GetSize(SvgNode node, State state)
    {
        double width = GetLength(node, "width", state, Whole),
            height = GetLength(node, "height", state, Whole);
        return node.Name == "svg" ? (state.UseWidth ?? width, state.UseHeight ?? height) : (width, height);
    }

    private static RectD? GetClipArea(SvgNode use, SvgNode symbol, State state)
    {
        if (symbol.Get("overflow") is "visible" or "auto")
            return null;
        // An svg without a size of its own fills the parent, so there is nothing to cut off.
        bool hasSize = state.UseWidth is not null || state.UseHeight is not null || (use.Has("width") && use.Has("height"));
        if (use.Name == "svg" && !hasSize)
            return null;
        (double width, double height) = GetSize(use, state);
        var area = new RectD(GetLength(use, "x", state), GetLength(use, "y", state), width, height);
        return area.HasArea() ? area : null;
    }

    private static Matrix3x2D? GetViewTransform(SvgNode node, SvgNode linked, State state)
    {
        (double width, double height) = GetSize(node, state);
        return width > 0 && height > 0 && linked.ViewBox is { } view ? view.FitInto(width, height) : null;
    }
}
