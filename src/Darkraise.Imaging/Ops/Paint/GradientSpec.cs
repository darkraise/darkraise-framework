using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint;

// The gradient color/geometry model (FR-TOOL-06, doc 05 §Bucket fill & gradient). Owned here in Stage 4;
// Stage 8's bucket/gradient tool consumes these exact types (and produces its own GradientDescriptor).
// Color split from geometry: GradientSpec carries the stops, GradientPlacement the geometry + render flags.
public enum GradientShape
{
    Linear,
    Radial,
}

// Document = Start/End are absolute document points; BoundsRelative = Start/End are 0..1 fractions of the
// target bounds (so a re-edited or resized shape/fill re-renders correctly). Doc 05 §Bucket fill & gradient.
public enum GradientUnits
{
    Document,
    BoundsRelative,
}

// A color stop at Position (0..1). Midpoint (0..1, default 0.5) is the skew toward the NEXT stop: the 50%
// color lands at Midpoint of the segment (Photoshop midpoint semantics).
public readonly record struct ColorStop(float Position, ColorRgba Color, float Midpoint);

// An opacity stop at Position (0..1); Alpha in 0..1. Midpoint skews toward the next opacity stop.
public readonly record struct AlphaStop(float Position, float Alpha, float Midpoint);

// Independent color and alpha stop lists; interpolation is linear in the working space at >=16-bit
// precision (doc 05). The two tracks are combined multiplicatively at evaluation.
public sealed record GradientSpec(
    ImmutableArray<ColorStop> ColorStops,
    ImmutableArray<AlphaStop> AlphaStops
);

// Gradient geometry + render options. Dither travels with the placement so every re-render of a stored
// gradient reproduces the same banding decision. Scale stretches the ramp (default 1); Reverse flips it.
public sealed record GradientPlacement
{
    public GradientShape Shape { get; init; }
    public PointD Start { get; init; }
    public PointD End { get; init; }
    public GradientUnits Units { get; init; }
    public bool Reverse { get; init; }
    public float Scale { get; init; } = 1f;
    public bool Dither { get; init; }
}

// Renders a gradient into `target` over `bounds`. A gradient render is a pure function of
// (GradientSpec, GradientPlacement, bounds): identical inputs => identical straight-RGBA pixels. Color
// interpolation is integer 16-bit; the ±0.5-LSB hash dither applies only when the target is 8-bit and the
// placement requests it (16-bit output is never dithered). Serial, integer end-to-end for Debug/Release
// bit-parity of golden-feeding pixels (doc 05 dithering + determinism canon).
public static class GradientRenderer
{
    public static void Render(
        GradientSpec spec,
        GradientPlacement placement,
        RectD bounds,
        SurfaceWriter target
    )
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(target);

        int x0 = (int)Math.Floor(bounds.X);
        int y0 = (int)Math.Floor(bounds.Y);
        int x1 = (int)Math.Ceiling(bounds.X + bounds.Width);
        int y1 = (int)Math.Ceiling(bounds.Y + bounds.Height);
        if (x1 <= x0 || y1 <= y0)
            return;
        var region = new RectI(x0, y0, x1 - x0, y1 - y0);

        var sampler = new GradientSampler(spec, placement, bounds);
        bool wide = target.Format.Depth == PixelDepth.Unorm16;
        bool dither = placement.Dither && !wide;
        const int ts = TileFormat.TileSize;

        foreach (var tile in TileMath.TilesCovering(region))
        {
            var span = target.GetTileSpan(tile);
            var span16 = wide ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            int tileX0 = tile.X * ts;
            int tileY0 = tile.Y * ts;
            int px0 = Math.Max(region.X, tileX0);
            int px1 = Math.Min(region.Right, tileX0 + ts);
            int py0 = Math.Max(region.Y, tileY0);
            int py1 = Math.Min(region.Bottom, tileY0 + ts);
            for (int y = py0; y < py1; y++)
            for (int x = px0; x < px1; x++)
            {
                sampler.Sample16(
                    x + 0.5,
                    y + 0.5,
                    out int r16,
                    out int g16,
                    out int b16,
                    out int a16
                );
                int i = (y - tileY0) * ts + (x - tileX0);
                if (wide)
                {
                    span16[i * 4] = (ushort)b16;
                    span16[i * 4 + 1] = (ushort)g16;
                    span16[i * 4 + 2] = (ushort)r16;
                    span16[i * 4 + 3] = (ushort)a16;
                }
                else
                {
                    span[i * 4] = GradientMath.Quantize8(b16, x, y, 2, dither);
                    span[i * 4 + 1] = GradientMath.Quantize8(g16, x, y, 1, dither);
                    span[i * 4 + 2] = GradientMath.Quantize8(r16, x, y, 0, dither);
                    span[i * 4 + 3] = GradientMath.Quantize8(a16, x, y, 3, dither);
                }
            }
        }
    }
}

