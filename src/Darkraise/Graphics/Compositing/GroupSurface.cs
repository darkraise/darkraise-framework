using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

// A group's layer (PDF 1.7, 11.4). The layer of a group that is not isolated starts as a copy of what lies under it, and its
// own alpha is kept apart; Finish takes the copy out again.
internal sealed class GroupSurface : Surface
{
    private readonly bool _knockout;
    private readonly Vector4[] _colors;
    private readonly Vector4[]? _backdrop;
    private readonly float[]? _alpha;
    private readonly float[]? _shape;

    internal GroupSurface(RectI bounds, Surface parent, bool isolated, bool knockout, bool keepsShape)
        : base(bounds)
    {
        _knockout = knockout;
        KeepsShape = keepsShape || knockout;
        long count = (long)bounds.Width * bounds.Height;
        _colors = new Vector4[count];
        if (keepsShape)
            _shape = new float[count];
        if (isolated)
            return;
        _alpha = new float[count];
        for (int y = 0; y < bounds.Height; y++)
            parent.ReadBackdrop(bounds.X, bounds.Y + y, _colors.AsSpan(y * bounds.Width, bounds.Width));
        _backdrop = _colors.AsSpan().ToArray();
    }

    internal override bool KeepsShape { get; }

    // The part something was drawn on.
    internal RectI Drawn { get; private set; }

    internal bool IsIsolated => _alpha is null;

    internal ReadOnlySpan<Vector4> Colors => _colors;

    // The bytes a layer of these bounds takes at most.
    internal static long BytesOf(RectI bounds, bool isolated) => (long)bounds.Width * bounds.Height * (isolated ? 20 : 40);

    internal override void Composite(int x, int y, ReadOnlySpan<Vector4> colors, ReadOnlySpan<float> shape, PaintBlend blend)
    {
        int first = At(x, y);
        Drawn = RectI.Union(Drawn, new RectI(x, y, colors.Length, 1));
        if (blend == PaintBlend.Normal && !KeepsShape && _alpha is null)
        {
            Span<Vector4> row = _colors.AsSpan(first, colors.Length);
            for (int i = 0; i < colors.Length; i++)
            {
                Vector4 color = colors[i];
                if (color != Vector4.Zero)
                    row[i] = color + (row[i] * (1 - color.W));
            }

            return;
        }

        for (int i = 0; i < colors.Length; i++)
        {
            int at = first + i;
            Vector4 color = colors[i];
            // Where nothing was drawn nothing may change, not even by rounding: a band has other such pixels than the whole.
            if (_knockout ? shape[i] == 0 : color == Vector4.Zero)
            {
                if (_shape is not null)
                    _shape[at] = shape[i] + (_shape[at] * (1 - shape[i]));
                continue;
            }

            if (_knockout)
            {
                // The object replaces, as far as its shape goes, what the group had here by itself over the backdrop.
                Vector4 under = _backdrop is null ? Vector4.Zero : _backdrop[at];
                float rest = 1 - shape[i];
                _colors[at] = Blending.Over(under, color, blend) + ((_colors[at] - under) * rest);
                if (_alpha is not null)
                    _alpha[at] = color.W + (_alpha[at] * rest);
            }
            else
            {
                _colors[at] = Blending.Over(_colors[at], color, blend);
                if (_alpha is not null)
                    _alpha[at] = color.W + (_alpha[at] * (1 - color.W));
            }

            if (_shape is not null)
                _shape[at] = shape[i] + (_shape[at] * (1 - shape[i]));
        }
    }

    internal override bool TryFill(int x, int y, int count, Vector4 color)
    {
        if (_alpha is not null || KeepsShape)
            return false;
        Drawn = RectI.Union(Drawn, new RectI(x, y, count, 1));
        _colors.AsSpan(At(x, y), count).Fill(color);
        return true;
    }

    internal override void ReadBackdrop(int x, int y, Span<Vector4> colors)
    {
        Vector4[]? from = _knockout ? _backdrop : _colors;
        if (from is null)
            colors.Clear();
        else
            from.AsSpan(At(x, y), colors.Length).CopyTo(colors);
    }

    // Puts a group that was opened directly in this one on it. Both are isolated and have the same bounds.
    internal void Combine(GroupSurface source, PorterDuff operation, CancellationToken cancellationToken)
    {
        Drawn = RectI.Union(Drawn, source.Drawn);
        for (int y = Drawn.Y; y < Drawn.Bottom; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int first = At(Drawn.X, y);
            for (int i = first; i < first + Drawn.Width; i++)
            {
                _colors[i] = Blending.Combine(_colors[i], source._colors[i], operation);
                if (_shape is not null && source._shape is not null)
                    _shape[i] = source._shape[i] + (_shape[i] * (1 - source._shape[i]));
            }
        }
    }

    // A row of the group's result, without what lay under it.
    internal void Finish(int x, int y, Span<Vector4> colors, Span<float> shape)
    {
        int first = At(x, y);
        if (_shape is null)
            shape.Fill(1);
        else
            _shape.AsSpan(first, shape.Length).CopyTo(shape);
        if (_alpha is null || _backdrop is null)
        {
            _colors.AsSpan(first, colors.Length).CopyTo(colors);
            return;
        }

        for (int i = 0; i < colors.Length; i++)
        {
            Vector4 all = _colors[first + i],
                under = _backdrop[first + i];
            float alpha = _alpha[first + i];
            if (!(alpha > 0 && all.W > 0))
            {
                colors[i] = Vector4.Zero;
                continue;
            }

            // C = Cn + (Cn - C0) * a0 * (1 - ag) / ag, multiplied by ag.
            Vector4 mean = all / all.W;
            Vector4 color = (mean * alpha) + (((mean * under.W) - under) * (1 - alpha));
            colors[i] = Vector4.Max(color, Vector4.Zero) with { W = alpha };
        }
    }

    private int At(int x, int y) => ((y - Bounds.Y) * Bounds.Width) + x - Bounds.X;
}
