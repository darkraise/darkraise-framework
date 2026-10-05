using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Vector;

internal enum FillRule
{
    NonZero,
    EvenOdd,
}

// Directed edge; the winding sign follows A->B (downward = +1, upward = -1).
internal readonly record struct Edge(PointD A, PointD B);

// Analytic-coverage scanline rasterizer (doc 07 §Vector rasterization). Signed-area cell accumulation
// (FreeType-smooth / stb_truetype class): per scanline each edge deposits signed sub-pixel *area* into the
// cell it crosses and signed *cover* into the cell to its right; a left-to-right prefix sum over cover plus
// the local area yields exact coverage under both winding rules — no supersampling. This duplicates the
// core of Selections/CellRasterizer, which is nonzero-only, MaskSurface-bound, and canvas-wide; this one
// targets a caller-owned region-local coverage buffer and adds the even-odd rule. Final-review unification
// candidate (the shared deposit math), left independent so S4's proven selection path is not disturbed.
internal static class ScanlineRasterizer
{
    // Fills `coverage` (length region.Width*region.Height, region-local, caller-cleared) with 0..255
    // analytic coverage of `edges` (absolute device coordinates) under `rule`.
    public static void Rasterize(List<Edge> edges, RectI region, FillRule rule, byte[] coverage)
    {
        int rw = region.Width,
            rh = region.Height;
        if (edges.Count == 0 || rw <= 0 || rh <= 0)
            return;
        int rx = region.X,
            ry = region.Y;

        double loY = double.MaxValue,
            hiY = double.MinValue,
            loX = double.MaxValue,
            hiX = double.MinValue;
        foreach (var e in edges)
        {
            loY = Math.Min(loY, Math.Min(e.A.Y, e.B.Y));
            hiY = Math.Max(hiY, Math.Max(e.A.Y, e.B.Y));
            loX = Math.Min(loX, Math.Min(e.A.X, e.B.X));
            hiX = Math.Max(hiX, Math.Max(e.A.X, e.B.X));
        }
        int y0 = Math.Max(ry, (int)Math.Floor(loY));
        int y1 = Math.Min(region.Bottom, (int)Math.Ceiling(hiY));
        int x1 = Math.Min(region.Right, (int)Math.Ceiling(hiX));
        if (y1 <= y0)
            return;
        int colHi = Math.Min(rw, x1 - rx);
        if (colHi <= 0)
            return;

        var area = new float[rw + 1];
        var cover = new float[rw + 1];
        for (int y = y0; y < y1; y++)
        {
            Array.Clear(area);
            Array.Clear(cover);
            foreach (var e in edges)
                DepositCell(e, y, area, cover, rw, rx);

            float acc = 0f;
            int rowBase = (y - ry) * rw;
            for (int lx = 0; lx < colHi; lx++)
            {
                acc += cover[lx]; // winding integral up to this cell
                float c = Coverage(acc + area[lx], rule);
                if (c > 0f)
                    coverage[rowBase + lx] = (byte)MathF.Round(c * 255f);
            }
        }
    }

    private static float Coverage(float w, FillRule rule)
    {
        if (rule == FillRule.NonZero)
            return Math.Min(Math.Abs(w), 1f);
        // Even-odd: fold the running winding into a triangle wave on [0,1].
        float a = w % 2f;
        if (a < 0f)
            a += 2f;
        float c = a > 1f ? 2f - a : a;
        return c < 0f ? 0f : (c > 1f ? 1f : c);
    }

    // Distribute one edge's crossing of scanline strip [y, y+1) into region-local per-cell area/cover.
    private static void DepositCell(Edge e, int y, float[] area, float[] cover, int width, int rx)
    {
        double ay = e.A.Y,
            by = e.B.Y;
        if (ay == by)
            return; // horizontal edge carries no winding

        double dir,
            topX,
            topY,
            botX,
            botY;
        if (ay < by)
        {
            dir = 1.0;
            topX = e.A.X - rx;
            topY = ay;
            botX = e.B.X - rx;
            botY = by;
        }
        else
        {
            dir = -1.0;
            topX = e.B.X - rx;
            topY = by;
            botX = e.A.X - rx;
            botY = ay;
        }

        double segTop = Math.Max(topY, y);
        double segBot = Math.Min(botY, y + 1);
        if (segBot <= segTop)
            return;

        double dxdy = (botX - topX) / (botY - topY);
        double xEnter = topX + ((segTop - topY) * dxdy);
        double xExit = topX + ((segBot - topY) * dxdy);
        double d = dir * (segBot - segTop);

        double xL = Math.Min(xEnter, xExit),
            xR = Math.Max(xEnter, xExit);
        if (xR - xL < 1e-9)
        {
            DepositSpan(area, cover, width, (int)Math.Floor(xL), d, xL);
            return;
        }

        double totalSpan = xR - xL;
        int c0 = (int)Math.Floor(xL),
            c1 = (int)Math.Ceiling(xR);
        double xa = xL;
        for (int c = c0; c < c1; c++)
        {
            double xb = Math.Min(xR, c + 1);
            double dsub = d * ((xb - xa) / totalSpan);
            double xm = 0.5 * (xa + xb);
            DepositSpan(area, cover, width, c, dsub, xm);
            xa = xb;
        }
    }

    private static void DepositSpan(
        float[] area,
        float[] cover,
        int width,
        int cell,
        double dsub,
        double xm
    )
    {
        if (cell >= width)
            return; // off the right edge: no on-region cell lies to its right
        if (cell < 0)
        {
            cover[0] += (float)dsub; // off the left edge: full cover to every on-region cell
            return;
        }
        area[cell] += (float)(dsub * (cell + 1 - xm)); // trapezoid inside the crossing cell
        cover[cell + 1] += (float)dsub; // full cover carried to cells further right
    }
}