/// <summary>
/// The colour a gradient shows at a fraction along its own axis — what a swatch, or the stop editor's
/// ramp, should paint.
///
/// <para>Public purely so the app can preview a gradient without a document. It goes through the SAME
/// <see cref="GradientSampler"/> the renderer uses, which is the point: a preview computed by its own
/// interpolation would drift from the result at exactly the places that matter, the midpoint skew and
/// the independent alpha track.</para>
/// </summary>
public static class GradientPreview
{
    public static ColorRgba SampleAt(GradientSpec spec, double position)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var sampler = new GradientSampler(
            spec,
            new GradientPlacement
            {
                Shape = GradientShape.Linear,
                Start = new PointD(0, 0),
                End = new PointD(1, 0),
                Units = GradientUnits.Document,
            },
            new RectD(0, 0, 1, 1)
        );
        sampler.Sample16(
            Math.Clamp(position, 0.0, 1.0),
            0.5,
            out int r,
            out int g,
            out int b,
            out int a
        );
        return new ColorRgba((byte)(r / 257), (byte)(g / 257), (byte)(b / 257), (byte)(a / 257));
    }
}

// Evaluates a gradient to a straight 16-bit RGBA sample at a document-space point. Both the standalone
// GradientRenderer and the shape-fill path sample through this so their color math is identical.
internal sealed class GradientSampler : IFillSource
{
    private readonly GradientShape _shape;
    private readonly double _sx,
        _sy; // resolved axis start (document space)
    private readonly double _ax,
        _ay; // axis vector (end - start)
    private readonly double _len2; // |axis|^2 (linear) / radius^2 (radial)
    private readonly double _radius;
    private readonly bool _reverse;
    private readonly double _invScale;

    private readonly float[] _cPos;
    private readonly int[] _cR,
        _cG,
        _cB,
        _cA;
    private readonly float[] _cMid;
    private readonly float[] _aPos;
    private readonly int[] _aVal;
    private readonly float[] _aMid;

    public GradientSampler(GradientSpec spec, GradientPlacement placement, RectD bounds)
    {
        _shape = placement.Shape;
        (double startX, double startY, double endX, double endY) = ResolveAxis(placement, bounds);
        _sx = startX;
        _sy = startY;
        _ax = endX - startX;
        _ay = endY - startY;
        _radius = Math.Sqrt(_ax * _ax + _ay * _ay);
        _len2 = _ax * _ax + _ay * _ay;
        _reverse = placement.Reverse;
        _invScale = placement.Scale <= 0 ? 1.0 : 1.0 / placement.Scale;

        BuildColorTrack(spec.ColorStops, out _cPos, out _cR, out _cG, out _cB, out _cA, out _cMid);
        BuildAlphaTrack(spec.AlphaStops, out _aPos, out _aVal, out _aMid);
    }

    public void Sample16(double px, double py, out int r16, out int g16, out int b16, out int a16)
    {
        double t = Parameter(px, py);
        EvalColor(t, out r16, out g16, out b16, out int aColor);
        int aTrack = EvalAlpha(t);
        a16 = (int)(((long)aColor * aTrack + 32767) / 65535);
    }

    private double Parameter(double px, double py)
    {
        double t;
        if (_shape == GradientShape.Linear)
        {
            t = _len2 <= 1e-12 ? 0.0 : ((px - _sx) * _ax + (py - _sy) * _ay) / _len2;
        }
        else
        {
            double dx = px - _sx,
                dy = py - _sy;
            t = _radius <= 1e-12 ? 1.0 : Math.Sqrt(dx * dx + dy * dy) / _radius;
        }
        t *= _invScale;
        if (t < 0)
            t = 0;
        else if (t > 1)
            t = 1;
        return _reverse ? 1.0 - t : t;
    }

    private void EvalColor(double t, out int r, out int g, out int b, out int a)
    {
        int n = _cPos.Length;
        if (n == 0)
        {
            r = g = b = 0;
            a = 65535;
            return;
        }
        if (n == 1 || t <= _cPos[0])
        {
            r = _cR[0];
            g = _cG[0];
            b = _cB[0];
            a = _cA[0];
            return;
        }
        if (t >= _cPos[n - 1])
        {
            r = _cR[n - 1];
            g = _cG[n - 1];
            b = _cB[n - 1];
            a = _cA[n - 1];
            return;
        }
        int i = 0;
        while (i < n - 1 && t >= _cPos[i + 1])
            i++;
        int w = SegmentWeight(t, _cPos[i], _cPos[i + 1], _cMid[i]);
        r = Lerp16(_cR[i], _cR[i + 1], w);
        g = Lerp16(_cG[i], _cG[i + 1], w);
        b = Lerp16(_cB[i], _cB[i + 1], w);
        a = Lerp16(_cA[i], _cA[i + 1], w);
    }

