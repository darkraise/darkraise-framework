using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>How deep in a fold every place of a cloth lies in one view: how much darker it is than the cloth round it.</summary>
[Experimental("DRMODEL001")]
internal sealed class FoldMap
{
    /// <summary>Cloth this much darker than its surroundings is the bottom of a fold.</summary>
    private const float Deep = 0.24f;

    /// <summary>How dark a cloth may be to count as itself, as a share of its colour.</summary>
    private const float Darkest = 0.5f;

    /// <summary>How far beside its colour it may lie: white cloth is bluish in its folds.</summary>
    private const float Beside = 26 / 255f;

    /// <summary>A fold is looked at so many times finer than its surroundings.</summary>
    private const double Finer = 8;

    private readonly double _centre;
    private readonly int _left;
    private readonly int _top;
    private readonly int _width;
    private readonly int _height;
    private readonly byte[] _depth;

    /// <param name="view">The view.</param>
    /// <param name="cloth">The cloth's colour, red, green and blue from 0 to 1.</param>
    /// <param name="size">How wide its folds are, in dots.</param>
    /// <param name="area">Where the part lies in the picture.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public FoldMap(
        ReferenceView view,
        Vector3 cloth,
        double size,
        (double Left, double Top, double Right, double Bottom) area,
        CancellationToken cancellationToken
    )
    {
        _centre = view.Centre;
        double margin = size * 3;
        _left = (int)Math.Clamp(area.Left - margin, 0, view.Width);
        _top = (int)Math.Clamp(area.Top - margin, 0, view.Height);
        _width = (int)Math.Clamp(area.Right + margin, _left, view.Width) - _left;
        _height = (int)Math.Clamp(area.Bottom + margin, _top, view.Height) - _top;
        _depth = new byte[_width * _height];
        if (_depth.Length == 0)
            return;

        var isCloth = new byte[_depth.Length];
        ReadOnlySpan<byte> pixels = view.Pixels;
        for (int y = 0; y < _height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < _width; x++)
            {
                (int column, int row) = (x + _left, y + _top);
                if (view.Figure[column, row] && SameMatter.Is(ColourAt(pixels, view.Width, column, row), cloth, Darkest, Beside))
                    isCloth[(y * _width) + x] = 1;
            }
        }

        // The rim of the cloth is mixed with what lies beside it.
        PictureMask.Spread(isCloth, _width, _height, 0, 2, cancellationToken);
        var light = new float[_depth.Length];
        var weight = new float[_depth.Length];
        for (int i = 0; i < light.Length; i++)
        {
            if (isCloth[i] == 0)
                continue;
            Vector3 colour = ColourAt(pixels, view.Width, _left + (i % _width), _top + (i / _width));
            weight[i] = 1;
            light[i] = (colour.X + colour.Y + colour.Z) / 3;
        }

        (float[] near, float[] nearWeight) = ((float[])light.Clone(), (float[])weight.Clone());
        foreach (
            (float[] values, double reach) in new[]
            {
                (near, size / Finer),
                (nearWeight, size / Finer),
                (light, size),
                (weight, size),
            }
        )
            Soften(values, reach, cancellationToken);
        for (int i = 0; i < _depth.Length; i++)
        {
            if (isCloth[i] == 0 || nearWeight[i] <= 0 || weight[i] <= 0)
                continue;
            float ratio = near[i] / nearWeight[i] / Math.Max(light[i] / weight[i], 1e-3f);
            // At the cloth's straight rim half of what is round a place is cloth: there nothing is sure.
            float inside = Math.Clamp((weight[i] * 2) - 1, 0, 1);
            _depth[i] = (byte)((inside * Math.Clamp((1 - ratio) / Deep, 0, 1) * 255) + 0.5f);
        }
    }

    /// <summary>The depth at a place as it is seen, from 0 to 1; the column is counted from the figure's middle.</summary>
    public double At(double x, double row)
    {
        (double column, double line) = (x + _centre - 0.5 - _left, row - 0.5 - _top);
        if (!(column >= 0 && line >= 0 && column < _width - 1 && line < _height - 1))
            return 0;
        int at = ((int)line * _width) + (int)column;
        (double across, double down) = (column - Math.Floor(column), line - Math.Floor(line));
        double upper = _depth[at] + ((_depth[at + 1] - _depth[at]) * across);
        double lower = _depth[at + _width] + ((_depth[at + _width + 1] - _depth[at + _width]) * across);
        return (upper + ((lower - upper) * down)) / 255;
    }

    private static Vector3 ColourAt(ReadOnlySpan<byte> pixels, int width, int column, int row)
    {
        int at = ((row * width) + column) * 4;
        return new Vector3(pixels[at], pixels[at + 1], pixels[at + 2]) / 255;
    }

    /// <summary>Mixes every place with those round it, as far as a soft hill reaches: three plain means one after the other.</summary>
    private void Soften(float[] values, double reach, CancellationToken cancellationToken)
    {
        int half = (int)Math.Round((Math.Sqrt((4 * reach * reach) + 1) - 1) / 2);
        if (half == 0)
            return;
        var line = new float[Math.Max(_width, _height)];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int row = 0; row < _height; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Mean(values, row * _width, 1, _width, half, line);
            }

            for (int column = 0; column < _width; column++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Mean(values, column, _width, _height, half, line);
            }
        }
    }

    /// <summary>The mean over the places up to <paramref name="half"/> away in a line; beyond the line there is nothing.</summary>
    private static void Mean(float[] values, int first, int step, int count, int half, float[] line)
    {
        for (int i = 0; i < count; i++)
            line[i] = values[first + (i * step)];
        double sum = 0;
        for (int i = 0; i < Math.Min(half, count); i++)
            sum += line[i];
        for (int i = 0; i < count; i++)
        {
            if (i + half < count)
                sum += line[i + half];
            if (i - half - 1 >= 0)
                sum -= line[i - half - 1];
            values[first + (i * step)] = (float)(sum / ((2 * half) + 1));
        }
    }
}
