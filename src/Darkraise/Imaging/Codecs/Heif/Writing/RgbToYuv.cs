// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/reformat.c, src/alpha.c, src/colr.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heif.Writing;

// A frame's pixels turned into the planes a HEIF image codes: avifImageRGBToYUV's built-in path (no libyuv, no
// libsharpyuv), whose single-precision arithmetic and floor(v + 0.5) rounding are kept as written so the planes equal
// libavif's, and avifReformatAlpha for the straight alpha plane.
internal static class RgbToYuv
{
    // One CodecCheckpoints check per pair of rows; the position is the pair's first row.
    internal const string ColourCheckpoint = "heif.encode-band";
    internal const string AlphaCheckpoint = "heif.encode-alpha-band";

    // Writes Width * Height luma samples and, unless the source is gray, the chroma samples, their counts rounded up;
    // strides are in samples. A gray source leaves cb and cr alone.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Convert(
        PixelBuffer source,
        in RgbToYuvSettings settings,
        Span<ushort> y,
        int yStride,
        Span<ushort> cb,
        Span<ushort> cr,
        int chromaStride,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        var reader = new SampleReader(source.Format);
        var range = new YuvRange(settings.BitDepth, settings.FullRange);
        int width = source.Width;
        int height = source.Height;
        if (source.Format.ColorModel == ColorModel.Gray)
        {
            for (int j = 0; j < height; j++)
            {
                if ((j & 1) == 0)
                    CodecCheckpoints.Check(ColourCheckpoint, j, cancellationToken);
                ReadOnlySpan<byte> row = source.GetRow(0, j);
                Span<ushort> line = y.Slice(j * yStride, width);
                for (int i = 0; i < width; i++)
                    line[i] = (ushort)range.YToUnorm(reader.Normalized(row, i, 0));
            }

            return;
        }

        int stepX = 1 << settings.ChromaShiftX;
        int stepY = 1 << settings.ChromaShiftY;
        bool identity = settings.Matrix == 0;
        (float kr, float kg, float kb) = Coefficients(settings.Matrix);
        Span<float> blockU = stackalloc float[4];
        Span<float> blockV = stackalloc float[4];

