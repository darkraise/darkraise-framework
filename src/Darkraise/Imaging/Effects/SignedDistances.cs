using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Effects;

/// <summary>
/// Signed distances of a square of samples from the contour where the coverage around them passes one half: above 0
/// outside, below 0 inside. A pixel of the contour lies off it by its own coverage. Contours further than the reach
/// from the square may be missing, so that a distance beyond it is only known to be beyond it. Beyond the field is
/// outside, so content that fills the field has a contour along its border.
/// The transform is that of <see cref="ModifyOps.Edt2D"/>, a row at a time: only the nearest contour row below each
/// pixel is held, two bytes for each.
/// </summary>
internal sealed class SignedDistances
{
    // Larger than any squared distance in a field, yet finite, so that two of them cancel in the transform.
    private const double Far = 1e18;
    private const ushort None = ushort.MaxValue;
    private const int InsideBit = 0x8000;

    private readonly CoverField _cover;
    private readonly int _left;
    private readonly int _y;
    private readonly int _from;
    private readonly int _columns;
    private readonly ushort[] _below;
    private readonly int[] _above;
    private readonly int[] _siteRow;
    private readonly double[] _line;
    private readonly double[] _squares;
    private readonly int[] _sites;
    private readonly int[] _envelope;
    private readonly double[] _bounds;
    private readonly double[] _distances;
    private int _next;

    public SignedDistances(CoverField cover, int x, int y, int side, int reach, CancellationToken cancellationToken)
    {
        int right = Math.Min(cover.Width, x + side + reach),
            top = Math.Max(0, y - reach),
            bottom = Math.Min(cover.Height, y + side + reach);
        _cover = cover;
        _left = Math.Max(0, x - reach);
        _y = y;
        _from = x - _left;
        _columns = right - _left;
        _below = new ushort[side * _columns];
        _above = new int[_columns];
        _siteRow = new int[_columns];
        _line = new double[_columns];
        _squares = new double[_columns];
        _sites = new int[_columns];
        _envelope = new int[_columns];
        _bounds = new double[_columns + 1];
        _distances = new double[side];

        var contour = new bool[_columns];
        Array.Fill(_above, -1);
        for (int row = top; row < y; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MarkContour(row, contour);
            for (int c = 0; c < contour.Length; c++)
                if (contour[c])
                    _above[c] = row;
        }
        var nearest = new ushort[_columns];
        Array.Fill(nearest, None);
        for (int row = bottom - 1; row >= y; row--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MarkContour(row, contour);
            for (int c = 0; c < contour.Length; c++)
                if (contour[c])
                    nearest[c] = (ushort)row;
            if (row < y + side)
                nearest.CopyTo(_below.AsSpan((row - y) * _columns));
        }
    }

    /// <summary>The distances of the square's next row, from its first one on. The span is good until the next call.</summary>
    public ReadOnlySpan<double> NextRow()
    {
        int row = _y + _next;
        var below = _below.AsSpan(_next++ * _columns, _columns);
        bool any = false;
        for (int c = 0; c < below.Length; c++)
        {
            int up = _above[c],
                down = below[c];
            int site =
                up < 0 ? down
                : down == None || row - up <= down - row ? up
                : down;
            if (down == row)
                site = _above[c] = row;
            _siteRow[c] = site;
            if (site == None)
            {
                _line[c] = Far;
                continue;
            }
            any = true;
            double rows = row - site;
            _line[c] = rows * rows;
        }

        var cover = _cover.Row(_left + _from, row, _distances.Length);
        if (!any)
        {
            for (int i = 0; i < _distances.Length; i++)
                _distances[i] = (cover[i] & InsideBit) != 0 ? -Far : Far;
            return _distances;
        }

        ModifyOps.Dt1D(_line, _squares, _sites, _columns, _envelope, _bounds);
        for (int i = 0; i < _distances.Length; i++)
        {
            int column = _sites[_from + i];
            double offset = 0.5 - (_cover[_left + column, _siteRow[column]] / (double)ushort.MaxValue);
            double distance = Math.Sqrt(_squares[_from + i]) + Math.Abs(offset);
            _distances[i] = (cover[i] & InsideBit) != 0 ? -distance : distance;
        }
        return _distances;
    }

    // The pixels of a row that lie on the other side of one half than one of their four neighbours.
    private void MarkContour(int row, bool[] contour)
    {
        var here = _cover.Row(_left, row, contour.Length);
        var above = row > 0 ? _cover.Row(_left, row - 1, contour.Length) : default;
        var below = row + 1 < _cover.Height ? _cover.Row(_left, row + 1, contour.Length) : default;
        int before = _left > 0 ? _cover[_left - 1, row] : 0;
        for (int c = 0; c < contour.Length; c++)
        {
            int sample = here[c],
                after = c + 1 < here.Length ? here[c + 1]
                : _left + c + 1 < _cover.Width ? _cover[_left + c + 1, row]
                : 0,
                up = above.IsEmpty ? 0 : above[c],
                down = below.IsEmpty ? 0 : below[c];
            contour[c] = (((sample ^ before) | (sample ^ after) | (sample ^ up) | (sample ^ down)) & InsideBit) != 0;
            before = sample;
        }
    }
}
