// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/cmsintrp.c
// Version: Little CMS 2.19.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// One lookup-table tag of a profile (<c>A2B</c> or <c>B2A</c>): its curves and grid as stages over floats in 0..1.
/// </summary>
internal sealed class IccLut
{
    private readonly IccStage[] _stages;
    private readonly IccPipeline _pipeline;

    public IccLut(bool isLut16, IccStage[] stages)
    {
        _stages = stages;
        _pipeline = new IccPipeline(stages);
        IsLut16 = isLut16;
    }

    public int InputChannels => _pipeline.SourceChannels;

    public int OutputChannels => _pipeline.TargetChannels;

    /// <summary>True for a <c>lut16Type</c> tag, whose Lab values use the v2 encoding.</summary>
    public bool IsLut16 { get; }

    /// <summary>
    /// The table's stages. With <paramref name="trilinear"/> a grid of three inputs interpolates trilinearly, as
    /// LittleCMS does when the grid is indexed by Lab.
    /// </summary>
    public IccStage[] Stages(bool trilinear = false) =>
        trilinear ? [.. _stages.Select(s => s is IccGrid grid ? grid.Trilinear() : s)] : _stages;

    public void Interpolate(ReadOnlySpan<float> input, Span<float> output) => _pipeline.Evaluate(input, output, 1);
}

/// <summary>One sampled curve per channel, interpolated linearly between its samples.</summary>
internal sealed class IccTableCurves : IccStage
{
    private readonly float[][] _tables;

    public IccTableCurves(float[][] tables)
    {
        _tables = tables;
    }

    public override int InputChannels => _tables.Length;

    public override int OutputChannels => _tables.Length;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        for (int i = 0; i < _tables.Length; i++)
        {
            float[] table = _tables[i];
            int domain = table.Length - 1;
            float value = IccGrid.Clamp(input[i]);
            if (value == 1f || domain == 0)
            {
                output[i] = table[domain];
                continue;
            }

            value *= domain;
            int cell0 = (int)MathF.Floor(value);
            int cell1 = (int)MathF.Ceiling(value);
            float rest = value - cell0;
            float y0 = table[cell0];
            float y1 = table[cell1];
            output[i] = y0 + ((y1 - y0) * rest);
        }
    }
}

/// <summary>
/// One curve per channel of a <c>lutAToBType</c> or <c>lutBToAType</c> tag, each a <c>curveType</c> or
/// <c>parametricCurveType</c> element.
/// </summary>
internal sealed class IccCurveStage : IccStage
{
    // LittleCMS bounds what a curve returns (cmsgamma.c, EvalSegmentedFn), so an exponent chosen to overflow between
    // the points a curve is checked at cannot put an infinity into the pipeline.
    private const double Bound = 1e22;

    private readonly IccCurve[] _curves;

    public IccCurveStage(IccCurve[] curves)
    {
        _curves = curves;
    }

    public override int InputChannels => _curves.Length;

    public override int OutputChannels => _curves.Length;

    public static IccCurveStage Identity(int channels)
    {
        var curves = new IccCurve[channels];
        Array.Fill(curves, IccCurve.Identity);
        return new IccCurveStage(curves);
    }

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        for (int i = 0; i < _curves.Length; i++)
        {
            double value = _curves[i].Evaluate(input[i]);
            output[i] = double.IsNaN(value) ? 0f : (float)Math.Clamp(value, -Bound, Bound);
        }
    }
}

/// <summary>
/// A grid over three or four inputs. Three inputs interpolate in the tetrahedron LittleCMS picks (Sakamoto's
/// algorithm), in its order of operations; four inputs interpolate linearly along the first between two tetrahedral
/// results over the other three.
/// </summary>
internal sealed class IccGrid : IccStage
{
    private readonly int[] _points;
    private readonly int[] _strides;
    private readonly int _outputs;
    private readonly float[] _table;
    private readonly bool _trilinear;