        for (int outerJ = 0; outerJ < height; outerJ += 2)
        {
            CodecCheckpoints.Check(ColourCheckpoint, outerJ, cancellationToken);
            int blockH = Math.Min(2, height - outerJ);
            ReadOnlySpan<byte> firstRow = source.GetRow(0, outerJ);
            ReadOnlySpan<byte> lastRow = source.GetRow(0, outerJ + blockH - 1);
            Span<ushort> firstLine = y.Slice(outerJ * yStride, width);
            Span<ushort> lastLine = y.Slice((outerJ + blockH - 1) * yStride, width);
            for (int outerI = 0; outerI < width; outerI += 2)
            {
                int blockW = Math.Min(2, width - outerI);
                for (int bJ = 0; bJ < blockH; bJ++)
                {
                    ReadOnlySpan<byte> row = bJ == 0 ? firstRow : lastRow;
                    Span<ushort> line = bJ == 0 ? firstLine : lastLine;
                    for (int bI = 0; bI < blockW; bI++)
                    {
                        int i = outerI + bI;
                        float r = reader.Normalized(row, i, 0);
                        float g = reader.Normalized(row, i, 1);
                        float b = reader.Normalized(row, i, 2);
                        float pixelY;
                        float pixelU;
                        float pixelV;
                        if (identity)
                        {
                            pixelY = g;
                            pixelU = b;
                            pixelV = r;
                        }
                        else
                        {
                            pixelY = (float)((float)((float)(kr * r) + (float)(kg * g)) + (float)(kb * b));
                            pixelU = (float)((float)(b - pixelY) / (float)(2 * (float)(1 - kb)));
                            pixelV = (float)((float)(r - pixelY) / (float)(2 * (float)(1 - kr)));
                        }

                        line[i] = (ushort)range.YToUnorm(pixelY);
                        blockU[bJ * 2 + bI] = pixelU;
                        blockV[bJ * 2 + bI] = pixelV;
                    }
                }

                // Each chroma sample is the mean of the block's samples it covers, one, two or four of those that exist.
                for (int cJ = 0; cJ < blockH; cJ += stepY)
                {
                    int endJ = Math.Min(cJ + stepY, blockH);
                    int chromaRow = ((outerJ + cJ) >> settings.ChromaShiftY) * chromaStride;
                    for (int cI = 0; cI < blockW; cI += stepX)
                    {
                        int endI = Math.Min(cI + stepX, blockW);
                        float sumU = 0.0f;
                        float sumV = 0.0f;
                        for (int bJ = cJ; bJ < endJ; bJ++)
                        {
                            for (int bI = cI; bI < endI; bI++)
                            {
                                sumU = (float)(sumU + blockU[bJ * 2 + bI]);
                                sumV = (float)(sumV + blockV[bJ * 2 + bI]);
                            }
                        }

                        float total = (endJ - cJ) * (endI - cI);
                        int at = chromaRow + ((outerI + cI) >> settings.ChromaShiftX);
                        cb[at] = (ushort)range.UvToUnorm((float)(sumU / total), identity);
                        cr[at] = (ushort)range.UvToUnorm((float)(sumV / total), identity);
                    }
                }
            }
        }
    }

    // avifReformatAlpha: copied at the same depth, else rescaled through a single-precision fraction of its maximum.
    // Writes the straight alpha plane, full range, and returns whether any sample is below the maximum. The source's
    // format has alpha.
    internal static bool ConvertAlpha(
        PixelBuffer source,
        int bitDepth,
        Span<ushort> alpha,
        int stride,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        var reader = new SampleReader(source.Format);
        int width = source.Width;
        int maximum = (1 << bitDepth) - 1;
        float maximumF = maximum;
        int alphaChannel = reader.Channels - 1;
        bool translucent = false;
        for (int j = 0; j < source.Height; j++)
        {
            if ((j & 1) == 0)
                CodecCheckpoints.Check(AlphaCheckpoint, j, cancellationToken);
            ReadOnlySpan<byte> row = source.GetRow(0, j);
            Span<ushort> line = alpha.Slice(j * stride, width);
            for (int i = 0; i < width; i++)
            {
                int value = reader.Sample(row, i, alphaChannel);
                if (reader.Depth != bitDepth)
                {
                    float fraction = (float)(value / reader.MaximumF);
                    value = Math.Clamp((int)(float)(0.5f + (float)(fraction * maximumF)), 0, maximum);
                }

                line[i] = (ushort)value;
                translucent |= value != maximum;
            }
        }

        return translucent;
    }

    // avifCalcYUVCoefficients: kr and kb from matrixCoefficientsTables, kg from them.
    private static (float Kr, float Kg, float Kb) Coefficients(int matrixCoefficients)
    {
        (float kr, float kb) = matrixCoefficients switch
        {
            1 => (0.2126f, 0.0722f),
            9 => (0.2627f, 0.0593f),
            0 => (0.0f, 0.0f),
            _ => (0.299f, 0.114f),
        };
        return (kr, (float)((float)(1.0f - kr) - kb), kb);
    }

    // avifRoundf, floorf(v + 0.5f), through double: a float's floor is exact there.
    private static int Round(float value) => (int)Math.Floor((double)(float)(value + 0.5f));

    // avifYUVColorSpaceInfo's range and bias, and the conversions to unsigned samples (formulas 20-31 of H.273).
    private readonly struct YuvRange
    {
        private readonly int _maximum;
        private readonly float _biasY;
        private readonly float _biasUv;
        private readonly float _rangeY;
        private readonly float _rangeUv;

        internal YuvRange(int depth, bool fullRange)
        {
            _maximum = (1 << depth) - 1;
            _biasY = fullRange ? 0.0f : 16 << (depth - 8);
            _biasUv = 1 << (depth - 1);
            _rangeY = fullRange ? _maximum : 219 << (depth - 8);
            _rangeUv = fullRange ? _maximum : 224 << (depth - 8);
        }

        internal int YToUnorm(float value) => Math.Clamp(Round((float)((float)(value * _rangeY) + _biasY)), 0, _maximum);

        // The identity matrix scales every plane as luma.
        internal int UvToUnorm(float value, bool identity) =>
            identity ? YToUnorm(value) : Math.Clamp(Round((float)((float)(value * _rangeUv) + _biasUv)), 0, _maximum);
    }

    // A row's interleaved samples, 8 or 16 bits in host order, as integers and as fractions of their maximum.
    private readonly struct SampleReader
    {
        internal SampleReader(PixelFormat format)
        {
            Channels = format.ChannelCount;
            Depth = format.SampleType == SampleType.UInt16 ? 16 : 8;
            MaximumF = (1 << Depth) - 1;
        }

        internal int Channels { get; }

        internal int Depth { get; }

        internal float MaximumF { get; }

        internal int Sample(ReadOnlySpan<byte> row, int x, int channel)
        {
            int index = x * Channels + channel;
            return Depth == 16 ? MemoryMarshal.Cast<byte, ushort>(row)[index] : row[index];
        }

        internal float Normalized(ReadOnlySpan<byte> row, int x, int channel) => (float)(Sample(row, x, channel) / MaximumF);
    }
}

// BitDepth is 8, 10 or 12; the shifts are 0 or 1, (1, 1) being 4:2:0; Matrix is a CICP matrix_coefficients value, 0 for
// the identity.
internal readonly record struct RgbToYuvSettings(int BitDepth, int ChromaShiftX, int ChromaShiftY, int Matrix, bool FullRange);
