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
    private readonly Shared<SvgClip> _clips = new();
    private readonly Shared<SvgMask> _masks = new();

    private SvgClip? GetClip(SvgNode node, State state, RectD? box)
    {
        if (node.Name != "clipPath")
            return null;
        bool isRelative = IsBoxRelative(node.Get("clipPathUnits"), false);
        if (!isRelative && _clips.TryGet(node, state, out SvgClip? known))
            return known;
        _work.Charge(node.Length);
        state = state.ForShared();
        if (node.Has("transform") && !(ParseTransform(node, "transform") is { } matrix && SvgTransforms.IsValid(matrix)))
            return null;
        Matrix3x2D transform = node.Has("transform") ? GetTransform(node, "transform", state) : Matrix3x2D.Identity;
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
                clip = new SvgClip(root, transform, inner) { NeedsBox = isRelative || inner is { NeedsBox: true } };
            }
        }

        _open.Remove(node);
        _depth--;
        if (clip is { NeedsBox: false })
            _clips.Add(node, state, clip);
        return clip;
    }

    private SvgMask? GetMask(SvgNode node, State state, RectD? box)
    {
        if (node.Name != "mask")
            return null;
        bool isRelative = IsBoxRelative(node.Get("maskUnits"), true),
            isContentRelative = IsBoxRelative(node.Get("maskContentUnits"), false),
            needsBox = isRelative || isContentRelative;
        if (!needsBox && _masks.TryGet(node, state, out SvgMask? known))
            return known;
        _work.Charge(node.Length);
        state = state.ForShared();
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
                return new SvgMask(new SvgGroup(), area, MaskKind.Luminosity, null) { NeedsBox = true };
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
                MaskKind kind = node.Get("mask-type") == "alpha" ? MaskKind.Alpha : MaskKind.Luminosity;
                mask = new SvgMask(root, area, kind, inner) { NeedsBox = needsBox || inner is { NeedsBox: true } };
            }
        }

        _open.Remove(node);
        _depth--;
        if (mask is { NeedsBox: false })
            _masks.Add(node, state, mask);
        return mask;
    }
}