    /// <param name="points">Grid points per input, each at least 2.</param>
    /// <param name="outputs">Values per grid node.</param>
    /// <param name="table">The nodes in ICC order: the first input varies slowest.</param>
    /// <param name="trilinear">Trilinear instead of tetrahedral interpolation for three inputs.</param>
    public IccGrid(int[] points, int outputs, float[] table, bool trilinear)
    {
        if (points.Length is not (3 or 4))
            throw new ArgumentException("A grid has three or four inputs.", nameof(points));
        long nodes = 1;
        foreach (int count in points)
        {
            if (count < 2)
                throw new ArgumentException("A grid needs two points per input.", nameof(points));
            nodes *= count;
        }
        if (table.Length != nodes * outputs)
            throw new ArgumentException("The table does not hold the grid's nodes.", nameof(table));

        _points = points;
        _outputs = outputs;
        _table = table;
        _trilinear = trilinear;
        _strides = new int[points.Length];
        int stride = outputs;
        for (int i = points.Length - 1; i >= 0; i--)
        {
            _strides[i] = stride;
            stride *= points[i];
        }
    }

    public override int InputChannels => _points.Length;

    public override int OutputChannels => _outputs;

    /// <summary>Grid points per input.</summary>
    public ReadOnlySpan<int> Points => _points;

    public IccGrid Trilinear() => _trilinear ? this : new IccGrid(_points, _outputs, _table, trilinear: true);

    // LittleCMS's fclamp: a NaN and anything below 1e-9 read the first node.
    internal static float Clamp(float value) =>
        value < 1.0e-9f || float.IsNaN(value) ? 0f
        : value > 1f ? 1f
        : value;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        if (_points.Length == 3)
        {
            if (_trilinear)
                Trilinear(input, output);
            else
                Tetrahedral(input, output, 0, 0);
            return;
        }

        float clamped = Clamp(input[0]);
        float pk = clamped * (_points[0] - 1);
        int k0 = (int)MathF.Floor(pk);
        float rest = pk - k0;
        int low = _strides[0] * k0;
        int high = low + (clamped >= 1f ? 0 : _strides[0]);

