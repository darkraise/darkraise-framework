// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/reformat.c, src/alpha.c, src/colr.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif;

// A frame of the encoder's input turned into the planes the AV1 encoder codes: avifImageRGBToYUV's built-in path
// (no libyuv, no libsharpyuv), whose single-precision arithmetic and floor(v + 0.5) rounding are kept as written so the
// planes equal libavif's, and avifReformatAlpha for the straight alpha plane.
internal static class AvifColourInput
{
    internal static (Av1Picture Colour, Av1Plane? Alpha, Av1EncodeSettings Settings) ToPicture(
        PixelBuffer source,
        AvifEncoderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        Av1EncodeSettings settings = AvifCodec.Settings(source.Format, options);
        var reader = new SampleReader(source);
        var range = new YuvRange(settings.BitDepth, settings.FullRange);
        int width = source.Width;
        int height = source.Height;
        var y = new Av1Plane(width, height, settings.BitDepth);

        if (settings.Layout == Av1ChromaLayout.Mono)
        {
            for (int j = 0; j < height; j++)
            {
                if ((j & 1) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                for (int i = 0; i < width; i++)
                    y.Samples[j * width + i] = (ushort)range.YToUnorm(reader.Normalized(i, j, 0));
            }

            return (new Av1Picture(y, null, null, Av1ChromaLayout.Mono), null, settings);
        }

        (int subX, int subY) = settings.Layout switch
        {
            Av1ChromaLayout.Y420 => (1, 1),
            Av1ChromaLayout.Y422 => (1, 0),
            _ => (0, 0),
        };
        int chromaWidth = (width + subX) >> subX;
        int chromaHeight = (height + subY) >> subY;
        var u = new Av1Plane(chromaWidth, chromaHeight, settings.BitDepth);
        var v = new Av1Plane(chromaWidth, chromaHeight, settings.BitDepth);
        bool identity = settings.MatrixCoefficients == 0;
        (float kr, float kg, float kb) = Coefficients(settings.MatrixCoefficients);
        Span<float> blockU = stackalloc float[4];
        Span<float> blockV = stackalloc float[4];

        for (int outerJ = 0; outerJ < height; outerJ += 2)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int outerI = 0; outerI < width; outerI += 2)
            {
                int blockW = outerI + 1 >= width ? 1 : 2;
                int blockH = outerJ + 1 >= height ? 1 : 2;
                for (int bJ = 0; bJ < blockH; bJ++)
                {
                    for (int bI = 0; bI < blockW; bI++)
                    {
                        int i = outerI + bI;
                        int j = outerJ + bJ;
                        float r = reader.Normalized(i, j, 0);
                        float g = reader.Normalized(i, j, 1);
                        float b = reader.Normalized(i, j, 2);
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

                        y.Samples[j * width + i] = (ushort)range.YToUnorm(pixelY);
                        if (settings.Layout == Av1ChromaLayout.Y444)
                        {
                            u.Samples[j * chromaWidth + i] = (ushort)range.UvToUnorm(pixelU, identity);
                            v.Samples[j * chromaWidth + i] = (ushort)range.UvToUnorm(pixelV, identity);
                        }

                        blockU[bJ * 2 + bI] = pixelU;
                        blockV[bJ * 2 + bI] = pixelV;
                    }
                }

                if (settings.Layout == Av1ChromaLayout.Y420)
                {
                    float sumU = 0.0f;
                    float sumV = 0.0f;
                    for (int bJ = 0; bJ < blockH; bJ++)
                    {
                        for (int bI = 0; bI < blockW; bI++)
                        {
                            sumU += blockU[bJ * 2 + bI];
                            sumV += blockV[bJ * 2 + bI];
                        }
                    }

                    float total = blockW * blockH;
                    int at = (outerJ >> 1) * chromaWidth + (outerI >> 1);
                    u.Samples[at] = (ushort)range.UvToUnorm((float)(sumU / total), identity);
                    v.Samples[at] = (ushort)range.UvToUnorm((float)(sumV / total), identity);
                }
                else if (settings.Layout == Av1ChromaLayout.Y422)
                {
                    for (int bJ = 0; bJ < blockH; bJ++)
                    {
                        float sumU = 0.0f;
                        float sumV = 0.0f;
                        for (int bI = 0; bI < blockW; bI++)
                        {
                            sumU += blockU[bJ * 2 + bI];
                            sumV += blockV[bJ * 2 + bI];
                        }

                        float total = blockW;
                        int at = (outerJ + bJ) * chromaWidth + (outerI >> 1);
                        u.Samples[at] = (ushort)range.UvToUnorm((float)(sumU / total), identity);
                        v.Samples[at] = (ushort)range.UvToUnorm((float)(sumV / total), identity);
                    }
                }
            }
        }

        Av1Plane? alpha = source.Format.AlphaMode != AlphaMode.None ? Alpha(reader, settings.BitDepth) : null;
        return (new Av1Picture(y, u, v, settings.Layout), alpha, settings);
    }

    // avifReformatAlpha: copied at the same depth, else rescaled through a single-precision fraction of its maximum.
    private static Av1Plane Alpha(SampleReader reader, int depth)
    {
        var alpha = new Av1Plane(reader.Width, reader.Height, depth);
        int destinationMaximum = (1 << depth) - 1;
        float destinationMaximumF = destinationMaximum;
        int alphaChannel = reader.Channels - 1;
        for (int j = 0; j < reader.Height; j++)
        {
            for (int i = 0; i < reader.Width; i++)
            {
                int value = reader.Sample(i, j, alphaChannel);
                if (reader.Depth != depth)
                {
                    float fraction = (float)(value / reader.MaximumF);
                    value = Math.Clamp((int)(float)(0.5f + (float)(fraction * destinationMaximumF)), 0, destinationMaximum);
                }

                alpha.Samples[j * reader.Width + i] = (ushort)value;
            }
        }

        return alpha;
    }

    // avifCalcYUVCoefficients for the matrices AvifMatrix offers: kr and kb from matrixCoefficientsTables, kg from them.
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

    // The source's interleaved samples, 8 or 16 bits in host order, as integers and as fractions of their maximum.
    private readonly ref struct SampleReader
    {
        private readonly PixelBuffer _buffer;

        internal SampleReader(PixelBuffer buffer)
        {
            _buffer = buffer;
            Width = buffer.Width;
            Height = buffer.Height;
            Channels = buffer.Format.ChannelCount;
            Depth = buffer.Format.SampleType == SampleType.UInt16 ? 16 : 8;
            MaximumF = (1 << Depth) - 1;
        }

        internal int Width { get; }

        internal int Height { get; }

        internal int Channels { get; }

        internal int Depth { get; }

        internal float MaximumF { get; }

        internal int Sample(int x, int y, int channel)
        {
            ReadOnlySpan<byte> row = _buffer.GetRow(0, y);
            int index = x * Channels + channel;
            return Depth == 16 ? MemoryMarshal.Cast<byte, ushort>(row)[index] : row[index];
        }

        internal float Normalized(int x, int y, int channel) => (float)(Sample(x, y, channel) / MaximumF);
    }
}
