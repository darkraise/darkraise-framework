namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// A uniform grid over a fixed set of rectangles, for "which rectangles overlap this area" in
/// far less than a linear scan. Results are unique and ascending, so a caller that takes the
/// first hit gets the same one every time.
/// </summary>
internal sealed class RectGrid
{
    private readonly IReadOnlyList<GraphRect> _rects;

    private readonly List<int>[] _bins;

    private readonly int _columns;

    private readonly int _rows;

    private readonly float _x0;

    private readonly float _y0;

    private readonly float _binWidth;

    private readonly float _binHeight;

    private readonly int[] _stamp;

    private int _stampValue;

    internal RectGrid(IReadOnlyList<GraphRect> rects, GraphRect bounds)
    {
        _rects = rects;
        int side = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(MathF.Max(1, rects.Count))), 1, 256);
        _columns = side;
        _rows = side;
        _x0 = bounds.X;
        _y0 = bounds.Y;
        _binWidth = MathF.Max(bounds.Width / _columns, 0.001f);
        _binHeight = MathF.Max(bounds.Height / _rows, 0.001f);
        _bins = new List<int>[_columns * _rows];
        for (int i = 0; i < _bins.Length; i++)
            _bins[i] = [];
        _stamp = new int[rects.Count];

        for (int i = 0; i < rects.Count; i++)
        {
            var (c0, c1, r0, r1) = Range(rects[i]);
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                    _bins[(r * _columns) + c].Add(i);
        }
    }

    private (int C0, int C1, int R0, int R1) Range(GraphRect area)
    {
        int c0 = Math.Clamp((int)MathF.Floor((area.X - _x0) / _binWidth), 0, _columns - 1);
        int c1 = Math.Clamp((int)MathF.Floor((area.Right - _x0) / _binWidth), 0, _columns - 1);
        int r0 = Math.Clamp((int)MathF.Floor((area.Y - _y0) / _binHeight), 0, _rows - 1);
        int r1 = Math.Clamp((int)MathF.Floor((area.Bottom - _y0) / _binHeight), 0, _rows - 1);
        return (c0, c1, r0, r1);
    }

    /// <summary>Indices of every rectangle whose closed box overlaps <paramref name="area"/>, ascending.</summary>
    internal void Query(GraphRect area, List<int> into)
    {
        into.Clear();
        if (_rects.Count == 0)
            return;
        _stampValue++;
        var (c0, c1, r0, r1) = Range(area);
        for (int r = r0; r <= r1; r++)
        {
            for (int c = c0; c <= c1; c++)
            {
                foreach (int i in _bins[(r * _columns) + c])
                {
                    if (_stamp[i] == _stampValue)
                        continue;
                    _stamp[i] = _stampValue;
                    var rect = _rects[i];
                    if (rect.X <= area.Right && area.X <= rect.Right && rect.Y <= area.Bottom && area.Y <= rect.Bottom)
                        into.Add(i);
                }
            }
        }

        into.Sort();
    }
}