    private int EvalAlpha(double t)
    {
        int n = _aPos.Length;
        if (n == 0)
            return 65535;
        if (n == 1 || t <= _aPos[0])
            return _aVal[0];
        if (t >= _aPos[n - 1])
            return _aVal[n - 1];
        int i = 0;
        while (i < n - 1 && t >= _aPos[i + 1])
            i++;
        int w = SegmentWeight(t, _aPos[i], _aPos[i + 1], _aMid[i]);
        return Lerp16(_aVal[i], _aVal[i + 1], w);
    }

    // Local position within [p0,p1] remapped by the midpoint skew, returned as a 0..65536 fixed-point
    // weight. midpoint m maps local==m to weight 0.5 (Photoshop midpoint).
    private static int SegmentWeight(double t, float p0, float p1, float mid)
    {
        double span = p1 - p0;
        double local = span <= 1e-9 ? 0.0 : (t - p0) / span;
        double m = Math.Clamp(mid <= 0 ? 0.5 : mid, 0.001, 0.999);
        double remapped = local <= m ? 0.5 * (local / m) : 0.5 + 0.5 * ((local - m) / (1.0 - m));
        int w = (int)(remapped * 65536.0 + 0.5);
        return w < 0 ? 0 : (w > 65536 ? 65536 : w);
    }

    private static int Lerp16(int a, int b, int w) =>
        (int)(((long)a * (65536 - w) + (long)b * w + 32768) >> 16);

    private static (double, double, double, double) ResolveAxis(GradientPlacement p, RectD bounds)
    {
        if (p.Units == GradientUnits.Document)
            return (p.Start.X, p.Start.Y, p.End.X, p.End.Y);
        return (
            bounds.X + p.Start.X * bounds.Width,
            bounds.Y + p.Start.Y * bounds.Height,
            bounds.X + p.End.X * bounds.Width,
            bounds.Y + p.End.Y * bounds.Height
        );
    }

    private static void BuildColorTrack(
        ImmutableArray<ColorStop> stops,
        out float[] pos,
        out int[] r,
        out int[] g,
        out int[] b,
        out int[] a,
        out float[] mid
    )
    {
        int n = stops.IsDefaultOrEmpty ? 0 : stops.Length;
        var sorted = new ColorStop[n];
        for (int k = 0; k < n; k++)
            sorted[k] = stops[k];
        Array.Sort(sorted, static (x, y) => x.Position.CompareTo(y.Position));
        pos = new float[n];
        r = new int[n];
        g = new int[n];
        b = new int[n];
        a = new int[n];
        mid = new float[n];
        for (int k = 0; k < n; k++)
        {
            pos[k] = sorted[k].Position;
            r[k] = sorted[k].Color.R * 257;
            g[k] = sorted[k].Color.G * 257;
            b[k] = sorted[k].Color.B * 257;
            a[k] = sorted[k].Color.A * 257;
            mid[k] = sorted[k].Midpoint;
        }
    }

    private static void BuildAlphaTrack(
        ImmutableArray<AlphaStop> stops,
        out float[] pos,
        out int[] val,
        out float[] mid
    )
    {
        int n = stops.IsDefaultOrEmpty ? 0 : stops.Length;
        var sorted = new AlphaStop[n];
        for (int k = 0; k < n; k++)
            sorted[k] = stops[k];
        Array.Sort(sorted, static (x, y) => x.Position.CompareTo(y.Position));
        pos = new float[n];
        val = new int[n];
        mid = new float[n];
        for (int k = 0; k < n; k++)
        {
            pos[k] = sorted[k].Position;
            val[k] = (int)Math.Round(Math.Clamp(sorted[k].Alpha, 0f, 1f) * 65535f);
            mid[k] = sorted[k].Midpoint;
        }
    }
}

// Integer 8-bit quantization with deterministic ±0.5-LSB hash dither (doc 05: same hash(x,y,seed) family
// as Dissolve; reproducible for golden tests). No floats: cross-config bit-parity is guaranteed.
internal static class GradientMath
{
    public static byte Quantize8(int v16, int x, int y, int channel, bool dither)
    {
        if (v16 <= 0)
            return 0;
        if (v16 >= 65535)
            return 255;
        int num = v16 * 255;
        int base8 = num / 65535;
        int rem = num - base8 * 65535; // 0..65534, the sub-LSB fraction
        int up;
        if (dither)
        {
            uint h = Hash(x, y, channel) & 0xFFFF; // 0..65535
            up = rem > h ? 1 : 0;
        }
        else
        {
            up = rem * 2 >= 65535 ? 1 : 0; // round to nearest
        }
        int r = base8 + up;
        return (byte)(r > 255 ? 255 : r);
    }

    // Deterministic per-pixel, per-channel hash in [0, 2^32). Pure integer bit-mixing (FNV-1a seed then an
    // avalanche finalizer) so Debug and Release agree bit-for-bit.
    private static uint Hash(int x, int y, int channel)
    {
        uint h = 2166136261u;
        h = (h ^ (uint)x) * 16777619u;
        h = (h ^ (uint)y) * 16777619u;
        h = (h ^ (uint)channel) * 16777619u;
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        h *= 0x297A2D39u;
        h ^= h >> 15;
        return h;
    }
}
