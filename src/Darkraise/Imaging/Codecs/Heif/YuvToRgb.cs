// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/reformat.c, src/alpha.c, src/colr.c, src/read.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Heif;

// avifImageYUVToRGB as libavif's built-in code runs it (no libyuv) with avifRGBImageSetDefaults' options: bilinear
// chroma upsampling, 8-bit RGB from 8-bit images and 16-bit RGB above, gray from monochrome, straight alpha, limited
// range alpha first widened as avifImageLimitedToFullAlpha does. libavif converts 4:4:4 YUV coefficients (and 8-bit
// full-range identity, by copying) in a fast routine and everything else in a slow one; they give the same colour but
// unmultiply a premultiplied image differently (the fast one after quantising, in integers; the slow one before, in
// floats), so both routines are kept. Chroma deeper or shallower than luma is first brought to the luma depth.
internal static partial class YuvToRgb
{
    private const int BandRows = 16;

    internal static PixelFormat OutputFormat(YuvLayout layout, int lumaDepth, bool hasAlpha)
    {
        bool wide = lumaDepth > 8;
        return layout == YuvLayout.Mono
            ? hasAlpha
                ? wide
                    ? PixelFormat.GrayAlpha16
                    : PixelFormat.GrayAlpha8
                : wide
                    ? PixelFormat.Gray16
                    : PixelFormat.Gray8
            : hasAlpha
                ? wide
                    ? PixelFormat.Rgba16
                    : PixelFormat.Rgba8
                : wide
                    ? PixelFormat.Rgb16
                    : PixelFormat.Rgb8;
    }

