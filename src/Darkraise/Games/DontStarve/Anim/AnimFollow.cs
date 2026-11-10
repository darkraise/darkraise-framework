namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim.Render;

/// <summary>How a target frame picks its child frame when the two animations differ in length.</summary>
public enum FollowLength
{
    /// <summary>Target frame i uses child frame i; frames past the child's end get nothing.</summary>
    Keep,

    /// <summary>Target frame i uses child frame i modulo the child's length.</summary>
    LoopChild,

    /// <summary>The child's frames are spread evenly over the target's.</summary>
    StretchChild,
}

public sealed record FollowOptions(
    Animation Child,
    uint AnchorSymbol,
    uint? AnchorLayer,
    bool InheritPosition,
    bool InheritRotation,
    bool InheritScale,
    float OffsetX,
    float OffsetY,
    bool InFront,
    FollowLength Length
);

/// <summary><paramref name="Unresolved"/> counts added elements whose symbol the source does not resolve, 0 without a source.</summary>
public sealed record FollowResult(int ElementsAdded, int FramesTouched, int Unresolved, bool DegenerateAnchor);

/// <summary>Bakes a child animation onto an anchor element of a target animation (spec R7).</summary>
public static class AnimFollow
{
    /// <summary>
    /// Adds every child element as anchor · offset · child to each target frame that has an anchor. Returns null and
    /// changes nothing when the child is the target, either has no frames, or the child is not in <paramref name="f"/>.
    /// </summary>
    public static FollowResult? Run(AnimFile f, Animation target, FollowOptions o, IAnimSymbolSource? symbols)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(o);
        var child = o.Child;
        if (
            ReferenceEquals(child, target)
            || target.Frames.Count == 0
            || child.Frames.Count == 0
            || !f.Animations.Any(a => ReferenceEquals(a, child))
        )
            return null;

        var offset = AnimAffine.Translation(o.OffsetX, o.OffsetY);
        int added = 0,
            touched = 0,
            unresolved = 0;
        bool degenerate = false;
        for (int i = 0; i < target.Frames.Count; i++)
        {
            int c = ChildFrameFor(i, target.Frames.Count, child.Frames.Count, o.Length);
            if (c < 0 || child.Frames[c].Elements.Count == 0)
                continue;
            var frame = target.Frames[i];
            int anchorIndex = frame.Elements.FindIndex(e =>
                e.SymbolHash == o.AnchorSymbol && (o.AnchorLayer is not { } layer || e.LayerHash == layer)
            );
            if (anchorIndex < 0)
                continue;

            var anchor = AnchorMatrix(frame.Elements[anchorIndex], o, ref degenerate);
            var op = offset.Then(anchor);
            var block = child.Frames[c].Elements.Select(e => AnimMatrix.Apply(e, op)).ToList();
            frame.Elements.InsertRange(o.InFront ? anchorIndex : anchorIndex + 1, block);

            added += block.Count;
            touched++;
            if (symbols is not null)
                unresolved += block.Count(e => symbols.Resolve(e.SymbolHash) is null);

            AnimFrameBounds.ApplyKleiZ(frame);
            if (symbols is not null)
            {
                var bounds = AnimFrameBounds.Measure(frame, symbols);
                if (bounds.UnresolvedElements.Count == 0)
                    (frame.X, frame.Y, frame.Width, frame.Height) = (bounds.X, bounds.Y, bounds.Width, bounds.Height);
            }
        }
        return new FollowResult(added, touched, unresolved, degenerate);
    }

    /// <summary>The child frame index for target frame <paramref name="i"/>, or −1 when it gets none.</summary>
    private static int ChildFrameFor(int i, int targetCount, int childCount, FollowLength length) =>
        length switch
        {
            FollowLength.Keep => i < childCount ? i : -1,
            FollowLength.LoopChild => i % childCount,
            FollowLength.StretchChild => (int)((long)i * childCount / targetCount),
            _ => throw new ArgumentOutOfRangeException(nameof(length), length, "Unknown follow length mode."),
        };

    /// <summary>The anchor's matrix with the components whose inherit toggle is off reset; skew follows the scale toggle.</summary>
    private static AnimAffine AnchorMatrix(AnimElement anchor, FollowOptions o, ref bool degenerate)
    {
        if (AnimMatrix.Decompose(anchor.A, anchor.B, anchor.C, anchor.D) is not { } split)
        {
            degenerate = true;
            return new AnimAffine(anchor.A, anchor.B, anchor.C, anchor.D, anchor.Tx, anchor.Ty);
        }
        var kept = new AnimDecomposition(
            o.InheritRotation ? split.RotationDegrees : 0,
            o.InheritScale ? split.ScaleX : 1,
            o.InheritScale ? split.ScaleY : 1,
            o.InheritScale ? split.SkewDegrees : 0
        );
        var (a, b, c, d) = AnimMatrix.Compose(kept);
        return o.InheritPosition ? new AnimAffine(a, b, c, d, anchor.Tx, anchor.Ty) : new AnimAffine(a, b, c, d, 0, 0);
    }
}