        Span<float> first = stackalloc float[_outputs];
        Span<float> second = stackalloc float[_outputs];
        Tetrahedral(input[1..], first, low, 1);
        Tetrahedral(input[1..], second, high, 1);
        for (int i = 0; i < _outputs; i++)
            output[i] = first[i] + ((second[i] - first[i]) * rest);
    }

    private void Tetrahedral(ReadOnlySpan<float> input, Span<float> output, int origin, int axis)
    {
        float cx = Clamp(input[0]);
        float cy = Clamp(input[1]);
        float cz = Clamp(input[2]);
        float px = cx * (_points[axis] - 1);
        float py = cy * (_points[axis + 1] - 1);
        float pz = cz * (_points[axis + 2] - 1);
        int x0 = (int)MathF.Floor(px);
        int y0 = (int)MathF.Floor(py);
        int z0 = (int)MathF.Floor(pz);
        float rx = px - x0;
        float ry = py - y0;
        float rz = pz - z0;

        int xLow = origin + (_strides[axis] * x0);
        int xHigh = xLow + (cx >= 1f ? 0 : _strides[axis]);
        int yLow = _strides[axis + 1] * y0;
        int yHigh = yLow + (cy >= 1f ? 0 : _strides[axis + 1]);
        int zLow = _strides[axis + 2] * z0;
        int zHigh = zLow + (cz >= 1f ? 0 : _strides[axis + 2]);

        float[] t = _table;
        for (int channel = 0; channel < _outputs; channel++)
        {
            float c0 = t[xLow + yLow + zLow + channel];
            float c1,
                c2,
                c3;
            if (rx >= ry && ry >= rz)
            {
                c1 = t[xHigh + yLow + zLow + channel] - c0;
                c2 = t[xHigh + yHigh + zLow + channel] - t[xHigh + yLow + zLow + channel];
                c3 = t[xHigh + yHigh + zHigh + channel] - t[xHigh + yHigh + zLow + channel];
            }
            else if (rx >= rz && rz >= ry)
            {
                c1 = t[xHigh + yLow + zLow + channel] - c0;
                c2 = t[xHigh + yHigh + zHigh + channel] - t[xHigh + yLow + zHigh + channel];
                c3 = t[xHigh + yLow + zHigh + channel] - t[xHigh + yLow + zLow + channel];
            }
            else if (rz >= rx && rx >= ry)
            {
                c1 = t[xHigh + yLow + zHigh + channel] - t[xLow + yLow + zHigh + channel];
                c2 = t[xHigh + yHigh + zHigh + channel] - t[xHigh + yLow + zHigh + channel];
                c3 = t[xLow + yLow + zHigh + channel] - c0;
            }
            else if (ry >= rx && rx >= rz)
            {
                c1 = t[xHigh + yHigh + zLow + channel] - t[xLow + yHigh + zLow + channel];
                c2 = t[xLow + yHigh + zLow + channel] - c0;
                c3 = t[xHigh + yHigh + zHigh + channel] - t[xHigh + yHigh + zLow + channel];
            }
            else if (ry >= rz && rz >= rx)
            {
                c1 = t[xHigh + yHigh + zHigh + channel] - t[xLow + yHigh + zHigh + channel];
                c2 = t[xLow + yHigh + zLow + channel] - c0;
                c3 = t[xLow + yHigh + zHigh + channel] - t[xLow + yHigh + zLow + channel];
            }
            else if (rz >= ry && ry >= rx)
            {
                c1 = t[xHigh + yHigh + zHigh + channel] - t[xLow + yHigh + zHigh + channel];
                c2 = t[xLow + yHigh + zHigh + channel] - t[xLow + yLow + zHigh + channel];
                c3 = t[xLow + yLow + zHigh + channel] - c0;
            }
            else
            {
                c1 = c2 = c3 = 0f;
            }

            output[channel] = c0 + (c1 * rx) + (c2 * ry) + (c3 * rz);
        }
    }

    private void Trilinear(ReadOnlySpan<float> input, Span<float> output)
    {
        float cx = Clamp(input[0]);
        float cy = Clamp(input[1]);
        float cz = Clamp(input[2]);
        float px = cx * (_points[0] - 1);
        float py = cy * (_points[1] - 1);
        float pz = cz * (_points[2] - 1);
        int x0 = (int)MathF.Floor(px);
        int y0 = (int)MathF.Floor(py);
        int z0 = (int)MathF.Floor(pz);
        float fx = px - x0;
        float fy = py - y0;
        float fz = pz - z0;

        int xLow = _strides[0] * x0;
        int xHigh = xLow + (cx >= 1f ? 0 : _strides[0]);
        int yLow = _strides[1] * y0;
        int yHigh = yLow + (cy >= 1f ? 0 : _strides[1]);
        int zLow = _strides[2] * z0;
        int zHigh = zLow + (cz >= 1f ? 0 : _strides[2]);

        float[] t = _table;
        for (int channel = 0; channel < _outputs; channel++)
        {
            float d000 = t[xLow + yLow + zLow + channel];
            float d001 = t[xLow + yLow + zHigh + channel];
            float d010 = t[xLow + yHigh + zLow + channel];
            float d011 = t[xLow + yHigh + zHigh + channel];
            float d100 = t[xHigh + yLow + zLow + channel];
            float d101 = t[xHigh + yLow + zHigh + channel];
            float d110 = t[xHigh + yHigh + zLow + channel];
            float d111 = t[xHigh + yHigh + zHigh + channel];

            float dx00 = d000 + ((d100 - d000) * fx);
            float dx01 = d001 + ((d101 - d001) * fx);
            float dx10 = d010 + ((d110 - d010) * fx);
            float dx11 = d011 + ((d111 - d011) * fx);
            float dxy0 = dx00 + ((dx10 - dx00) * fy);
            float dxy1 = dx01 + ((dx11 - dx01) * fy);
            output[channel] = dxy0 + ((dxy1 - dxy0) * fz);
        }
    }
}
