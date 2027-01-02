// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxge/dib/cstretchengine.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>
/// Makes an image larger or smaller, a row at a time. The colours of an image with an alpha come out multiplied by it.
/// </summary>
/// <remarks>Rows are best read from the first to the last; another order gives the same but reads the image again.</remarks>
internal sealed class ImageStretcher
{
    private const int One = 1 << 16;

    private readonly PdfImage _image;
    private readonly PdfWork _work;
    private readonly RectI _part;
    private readonly Weights _across;
    private readonly Weights _down;
    private readonly byte[] _source;
    private readonly Dictionary<int, byte[]> _rows = [];
    private readonly Stack<byte[]> _spare = [];
    private readonly long[] _sums;

    /// <param name="image">The image.</param>
    /// <param name="width">How wide it becomes; negative to mirror it.</param>
    /// <param name="height">How high it becomes; negative to turn it upside down.</param>
    /// <param name="part">The part of the result that is wanted.</param>
    /// <param name="work">What reading the image counts for.</param>
    internal ImageStretcher(PdfImage image, int width, int height, RectI part, PdfWork work)
    {
        _image = image;
        _part = part;
        _work = work;
        // PDFium's rule for when the pixels of a larger image run into each other.
        bool isSmooth =
            image.Interpolates
            || Math.Abs((long)height) / 8 < (long)image.Width * image.Height / Math.Max(1, Math.Abs((long)width));
        work.Charge(image.Width + image.Height + (8L * (part.Width + part.Height)));
        _across = new Weights(width, part.X, part.Right, image.Width, isSmooth);
        _down = new Weights(height, part.Y, part.Bottom, image.Height, isSmooth);
        _source = new byte[image.Width * image.Channels];
        _sums = new long[part.Width * image.Channels];
    }

    internal int Channels => _image.Channels;

    internal RectI Part => _part;

    /// <summary>Makes a row of the wanted part.</summary>
    internal void ReadRow(int y, Span<byte> pixels)
    {
        ReadOnlySpan<int> weights = _down.Get(y - _part.Y, out int start);
        foreach (int kept in _rows.Keys)
        {
            if (kept < start || kept >= start + weights.Length)
            {
                _spare.Push(_rows[kept]);
                _rows.Remove(kept);
            }
        }

        if (weights is [One])
        {
            GetRow(start).CopyTo(pixels);
            return;
        }

        // Only rows that the next one may need too are kept.
        Span<long> sums = _sums;
        sums.Clear();
        for (int i = 0; i < weights.Length; i++)
        {
            ReadOnlySpan<byte> row = GetRow(start + i);
            int weight = weights[i];
            for (int x = 0; x < sums.Length; x++)
                sums[x] += (long)row[x] * weight;
            if (i < weights.Length - 2)
            {
                _spare.Push(_rows[start + i]);
                _rows.Remove(start + i);
            }
        }

        for (int x = 0; x < sums.Length; x++)
            pixels[x] = (byte)Math.Clamp(sums[x] >> 16, 0, 255);
    }

    private byte[] GetRow(int y)
    {
        if (_rows.TryGetValue(y, out byte[]? row))
            return row;
        row = _spare.TryPop(out byte[]? spare) ? spare : new byte[_part.Width * Channels];
        _work.Charge(Math.Max(_source.Length * _image.Cost, _image.Stride) + (2L * _sums.Length));
        _image.ReadRow(y, _source);
        switch (Channels)
        {
            case 1:
                StretchOne(row);
                break;
            case 3:
                StretchThree(row);
                break;
            default:
                StretchFour(row);
                break;
        }

        _rows[y] = row;
        return row;
    }

    private void StretchOne(Span<byte> row)
    {
        ReadOnlySpan<byte> source = _source;
        for (int x = 0; x < _part.Width; x++)
        {
            ReadOnlySpan<int> weights = _across.Get(x, out int at);
            long sum = 0;
            foreach (int weight in weights)
                sum += (long)source[at++] * weight;
            row[x] = (byte)Math.Clamp(sum >> 16, 0, 255);
        }
    }

