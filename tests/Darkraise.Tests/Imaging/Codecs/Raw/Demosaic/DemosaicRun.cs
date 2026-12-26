using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Demosaic;

// Runs the interpolation over samples in an array, and holds the receiver to its contract.
internal static class DemosaicRun
{
    // The camera matrix of every demosaic- case, as raw_reference facts prints it.
    public static readonly float[] RgbCam =
    [
        1.96439219f,
        -1.11971116f,
        0.155318886f,
        0,
        -0.241160378f,
        1.67375576f,
        -0.432595342f,
        0,
        0.0138864918f,
        -0.549781203f,
        1.53589475f,
        0,
    ];

    // The same cases' as-shot gains.
    public static readonly float[] ShotGains = [2, 1, 1.60000002f];

    public static readonly float[] UnityGains = [1, 1, 1];

    public static readonly RawMosaic Rggb = new(2, 2, [0, 1, 1, 2]);

    public static readonly RawMosaic XTrans = new(
        6,
        6,
        [1, 1, 0, 1, 1, 2, 1, 1, 2, 1, 1, 0, 2, 0, 1, 0, 2, 1, 1, 1, 2, 1, 1, 0, 1, 1, 0, 1, 1, 2, 0, 2, 1, 2, 0, 1]
    );

    public static RawPicture Picture(ReadOnlySpan<ushort> samples, int width, int height, RawMosaic pattern)
    {
        byte[] buffer = CodecBuffers.Rent(width * height * 2);
        MemoryMarshal.AsBytes(samples[..(width * height)]).CopyTo(buffer);
        return new RawPicture(buffer, 0, width * 2, width, height, 1, pattern);
    }

    public static ushort[] Interpolate(
        ReadOnlySpan<ushort> samples,
        int width,
        int height,
        RawMosaic pattern,
        DemosaicMethod method,
        float[]? gains = null,
        int workers = 1,
        SimdWidth? simd = null,
        float[]? rgbCam = null
    )
    {
        using RawPicture picture = Picture(samples, width, height, pattern);
        ushort[] rgb = new ushort[width * height * 3];
        int next = 0;
        RawDemosaic.Run(
            picture,
            new DemosaicOptions(method, gains ?? UnityGains, rgbCam ?? RgbCam),
            (y, rowCount, rows) =>
            {
                Assert.Equal(next, y);
                Assert.InRange(rowCount, 1, RawDemosaic.MaxBandRows);
                Assert.Equal(rowCount * width * 3, rows.Length);
                rows.CopyTo(rgb.AsSpan(y * width * 3));
                next = y + rowCount;
            },
            RawCorpusCase.Context(workers),
            samples.Length * sizeof(ushort),
            simd ?? SimdSupport.Detected
        );
        Assert.Equal(height, next);
        return rgb;
    }

    // LibRaw's "shot" references hold every sample times its gain over the largest gain, so times 1, 0.5 and 0.8. This gives
    // the picture in camera colour that they stand for: those gains divided out and rounded, and the stored samples as they
    // were.
    public static ushort[] WithoutShotGains(
        ReadOnlySpan<ushort> reference,
        ReadOnlySpan<ushort> stored,
        int width,
        RawMosaic pattern
    )
    {
        double[] inverses = [1, 2, 1.25];
        ushort[] rgb = new ushort[reference.Length];
        for (int i = 0; i < rgb.Length; i++)
            rgb[i] = (ushort)Math.Min(Math.Floor(reference[i] * inverses[i % 3] + 0.5), 65535);
        for (int i = 0; i < stored.Length; i++)
            rgb[i * 3 + pattern.ColorAt(i % width, i / width)] = stored[i];
        return rgb;
    }

    // dcraw and LibRaw leave red and blue 0 in a corner whose three neighbours are green like itself; the nearest red and blue
    // samples count there instead.
    public static void ClearLoneCorners(Span<ushort> rgb, int width, int height, RawMosaic pattern)
    {
        foreach (
            (int x, int y, int left, int top) in new[]
            {
                (0, 0, 0, 0),
                (width - 1, 0, width - 2, 0),
                (0, height - 1, 0, height - 2),
                (width - 1, height - 1, width - 2, height - 2),
            }
        )
        {
            if (Enumerable.Range(0, 4).All(i => pattern.ColorAt(left + i % 2, top + i / 2) == 1))
                rgb[(y * width + x) * 3] = rgb[(y * width + x) * 3 + 2] = 0;
        }
    }
}
