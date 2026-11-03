namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim.Render;

/// <summary>X, Y is the bounds centre and Width, Height its size, in model units at scale 1.</summary>
public sealed record FrameBoundsResult(float X, float Y, float Width, float Height, IReadOnlyList<int> UnresolvedElements);

public static class AnimFrameBounds
{
    /// <summary>The union of every resolved element's symbol geometry; ignores z and hide sets and never changes the frame.</summary>
    public static FrameBoundsResult Measure(AnimFrame frame, IAnimSymbolSource symbols)
    {
        var unresolved = new List<int>();
        float left = float.MaxValue,
            top = float.MaxValue,
            right = float.MinValue,
            bottom = float.MinValue;
        bool any = false;
        for (int e = 0; e < frame.Elements.Count; e++)
        {
            var el = frame.Elements[e];
            if (symbols.Resolve(el.SymbolHash) is not { } resolved)
            {
                unresolved.Add(e);
                continue;
            }
            // In long, so a symbol frame ending at uint.MaxValue cannot wrap to cover nothing.
            var covering = resolved.Symbol.Frames.FirstOrDefault(f =>
                f.FrameNumber <= el.SymbolFrame && el.SymbolFrame <= (long)f.FrameNumber + Math.Max(f.Duration, 1u) - 1
            );
            if (covering is null)
            {
                unresolved.Add(e);
                continue;
            }
            var verts = resolved.Build.Vertices;
            long start = covering.VertexStart,
                end = Math.Min(verts.Count, start + covering.VertexCount);
            // Whole triangles only, as the compositor draws them.
            for (long v = start; v + 2 < end; v += 3)
            {
                for (long k = v; k < v + 3; k++)
                {
                    var p = verts[(int)k];
                    float x = el.A * p.X + el.C * p.Y + el.Tx,
                        y = el.B * p.X + el.D * p.Y + el.Ty;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                    any = true;
                }
            }
        }
        return any
            ? new((left + right) / 2, (top + bottom) / 2, right - left, bottom - top, unresolved)
            : new(0, 0, 0, 0, unresolved);
    }

    /// <summary>Element i of n gets z = i / n · 10 − 5 (spec R2), the value Klei's exporter writes.</summary>
    public static void ApplyKleiZ(AnimFrame frame)
    {
        int n = frame.Elements.Count;
        for (int i = 0; i < n; i++)
            frame.Elements[i] = frame.Elements[i] with { Z = (float)((double)i / n * 10.0 - 5.0) };
    }

    /// <summary>
    /// Stores the measured box and returns the number of unresolved elements. An empty frame always becomes zero; a
    /// frame without <paramref name="symbols"/> keeps its box. A partly resolved frame keeps its stored box unless
    /// <paramref name="keepStoredWhenUnresolved"/> is false, when the resolved union replaces it.
    /// </summary>
    internal static int Refresh(AnimFrame frame, IAnimSymbolSource? symbols, bool keepStoredWhenUnresolved)
    {
        if (frame.Elements.Count == 0)
        {
            (frame.X, frame.Y, frame.Width, frame.Height) = (0, 0, 0, 0);
            return 0;
        }
        if (symbols is null)
            return 0;
        var r = Measure(frame, symbols);
        int unresolved = r.UnresolvedElements.Count;
        if (unresolved == 0 || (!keepStoredWhenUnresolved && unresolved < frame.Elements.Count))
            (frame.X, frame.Y, frame.Width, frame.Height) = (r.X, r.Y, r.Width, r.Height);
        return unresolved;
    }
}