    private void StretchThree(Span<byte> row)
    {
        ReadOnlySpan<byte> source = _source;
        for (int x = 0; x < _part.Width; x++)
        {
            ReadOnlySpan<int> weights = _across.Get(x, out int at);
            at *= 3;
            long red = 0,
                green = 0,
                blue = 0;
            foreach (int weight in weights)
            {
                red += (long)source[at] * weight;
                green += (long)source[at + 1] * weight;
                blue += (long)source[at + 2] * weight;
                at += 3;
            }

            int to = x * 3;
            row[to] = (byte)Math.Clamp(red >> 16, 0, 255);
            row[to + 1] = (byte)Math.Clamp(green >> 16, 0, 255);
            row[to + 2] = (byte)Math.Clamp(blue >> 16, 0, 255);
        }
    }

    private void StretchFour(Span<byte> row)
    {
        ReadOnlySpan<byte> source = _source;
        for (int x = 0; x < _part.Width; x++)
        {
            ReadOnlySpan<int> weights = _across.Get(x, out int at);
            at *= 4;
            long red = 0,
                green = 0,
                blue = 0,
                alpha = 0;
            foreach (int weight in weights)
            {
                long shown = (long)weight * source[at + 3] / 255;
                red += source[at] * shown;
                green += source[at + 1] * shown;
                blue += source[at + 2] * shown;
                alpha += shown;
                at += 4;
            }

            int to = x * 4;
            row[to] = (byte)Math.Clamp(red >> 16, 0, 255);
            row[to + 1] = (byte)Math.Clamp(green >> 16, 0, 255);
            row[to + 2] = (byte)Math.Clamp(blue >> 16, 0, 255);
            row[to + 3] = (byte)Math.Clamp(alpha * 255 >> 16, 0, 255);
        }
    }

    /// <summary>How much of each pixel along one side of the image goes into each of the result.</summary>
    private sealed class Weights
    {
        private readonly int[] _starts;
        private readonly int[] _ends;
        private readonly int[] _firsts;
        private readonly int[] _weights;

        internal Weights(int length, int from, int to, int sourceLength, bool isSmooth)
        {
            int count = to - from;
            _starts = new int[count];
            _ends = new int[count];
            _firsts = new int[count];
            double scale = (double)sourceLength / length,
                begin = length < 0 ? sourceLength : 0;
            var weights = new List<int>(count * 2);
            for (int i = 0; i < count; i++)
            {
                int pixel = from + i;
                _starts[i] = weights.Count;
                if (Math.Abs(scale) >= 1)
                    AddArea(weights, i, pixel);
                else
                    AddPoint(weights, i, (pixel * scale) + (scale / 2) + begin);
                _ends[i] = weights.Count;
            }

            _weights = [.. weights];

            void AddPoint(List<int> weights, int i, double position)
            {
                if (!isSmooth)
                {
                    _firsts[i] = Math.Clamp((int)Math.Floor(position), 0, sourceLength - 1);
                    weights.Add(One);
                    return;
                }

                int first = Math.Max((int)Math.Floor(position - 0.5), 0),
                    last = Math.Min((int)Math.Floor(position + 0.5), sourceLength - 1);
                _firsts[i] = Math.Min(first, last);
                if (first >= last)
                {
                    weights.Add(One);
                    return;
                }

                int second = ToFixed(position - first - 0.5);
                weights.Add(One - second);
                weights.Add(second);
            }

            void AddArea(List<int> weights, int i, int pixel)
            {
                double start = (pixel * scale) + begin,
                    end = start + scale;
                int first = Math.Clamp((int)Math.Floor(Math.Min(start, end)), 0, sourceLength - 1),
                    last = Math.Clamp((int)Math.Floor(Math.Max(start, end)), first, sourceLength - 1),
                    left = One;
                _firsts[i] = first;
                double error = 0;
                for (int j = first; j < last; j++)
                {
                    double a = (j - begin) / scale,
                        b = (j + 1 - begin) / scale,
                        share = Math.Max(0, Math.Min(Math.Max(a, b), pixel + 1.0) - Math.Max(Math.Min(a, b), pixel));
                    int weight = ToFixed(share + error);
                    weights.Add(weight);
                    left -= weight;
                    error = share - ((double)weight / One);
                }

                if (left > 0)
                    weights.Add(left);
                else if (last > first)
                    weights[^1] += left;
            }
        }

        internal ReadOnlySpan<int> Get(int pixel, out int first)
        {
            first = _firsts[pixel];
            return _weights.AsSpan(_starts[pixel].._ends[pixel]);
        }

        private static int ToFixed(double value) => (int)Math.Round(value * One, MidpointRounding.AwayFromZero);
    }
}
