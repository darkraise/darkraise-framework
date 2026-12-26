// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/resvg/src/filter/turbulence.rs
// Version: resvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.
// It is the reference code of the standard: https://www.w3.org/TR/SVG11/filters.html#feTurbulenceElement

using Darkraise.Graphics.Svg.Scene;

namespace Darkraise.Graphics.Svg.Filters;

/// <summary>Perlin's noise, whose values are the same in every implementation.</summary>
internal sealed class FilterNoise
{
    private const int Size = 256;
    private const int Offset = 4096;

    private readonly int[] _lattice = new int[(2 * Size) + 2];
    private readonly (double X, double Y)[] _gradients = new (double, double)[4 * ((2 * Size) + 2)];
    private readonly SvgFilterNoise _noise;
    private readonly double _frequencyX;
    private readonly double _frequencyY;
    private readonly int _width;
    private readonly int _height;

    /// <param name="noise">What it looks like.</param>
    /// <param name="width">The width of the tile, for noise that can be repeated without a seam.</param>
    /// <param name="height">The tile's height.</param>
    internal FilterNoise(SvgFilterNoise noise, double width, double height)
    {
        _noise = noise;
        (_frequencyX, _frequencyY) = (noise.FrequencyX, noise.FrequencyY);
        if (noise.IsStitched)
        {
            _frequencyX = Fit(_frequencyX, width);
            _frequencyY = Fit(_frequencyY, height);
            _width = (int)((width * _frequencyX) + 0.5);
            _height = (int)((height * _frequencyY) + 0.5);
        }

        Fill(noise.Seed);
    }

    /// <summary>The value of a channel at a point, from 0 to 1.</summary>
    /// <param name="channel">0 to 3.</param>
    /// <param name="x">The point's place in the filter's coordinates.</param>
    /// <param name="y">The point's place from the top.</param>
    /// <param name="tileX">Its place in the tile.</param>
    /// <param name="tileY">Its place in the tile from the top.</param>
    internal float Get(int channel, double x, double y, double tileX, double tileY)
    {
        double sum = 0,
            share = 1;
        int width = _width,
            height = _height,
            wrapX = (int)((tileX * _frequencyX) + Offset + width),
            wrapY = (int)((tileY * _frequencyY) + Offset + height);
        (x, y) = (x * _frequencyX, y * _frequencyY);
        for (int octave = 0; octave < _noise.Octaves; octave++)
        {
            double value = At(channel, x, y, width, height, wrapX, wrapY);
            sum += (_noise.IsFractal ? value : Math.Abs(value)) * share;
            (x, y, share) = (x * 2, y * 2, share / 2);
            unchecked
            {
                (width, height) = (width * 2, height * 2);
                (wrapX, wrapY) = ((2 * wrapX) - Offset, (2 * wrapY) - Offset);
            }
        }

        return (float)(_noise.IsFractal ? (sum + 1) / 2 : sum);
    }

    // The frequency nearest to the wanted one with whole waves in the tile.
    private static double Fit(double frequency, double size)
    {
        if (!(frequency > 0))
            return frequency;
        double low = Math.Floor(size * frequency) / size,
            high = Math.Ceiling(size * frequency) / size;
        return frequency / low < high / frequency ? low : high;
    }

    private double At(int channel, double x, double y, int width, int height, int wrapX, int wrapY)
    {
        double left = x + Offset,
            top = y + Offset;
        int x0 = (int)left,
            y0 = (int)top;
        double rx = left - (long)left,
            ry = top - (long)top;
        unchecked
        {
            int x1 = x0 + 1,
                y1 = y0 + 1;
            if (_noise.IsStitched)
            {
                x0 -= x0 >= wrapX ? width : 0;
                x1 -= x1 >= wrapX ? width : 0;
                y0 -= y0 >= wrapY ? height : 0;
                y1 -= y1 >= wrapY ? height : 0;
            }

            int i = _lattice[x0 & 255],
                j = _lattice[x1 & 255];
            (y0, y1) = (y0 & 255, y1 & 255);
            double curveX = rx * rx * (3 - (2 * rx)),
                curveY = ry * ry * (3 - (2 * ry));
            double above = Mix(curveX, Slope(i + y0, rx, ry), Slope(j + y0, rx - 1, ry)),
                below = Mix(curveX, Slope(i + y1, rx, ry - 1), Slope(j + y1, rx - 1, ry - 1));
            return Mix(curveY, above, below);
        }

        double Slope(int node, double dx, double dy)
        {
            (double gx, double gy) = _gradients[(channel * _lattice.Length) + _lattice[node]];
            return (dx * gx) + (dy * gy);
        }

        static double Mix(double t, double a, double b) => a + (t * (b - a));
    }

    private void Fill(int seed)
    {
        const int Modulus = int.MaxValue;
        if (seed <= 0)
            seed = (-seed % (Modulus - 1)) + 1;
        seed = Math.Min(seed, Modulus - 1);
        for (int channel = 0; channel < 4; channel++)
        {
            for (int i = 0; i < Size; i++)
            {
                double x = (Next() % (2 * Size)) - Size,
                    y = (Next() % (2 * Size)) - Size;
                double length = Math.Sqrt((x * x) + (y * y));
                _gradients[(channel * _lattice.Length) + i] = length > 0 ? (x / length, y / length) : (0, 0);
            }
        }

        for (int i = 0; i < Size; i++)
            _lattice[i] = i;
        for (int i = Size - 1; i > 0; i--)
        {
            int j = Next() % Size;
            (_lattice[i], _lattice[j]) = (_lattice[j], _lattice[i]);
        }

        for (int i = 0; i < Size + 2; i++)
        {
            _lattice[Size + i] = _lattice[i];
            for (int channel = 0; channel < 4; channel++)
                _gradients[(channel * _lattice.Length) + Size + i] = _gradients[(channel * _lattice.Length) + i];
        }

        // Park and Miller's generator.
        int Next()
        {
            const int Quotient = 127_773;
            seed = (16_807 * (seed % Quotient)) - (2_836 * (seed / Quotient));
            return seed = seed <= 0 ? seed + Modulus : seed;
        }
    }
}
