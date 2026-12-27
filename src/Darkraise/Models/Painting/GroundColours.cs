using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Painting;

/// <summary>
/// The colour of the bare ground everywhere in an area of a picture, under the marks too: the main colour along the area's
/// rim, as light or dark as the ground is near by.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class GroundColours
{
    /// <summary>The most pixels each way that are looked at.</summary>
    private const int MostLooks = 512;

    /// <summary>The cells the longer side of the area is divided into.</summary>
    private const int MostCells = 48;

    /// <summary>The smallest side of a cell, in pixels: an area of next to no size is one cell.</summary>
    private const double LeastCell = 1e-3;

    /// <summary>The share of the area's side that is its rim, on each side.</summary>
    private const double Rim = 0.12;

    /// <summary>How far round a cell the ground counts, as a share of the area's shorter side.</summary>
    private const double Reach = 0.12;

    /// <summary>How dark the ground may be, as a share of its main colour.</summary>
    private const float Darkest = 0.7f;

    /// <summary>How far beside it its colour may lie: so little that pale lips are none of the skin round them.</summary>
    private const float Beside = 15 / 255f;

    private readonly double _left;
    private readonly double _top;
    private readonly double _cell;
    private readonly int _columns;
    private readonly int _rows;
    private readonly Vector3[] _colours;

    /// <param name="picture">The picture.</param>
    /// <param name="area">The area, in its pixels.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public GroundColours(
        PaintPicture picture,
        (double Left, double Top, double Right, double Bottom) area,
        CancellationToken cancellationToken
    )
    {
        (_left, _top) = (area.Left, area.Top);
        (double width, double height) = (area.Right - area.Left, area.Bottom - area.Top);
        _cell = Math.Max(Math.Max(width, height) / MostCells, LeastCell);
        _columns = Math.Max(1, (int)Math.Ceiling(width / _cell));
        _rows = Math.Max(1, (int)Math.Ceiling(height / _cell));
        _colours = new Vector3[_columns * _rows];

        double step = Math.Max(1, Math.Max(width, height) / MostLooks);
        (int across, int down) = (Math.Max(1, (int)(width / step)), Math.Max(1, (int)(height / step)));
        var looks = new Vector3?[across * down];
        for (int y = 0; y < down; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < across; x++)
            {
                Vector4 pixel = picture.Pixel(
                    (int)Math.Floor(area.Left + ((x + 0.5) * width / across)),
                    (int)Math.Floor(area.Top + ((y + 0.5) * height / down))
                );
                if (pixel.W > 0.5f)
                    looks[(y * across) + x] = new Vector3(pixel.X, pixel.Y, pixel.Z) / (pixel.W * 255);
            }
        }

        if (MainOfRim(looks, across, down) is not Vector3 main)
        {
            IsNone = true;
            return;
        }

        var sums = new Vector4[_colours.Length];
        for (int i = 0; i < looks.Length; i++)
        {
            if (looks[i] is not Vector3 look || !SameMatter.Is(look, main, Darkest, Beside))
                continue;
            int column = Math.Min(_columns - 1, (int)(((i % across) + 0.5) * width / across / _cell));
            int row = Math.Min(_rows - 1, (int)(((i / across) + 0.5) * height / down / _cell));
            sums[(row * _columns) + column] += new Vector4(look, 1);
        }

        // A reach of next to nothing is the cell itself.
        Spread(sums, main, Math.Max(Reach * Math.Min(width, height) / _cell, 0.01), cancellationToken);
    }

    /// <summary>Whether the picture shows nothing along the area's rim, so that there is no ground.</summary>
    public bool IsNone { get; }

    /// <summary>The ground's colour at a place of the picture, red, green and blue from 0 to 1.</summary>
    public Vector3 At(double column, double row)
    {
        double x = Math.Clamp(((column - _left) / _cell) - 0.5, 0, _columns - 1);
        double y = Math.Clamp(((row - _top) / _cell) - 0.5, 0, _rows - 1);
        (int left, int top) = ((int)x, (int)y);
        (int right, int bottom) = (Math.Min(left + 1, _columns - 1), Math.Min(top + 1, _rows - 1));
        (float across, float down) = ((float)(x - left), (float)(y - top));
        return Vector3.Lerp(
            Vector3.Lerp(_colours[(top * _columns) + left], _colours[(top * _columns) + right], across),
            Vector3.Lerp(_colours[(bottom * _columns) + left], _colours[(bottom * _columns) + right], across),
            down
        );
    }

    /// <summary>The colour most pixels of the rim have, or null when the rim is empty.</summary>
    private static Vector3? MainOfRim(Vector3?[] looks, int across, int down)
    {
        (int wide, int high) = (Math.Max(1, (int)(across * Rim)), Math.Max(1, (int)(down * Rim)));
        var sums = new Dictionary<int, Vector4>();
        for (int i = 0; i < looks.Length; i++)
        {
            (int x, int y) = (i % across, i / across);
            bool isRim = x < wide || y < high || x >= across - wide || y >= down - high;
            if (!isRim || looks[i] is not Vector3 look)
                continue;
            int bin = ((int)(look.X * 15.99f) << 8) | ((int)(look.Y * 15.99f) << 4) | (int)(look.Z * 15.99f);
            sums[bin] = sums.GetValueOrDefault(bin) + new Vector4(look, 1);
        }

        if (sums.Count == 0)
            return null;
        Vector4 most = sums.OrderByDescending(bin => bin.Value.W).ThenBy(bin => bin.Key).First().Value;
        return new Vector3(most.X, most.Y, most.Z) / most.W;
    }

    /// <summary>Gives every cell the mean of the ground near it, and the main colour where there is none.</summary>
    private void Spread(Vector4[] sums, Vector3 main, double reach, CancellationToken cancellationToken)
    {
        const double Trace = 1e-3;
        int far = (int)Math.Ceiling(reach * 4);
        float[] weights = [.. Enumerable.Range(0, far + 1).Select(off => (float)Math.Exp(-(off * off) / (2 * reach * reach)))];
        var wide = new Vector4[sums.Length];
        for (int row = 0; row < _rows; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int column = 0; column < _columns; column++)
            for (int x = Math.Max(0, column - far); x <= Math.Min(_columns - 1, column + far); x++)
                wide[(row * _columns) + column] += sums[(row * _columns) + x] * weights[Math.Abs(x - column)];
        }

        for (int row = 0; row < _rows; row++)
        for (int column = 0; column < _columns; column++)
        {
            var sum = new Vector4(main, 1) * (float)Trace;
            for (int y = Math.Max(0, row - far); y <= Math.Min(_rows - 1, row + far); y++)
                sum += wide[(y * _columns) + column] * weights[Math.Abs(y - row)];
            _colours[(row * _columns) + column] = new Vector3(sum.X, sum.Y, sum.Z) / sum.W;
        }
    }
}

/// <summary>Whether two colours are one matter, lit more or less.</summary>
[Experimental("DRMODEL001")]
internal static class SameMatter
{
    private const float Lightest = 1.3f;

    /// <param name="seen">The colour seen, red, green and blue from 0 to 1.</param>
    /// <param name="matter">The colour of the matter.</param>
    /// <param name="darkest">How dark it may be, as a share of the matter's own.</param>
    /// <param name="beside">How far it may lie beside the lighter and darker colours of the matter, of 1.</param>
    public static bool Is(Vector3 seen, Vector3 matter, float darkest, float beside)
    {
        float light = Vector3.Dot(seen, matter) / Math.Max(matter.LengthSquared(), 1e-3f);
        return light >= darkest && light <= Lightest && (seen - (matter * light)).LengthSquared() <= beside * beside;
    }
}
