namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim.Render;

/// <summary>Generates in-between frames from two frames of an animation (spec R5).</summary>
public static class AnimInterpolate
{
    /// <summary>
    /// Replaces the frames strictly between <paramref name="a"/> and <paramref name="b"/> with <paramref name="n"/>
    /// generated frames; frames a and b stay as they are. Returns null when applied or the refusal text.
    /// </summary>
    public static string? Run(Animation v, int a, int b, int n, IAnimSymbolSource? symbols)
    {
        ArgumentNullException.ThrowIfNull(v);
        if (n < 1)
            throw new ArgumentOutOfRangeException(nameof(n), n, "Interpolation generates at least one frame.");
        if (a < 0 || b >= v.Frames.Count || a >= b)
            return "Select two frames to interpolate between.";

        var frameA = v.Frames[a];
        var frameB = v.Frames[b];
        var pairs = AnimEditing.PairByOccurrence(frameA, frameB);
        var partnerOfA = pairs.ToDictionary(p => p.Left, p => p.Right);
        var partnerOfB = pairs.ToDictionary(p => p.Right, p => p.Left);

        var generated = new AnimFrame[n];
        for (int j = 1; j <= n; j++)
        {
            double t = (double)j / (n + 1);
            bool fromA = t < 0.5;
            var frame = AnimEditing.CloneFrame(fromA ? frameA : frameB);
            frame.Events.Clear();
            for (int e = 0; e < frame.Elements.Count; e++)
            {
                int left,
                    right;
                if (fromA)
                {
                    if (!partnerOfA.TryGetValue(e, out right))
                        continue;
                    left = e;
                }
                else
                {
                    if (!partnerOfB.TryGetValue(e, out left))
                        continue;
                    right = e;
                }
                frame.Elements[e] = Blend(frame.Elements[e], frameA.Elements[left], frameB.Elements[right], t);
            }
            frame.X = (float)Lerp(frameA.X, frameB.X, t);
            frame.Y = (float)Lerp(frameA.Y, frameB.Y, t);
            frame.Width = (float)Lerp(frameA.Width, frameB.Width, t);
            frame.Height = (float)Lerp(frameA.Height, frameB.Height, t);
            AnimFrameBounds.Refresh(frame, symbols, keepStoredWhenUnresolved: false);
            AnimFrameBounds.ApplyKleiZ(frame);
            generated[j - 1] = frame;
        }

        v.Frames.RemoveRange(a + 1, b - a - 1);
        v.Frames.InsertRange(a + 1, generated);
        return null;
    }

    /// <summary><paramref name="source"/> with its matrix and position taken from the pair at <paramref name="t"/>.</summary>
    private static AnimElement Blend(AnimElement source, AnimElement from, AnimElement to, double t)
    {
        float ma,
            mb,
            mc,
            md;
        if (
            AnimMatrix.Decompose(from.A, from.B, from.C, from.D) is { } p
            && AnimMatrix.Decompose(to.A, to.B, to.C, to.D) is { } q
        )
        {
            double turn = WrapDegrees((double)q.RotationDegrees - p.RotationDegrees);
            (ma, mb, mc, md) = AnimMatrix.Compose(
                new AnimDecomposition(
                    (float)(p.RotationDegrees + t * turn),
                    (float)Lerp(p.ScaleX, q.ScaleX, t),
                    (float)Lerp(p.ScaleY, q.ScaleY, t),
                    (float)Lerp(p.SkewDegrees, q.SkewDegrees, t)
                )
            );
        }
        else
        {
            ma = (float)Lerp(from.A, to.A, t);
            mb = (float)Lerp(from.B, to.B, t);
            mc = (float)Lerp(from.C, to.C, t);
            md = (float)Lerp(from.D, to.D, t);
        }
        return source with
        {
            A = ma,
            B = mb,
            C = mc,
            D = md,
            Tx = (float)Lerp(from.Tx, to.Tx, t),
            Ty = (float)Lerp(from.Ty, to.Ty, t),
        };
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;

    /// <summary>The angle brought into (−180, 180], so an exact half turn stays +180.</summary>
    private static double WrapDegrees(double degrees)
    {
        double d = degrees % 360.0;
        if (d > 180.0)
            d -= 360.0;
        else if (d <= -180.0)
            d += 360.0;
        return d;
    }
}
