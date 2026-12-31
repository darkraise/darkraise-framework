// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/clippath.rs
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
    // The clips and masks that are the same for every element that names them.
    private readonly Dictionary<SvgNode, SvgClip> _clips = [];
    private readonly Dictionary<SvgNode, SvgMask> _masks = [];

    private SvgClip? GetClip(SvgNode node, State state, RectD? box)
    {
        if (node.Name != "clipPath")
            return null;
        Matrix3x2D transform = Matrix3x2D.Identity;
        if (node.Get("transform") is { } text)
        {
            if (SvgTransforms.Parse(text) is not { } matrix || !SvgTransforms.IsValid(matrix))
                return null;
            transform = GetTransform(node, "transform", state);
        }

        bool isRelative = IsBoxRelative(node.Get("clipPathUnits"), false);
        if (!isRelative && _clips.TryGetValue(node, out SvgClip? known))
            return known;
        if (isRelative)
        {
            if (box is not { } bounds)
                return null;
            transform *= SvgBoxes.UnitTo(bounds);
        }

        Enter();
        _open.Add(node);
        SvgClip? clip = null,
            inner = null;
        bool hasInner = TryGetReference(node, "clip-path", out SvgNode? link);
        if (!hasInner || (inner = GetClip(link!, state, box)) is not null)
        {
            var root = new SvgGroup();
            AddClipChildren(node, state with { IsInClip = true }, root);
            if (root.Children.Count > 0)
            {
                root.Measure();
                clip = new SvgClip(root, transform, inner);
            }
        }

        _open.Remove(node);
        _depth--;
        if (clip is not null && !isRelative)
            _clips[node] = clip;
        return clip;
    }

    private SvgMask? GetMask(SvgNode node, State state, RectD? box)
    {
        if (node.Name != "mask")
            return null;
        bool isRelative = IsBoxRelative(node.Get("maskUnits"), true),
            isContentRelative = IsBoxRelative(node.Get("maskContentUnits"), false),
            isShared = !isRelative && !isContentRelative;
        if (isShared && _masks.TryGetValue(node, out SvgMask? known))
            return known;
        SvgLength corner = SvgLength.Percent(-10),
            size = SvgLength.Percent(120);
        var area = new RectD(
            GetLength(node, "x", isRelative, state, corner),
            GetLength(node, "y", isRelative, state, corner),
            GetLength(node, "width", isRelative, state, size),
            GetLength(node, "height", isRelative, state, size)
        );
        if (!area.HasArea())
            return null;
        if (isRelative)
        {
            // Without a box the mask lets nothing through.
            if (box is not { } bounds)
                return new SvgMask(new SvgGroup(), area, MaskKind.Luminosity, null);
            area = WithinUnit(area, bounds);
        }

        if (isContentRelative && box is null)
            return null;
        Enter();
        _open.Add(node);
        SvgMask? mask = null,
            inner = null;
        bool hasInner = TryGetReference(node, "mask", out SvgNode? link);
        if (!hasInner || (inner = GetMask(link!, state, box)) is not null)
        {
            var root = new SvgGroup();
            if (isContentRelative)
            {
                Matrix3x2D place = SvgBoxes.UnitTo(box!.Value);
                root = new SvgGroup { Transform = place, RootTransform = place };
            }

            AddChildren(node, state, root);
            if (root.Children.Count > 0)
            {
                root.Measure();
                mask = new SvgMask(root, area, node.Get("mask-type") == "alpha" ? MaskKind.Alpha : MaskKind.Luminosity, inner);
            }
        }

        _open.Remove(node);
        _depth--;
        if (mask is not null && isShared)
            _masks[node] = mask;
        return mask;
    }
}