    // Region is in the cropped image's coordinates; the header reports the cropped size and the orientation.
    internal static void Convert(
        YuvPlanes planes,
        YuvPlanes? alpha,
        bool premultiplied,
        CicpColour colourDescription,
        HeifTransforms transforms,
        RectI? region,
        byte[]? iccProfile,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(planes);
        ArgumentNullException.ThrowIfNull(colourDescription);
        ArgumentNullException.ThrowIfNull(transforms);
        ArgumentNullException.ThrowIfNull(sink);
        CheckPlanes(planes);
        if (alpha is not null)
        {
            CheckPlanes(alpha);
            if (alpha.Width != planes.Width || alpha.Height != planes.Height)
            {
                throw new UnsupportedFormatException(
                    $"The alpha image is {alpha.Width}x{alpha.Height}, its colour image {planes.Width}x{planes.Height}; alpha of another size is not supported."
                );
            }

            if (alpha.LumaDepth != planes.LumaDepth)
            {
                throw new UnsupportedFormatException(
                    $"The alpha image is {alpha.LumaDepth}-bit, its colour image {planes.LumaDepth}-bit; alpha of another depth is not supported."
                );
            }
        }

        var whole = new RectI(0, 0, planes.Width, planes.Height);
        RectI crop = transforms.CleanAperture ?? whole;
        if (crop.IsEmpty || RectI.Intersect(crop, whole) != crop)
        {
            throw new ArgumentOutOfRangeException(nameof(transforms), $"The clean aperture {crop} leaves the {whole} image.");
        }

        var cropped = new RectI(0, 0, crop.Width, crop.Height);
        RectI extent = region is { } r ? RectI.Intersect(r, cropped) : cropped;
        if (extent.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(
                nameof(region),
                $"The region {region} misses the {crop.Width}x{crop.Height} image."
            );
        }

        var state = new State(planes, alpha, premultiplied, colourDescription);
        PixelFormat format = OutputFormat(planes.Layout, planes.LumaDepth, alpha is not null);
        sink.Begin(new ImageHeader(new SizeI(crop.Width, crop.Height), format, transforms.Orientation, iccProfile, extent));

        int width = extent.Width;
        int stride = width * format.BytesPerPixel(0);
        byte[] band = CodecBuffers.Rent(stride * Math.Min(BandRows, extent.Height));
        var rows = new RowBuffers(width);
        try
        {
            for (int top = 0; top < extent.Height; top += BandRows)
            {
                CodecCheckpoints.Check(CodecCheckpoints.HeifConvertBand, top, cancellationToken);
                int count = Math.Min(BandRows, extent.Height - top);
                for (int k = 0; k < count; k++)
                {
                    Span<byte> row = band.AsSpan(k * stride, stride);
                    state.Row(crop.Y + extent.Y + top + k, crop.X + extent.X, rows, row);
                }

                sink.WriteRows(0, top, count, band.AsSpan(0, count * stride), stride);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }

    private static void CheckPlanes(YuvPlanes planes)
    {
        if (planes.Width < 1 || planes.Height < 1)
            throw new ArgumentException($"Planes of {planes.Width}x{planes.Height} cannot be converted.", nameof(planes));

        // HEVC Main 10 also allows 9-bit samples, which a valid file can carry.
        if (planes.LumaDepth is not (8 or 10 or 12) || planes.ChromaDepth is not (8 or 10 or 12))
        {
            throw new UnsupportedFormatException(
                $"Samples of {planes.LumaDepth} bits (luma) and {planes.ChromaDepth} bits (chroma) are not supported; 8, 10 and 12 are."
            );
        }

        long luma = (long)planes.Width * planes.Height;
        long chroma = (long)planes.ChromaWidth * planes.ChromaHeight;
        bool mono = planes.Layout == YuvLayout.Mono;
        if (
            planes.Y.Length < luma
            || (!mono && (planes.U is null || planes.V is null || planes.U.Length < chroma || planes.V.Length < chroma))
        )
        {
            throw new ArgumentException(
                $"The {planes.Layout} planes are shorter than {planes.Width}x{planes.Height} needs.",
                nameof(planes)
            );
        }
    }

    private enum Mode
    {
        Coefficients,
        Identity,
        YCgCo,
    }

    // A row's samples between the reads and the stores: Y, Cb and Cr as libavif's unorm floats, the quantised colour,
    // and the alpha channel at the output depth.
    private sealed class RowBuffers(int width)
    {
        public float[] Y { get; } = new float[width];
        public float[] Cb { get; } = new float[width];
        public float[] Cr { get; } = new float[width];
        public ushort[] R { get; } = new ushort[width];
        public ushort[] G { get; } = new ushort[width];
        public ushort[] B { get; } = new ushort[width];
        public ushort[] A { get; } = new ushort[width];
    }

    private sealed class State
    {
        private readonly YuvPlanes _planes;
        private readonly YuvPlanes? _alpha;
        private readonly bool _unmultiply;
        private readonly Mode _mode;
        private readonly MatrixCoefficients _coefficients;
        private readonly float[] _tableY;
        private readonly float[] _tableUV;
        private readonly int _depth;
        private readonly int _maxChannel;
        private readonly int _rgbDepth;
        private readonly float _rgbMax;
        private readonly bool _fast;
        private readonly bool _identityCopy;
        private readonly int _shiftX;
        private readonly int _shiftY;

        public State(YuvPlanes planes, YuvPlanes? alpha, bool premultiplied, CicpColour colour)
        {
            _planes = planes;
            _alpha = alpha;
            _unmultiply = alpha is not null && premultiplied;
            _depth = planes.LumaDepth;
            _maxChannel = (1 << _depth) - 1;
            _rgbDepth = _depth == 8 ? 8 : 16;
            _rgbMax = (1 << _rgbDepth) - 1;
            bool fullRange = colour.FullRange;
            int matrix = colour.Matrix;
            bool ycgco = matrix is 8 or 16 or 17;
            if (matrix is 3 or 10 or 11 or 13 or 14 || matrix >= 18 || matrix < 0 || (ycgco && !fullRange))
            {
                throw new UnsupportedFormatException(
                    $"Matrix coefficients {matrix} in {(fullRange ? "full" : "limited")} range are not supported."
                );
            }

            // YCgCo-Re and YCgCo-Ro need RGB 2 and 1 bits shallower than the coded samples, never the output depth here.
            if (matrix is 16 or 17)
            {
                throw new UnsupportedFormatException(
                    $"Matrix coefficients {matrix} (YCgCo-R) need {_depth - (matrix == 16 ? 2 : 1)}-bit RGB; {_depth}-bit images decode to {_rgbDepth}-bit RGB."
                );
            }

            if (matrix == 0 && planes.Layout is YuvLayout.Y420 or YuvLayout.Y422)
            {
                throw new UnsupportedFormatException(
                    $"The identity matrix needs 4:4:4 or monochrome samples, not {planes.Layout}."
                );
            }

            _mode =
                matrix == 0 ? Mode.Identity
                : matrix == 8 ? Mode.YCgCo
                : Mode.Coefficients;
            _coefficients = _mode == Mode.Coefficients ? Coefficients(matrix, colour.Primaries) : default;

            float biasY = fullRange ? 0f : 16 << (_depth - 8);
            float biasUV = 1 << (_depth - 1);
            float rangeY = fullRange ? _maxChannel : 219 << (_depth - 8);
            float rangeUV = fullRange ? _maxChannel : 224 << (_depth - 8);
            _tableY = new float[_maxChannel + 1];
            for (int cp = 0; cp <= _maxChannel; cp++)
                _tableY[cp] = ((float)cp - biasY) / rangeY;
            if (_mode == Mode.Identity)
            {
                _tableUV = _tableY;
            }
            else
            {
                _tableUV = new float[_maxChannel + 1];
                for (int cp = 0; cp <= _maxChannel; cp++)
                    _tableUV[cp] = ((float)cp - biasUV) / rangeUV;
            }

            bool mono = planes.Layout == YuvLayout.Mono;
            _identityCopy = !mono && _mode == Mode.Identity && _depth == 8 && fullRange && planes.Layout == YuvLayout.Y444;
            _fast = !mono && planes.Layout == YuvLayout.Y444 && (_mode == Mode.Coefficients || _identityCopy);
            _shiftX = planes.Layout is YuvLayout.Y420 or YuvLayout.Y422 ? 1 : 0;
            _shiftY = planes.Layout == YuvLayout.Y420 ? 1 : 0;
        }

        // Writes one output row: image row j, columns x0 to x0 + rows.Y.Length - 1.
        public void Row(int j, int x0, RowBuffers rows, Span<byte> output)
        {
            int width = rows.Y.Length;
            if (_alpha is not null)
                AlphaRow(j, x0, rows.A);
            if (_planes.Layout == YuvLayout.Mono)
            {
                GrayRow(j, x0, rows);
            }
            else if (_identityCopy)
            {
                int at = (j * _planes.Width) + x0;
                for (int i = 0; i < width; i++)
                {
                    rows.R[i] = Clamp(Chroma(_planes.V![at + i]));
                    rows.G[i] = Clamp(_planes.Y[at + i]);
                    rows.B[i] = Clamp(Chroma(_planes.U![at + i]));
                }
            }
            else
            {
                LoadRow(j, x0, rows);
                if (_mode == Mode.Coefficients && !(_unmultiply && !_fast))
                {
                    MatrixRow(rows.Y, rows.Cb, rows.Cr, _coefficients, _rgbMax, rows.R, rows.G, rows.B);
                }
                else
                {
                    SlowColourRow(j, x0, rows);
                }
            }

            if (_fast && _unmultiply)
                UnmultiplyIntegers(rows);
            Store(rows, output);
        }

        private void LoadRow(int j, int x0, RowBuffers rows)
        {
            int width = rows.Y.Length;
            ushort[] yPlane = _planes.Y;
            int lumaRow = j * _planes.Width;
            for (int i = 0; i < width; i++)
                rows.Y[i] = _tableY[Clamp(yPlane[lumaRow + x0 + i])];

            ushort[] u = _planes.U!;
            ushort[] v = _planes.V!;
            int chromaWidth = _planes.ChromaWidth;
            int uvJ = j >> _shiftY;
            if (_planes.Layout == YuvLayout.Y444)
            {
                int at = (uvJ * chromaWidth) + x0;
                for (int i = 0; i < width; i++)
                {
                    rows.Cb[i] = _tableUV[Clamp(Chroma(u[at + i]))];
                    rows.Cr[i] = _tableUV[Clamp(Chroma(v[at + i]))];
                }

                return;
            }

            // The bilinear weights 9, 3, 3 and 1 sixteenths of the nearest chroma sample, its neighbours across and down,
            // and the diagonal one; at an edge with no neighbour the nearest sample stands in for it.
            int imageWidth = _planes.Width;
            int imageHeight = _planes.Height;
            int adjRow =
                j == 0 || (j == imageHeight - 1 && (j % 2) != 0) || _planes.Layout == YuvLayout.Y422 ? 0
                : (j % 2) != 0 ? chromaWidth
                : -chromaWidth;
            int rowStart = uvJ * chromaWidth;
            for (int k = 0; k < width; k++)
            {
                int i = x0 + k;
                int adjCol =
                    i == 0 || (i == imageWidth - 1 && (i % 2) != 0) ? 0
                    : (i % 2) != 0 ? 1
                    : -1;
                int at = rowStart + (i >> _shiftX);
                rows.Cb[k] = Bilinear(u, at, adjCol, adjRow);
                rows.Cr[k] = Bilinear(v, at, adjCol, adjRow);
            }
        }

        private float Bilinear(ushort[] plane, int at, int adjCol, int adjRow)
        {
            float[] t = _tableUV;
            return (t[Clamp(Chroma(plane[at]))] * (9.0f / 16.0f))
                + (t[Clamp(Chroma(plane[at + adjCol]))] * (3.0f / 16.0f))
                + (t[Clamp(Chroma(plane[at + adjRow]))] * (3.0f / 16.0f))
                + (t[Clamp(Chroma(plane[at + adjCol + adjRow]))] * (1.0f / 16.0f));
        }

        // The slow routine's colour: identity and YCgCo, and YUV coefficients when it unmultiplies in floats.
        private void SlowColourRow(int j, int x0, RowBuffers rows)
        {
            int width = rows.Y.Length;
            MatrixCoefficients k = _coefficients;
            for (int i = 0; i < width; i++)
            {
                float y = rows.Y[i];
                float cb = rows.Cb[i];
                float cr = rows.Cr[i];
                float r;
                float g;
                float b;
                if (_mode == Mode.Identity)
                {
                    g = y;
                    b = cb;
                    r = cr;
                }
                else if (_mode == Mode.YCgCo)
                {
                    float t = y - cb;
                    g = y + cb;
                    b = t - cr;
                    r = t + cr;
                }
                else
                {
                    r = y + (k.RCr * cr);
                    b = y + (k.BCb * cb);
                    g = y - ((2 * ((k.KrR * cr) + (k.KbB * cb))) / k.Kg);
                }

                float rc = Clamp01(r);
                float gc = Clamp01(g);
                float bc = Clamp01(b);
                if (_unmultiply)
                {
                    float ac = AlphaFloat(j, x0 + i);
                    if (ac == 0.0f)
                    {
                        rc = 0.0f;
                        gc = 0.0f;
                        bc = 0.0f;
                    }
                    else if (ac < 1.0f)
                    {
                        rc = MathF.Min(rc / ac, 1.0f);
                        gc = MathF.Min(gc / ac, 1.0f);
                        bc = MathF.Min(bc / ac, 1.0f);
                    }
                }

                rows.R[i] = Quantise(rc);
                rows.G[i] = Quantise(gc);
                rows.B[i] = Quantise(bc);
            }
        }

        private void GrayRow(int j, int x0, RowBuffers rows)
        {
            int width = rows.Y.Length;
            int at = (j * _planes.Width) + x0;
            for (int i = 0; i < width; i++)
            {
                float grayc = Clamp01(_tableY[Clamp(_planes.Y[at + i])]);
                if (_unmultiply)
                {
                    float ac = AlphaFloat(j, x0 + i);
                    if (ac == 0.0f)
                        grayc = 0.0f;
                    else if (ac < 1.0f)
                        grayc = MathF.Min(grayc / ac, 1.0f);
                }

                rows.G[i] = Quantise(grayc);
            }
        }

        // avifReformatAlpha: the alpha plane at the output depth, copied at equal depths and rescaled through floats
        // otherwise.
        private void AlphaRow(int j, int x0, ushort[] a)
        {
            int at = (j * _alpha!.Width) + x0;
            float sourceMax = _maxChannel;
            int destinationMax = (1 << _rgbDepth) - 1;
            for (int i = 0; i < a.Length; i++)
            {
                int value = AlphaSample(at + i);
                if (_rgbDepth == _depth)
                {
                    a[i] = (ushort)value;
                }
                else
                {
                    int scaled = (int)(0.5f + ((float)value / sourceMax * (float)destinationMax));
                    a[i] = (ushort)Math.Clamp(scaled, 0, destinationMax);
                }
            }
        }

        private float AlphaFloat(int j, int i)
        {
            int unorm = Math.Min(AlphaSample((j * _alpha!.Width) + i), _maxChannel);
            return Clamp01(unorm / (float)_maxChannel);
        }

        private int AlphaSample(int index)
        {
            int value = _alpha!.Y[index];
            return _alpha.FullRange ? value : LimitedToFullY(_depth, value);
        }

        // avifRGBImageUnpremultiplyAlpha on the quantised row.
        private void UnmultiplyIntegers(RowBuffers rows)
        {
            int max = (1 << _rgbDepth) - 1;
            float maxF = max;
            for (int i = 0; i < rows.A.Length; i++)
            {
                int a = rows.A[i];
                if (a >= max)
                    continue;
                if (a == 0)
                {
                    rows.R[i] = 0;
                    rows.G[i] = 0;
                    rows.B[i] = 0;
                    continue;
                }

                rows.R[i] = Unmultiply(rows.R[i], a, maxF);
                rows.G[i] = Unmultiply(rows.G[i], a, maxF);
                rows.B[i] = Unmultiply(rows.B[i], a, maxF);
            }
        }

        private static ushort Unmultiply(ushort value, int alpha, float maxF)
        {
            float c = MathF.Floor(((float)value * maxF / (float)alpha) + 0.5f);
            return (ushort)MathF.Min(c, maxF);
        }

        private void Store(RowBuffers rows, Span<byte> output)
        {
            bool mono = _planes.Layout == YuvLayout.Mono;
            bool hasAlpha = _alpha is not null;
            int width = rows.Y.Length;
            if (_rgbDepth == 8)
            {
                int o = 0;
                for (int i = 0; i < width; i++)
                {
                    if (mono)
                    {
                        output[o++] = (byte)rows.G[i];
                    }
                    else
                    {
                        output[o++] = (byte)rows.R[i];
                        output[o++] = (byte)rows.G[i];
                        output[o++] = (byte)rows.B[i];
                    }

                    if (hasAlpha)
                        output[o++] = (byte)rows.A[i];
                }

                return;
            }

            Span<ushort> wide = MemoryMarshal.Cast<byte, ushort>(output);
            int w = 0;
            for (int i = 0; i < width; i++)
            {
                if (mono)
                {
                    wide[w++] = rows.G[i];
                }
                else
                {
                    wide[w++] = rows.R[i];
                    wide[w++] = rows.G[i];
                    wide[w++] = rows.B[i];
                }

                if (hasAlpha)
                    wide[w++] = rows.A[i];
            }
        }

        // Chroma brought to the luma depth: a left shift when shallower, a rounded right shift when deeper.
        private int Chroma(int value)
        {
            int d = _planes.ChromaDepth - _depth;
            return d == 0 ? value
                : d < 0 ? value << -d
                : (value + (1 << (d - 1))) >> d;
        }

        private ushort Clamp(int value) => (ushort)Math.Min(value, _maxChannel);

        private ushort Quantise(float value) => (ushort)(0.5f + (value * _rgbMax));
    }

    // AVIF_CLAMP(v, 0, 1) of reformat.c.
    private static float Clamp01(float value) =>
        value < 0.0f ? 0.0f
        : 1.0f < value ? 1.0f
        : value;

    // avifLimitedToFullY: the limited range widened to the full one, rounded, then clamped.
    internal static int LimitedToFullY(int depth, int value)
    {
        (int low, int high) = depth switch
        {
            8 => (16, 235),
            10 => (64, 940),
            _ => (256, 3760),
        };
        int full = (1 << depth) - 1;
        int range = high - low;
        int v = (((value - low) * full) + (range / 2)) / range;
        return Math.Clamp(v, 0, full);
    }

    // avifCalcYUVCoefficients: Kr and Kb of the matrix, from the primaries for matrix 12, BT.601's for any matrix
    // without a table entry; the factors are the ones the conversion multiplies by, in libavif's evaluation order.
    private static MatrixCoefficients Coefficients(int matrix, int primaries)
    {
        (float kr, float kb) = matrix switch
        {
            1 => (0.2126f, 0.0722f),
            4 => (0.30f, 0.11f),
            5 or 6 => (0.299f, 0.114f),
            7 => (0.212f, 0.087f),
            9 => (0.2627f, 0.0593f),
            12 => ChromaticityCoefficients(primaries),
            _ => (0.299f, 0.114f),
        };
        float kg = 1.0f - kr - kb;
        return new MatrixCoefficients(2 * (1 - kr), 2 * (1 - kb), kr * (1 - kr), kb * (1 - kb), kg);
    }

    // avifColorPrimariesComputeYCoeffs over avifColorPrimariesTables (BT.709's values for primaries it lacks).
    private static (float Kr, float Kb) ChromaticityCoefficients(int primaries)
    {
        ReadOnlySpan<float> p = primaries switch
        {
            4 => [0.67f, 0.33f, 0.21f, 0.71f, 0.14f, 0.08f, 0.310f, 0.316f],
            5 => [0.64f, 0.33f, 0.29f, 0.60f, 0.15f, 0.06f, 0.3127f, 0.3290f],
            6 or 7 => [0.630f, 0.340f, 0.310f, 0.595f, 0.155f, 0.070f, 0.3127f, 0.3290f],
            8 => [0.681f, 0.319f, 0.243f, 0.692f, 0.145f, 0.049f, 0.310f, 0.316f],
            9 => [0.708f, 0.292f, 0.170f, 0.797f, 0.131f, 0.046f, 0.3127f, 0.3290f],
            10 => [1.0f, 0.0f, 0.0f, 1.0f, 0.0f, 0.0f, 0.3333f, 0.3333f],
            11 => [0.680f, 0.320f, 0.265f, 0.690f, 0.150f, 0.060f, 0.314f, 0.351f],
            12 => [0.680f, 0.320f, 0.265f, 0.690f, 0.150f, 0.060f, 0.3127f, 0.3290f],
            22 => [0.630f, 0.340f, 0.295f, 0.605f, 0.155f, 0.077f, 0.3127f, 0.3290f],
            _ => [0.64f, 0.33f, 0.3f, 0.6f, 0.15f, 0.06f, 0.3127f, 0.329f],
        };
        float rX = p[0];
        float rY = p[1];
        float gX = p[2];
        float gY = p[3];
        float bX = p[4];
        float bY = p[5];
        float wX = p[6];
        float wY = p[7];
        float rZ = 1.0f - (rX + rY);
        float gZ = 1.0f - (gX + gY);
        float bZ = 1.0f - (bX + bY);
        float wZ = 1.0f - (wX + wY);
        float kr =
            (rY * ((wX * ((gY * bZ) - (bY * gZ))) + (wY * ((bX * gZ) - (gX * bZ))) + (wZ * ((gX * bY) - (bX * gY)))))
            / (wY * ((rX * ((gY * bZ) - (bY * gZ))) + (gX * ((bY * rZ) - (rY * bZ))) + (bX * ((rY * gZ) - (gY * rZ)))));
        float kb =
            (bY * ((wX * ((rY * gZ) - (gY * rZ))) + (wY * ((gX * rZ) - (rX * gZ))) + (wZ * ((rX * gY) - (gX * rY)))))
            / (wY * ((rX * ((gY * bZ) - (bY * gZ))) + (gX * ((bY * rZ) - (rY * bZ))) + (bX * ((rY * gZ) - (gY * rZ)))));
        return (kr, kb);
    }
}
