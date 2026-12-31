using System.Runtime.InteropServices;
using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The demosaic methods: every width must give the scalar rows, on noise with flat and saturated parts, at sizes that leave a
// tail in every row, and for X-Trans over more than one tile.
internal static partial class SimdChecks
{
    private const string RawModule = "Imaging/Formats/Raw";

    private static readonly RawMosaic s_bayer = new(2, 2, [0, 1, 1, 2]);

    private static readonly RawMosaic s_xTrans = new(
        6,
        6,
        [1, 1, 0, 1, 1, 2, 1, 1, 2, 1, 1, 0, 2, 0, 1, 0, 2, 1, 1, 1, 2, 1, 1, 0, 1, 1, 0, 1, 1, 2, 0, 2, 1, 2, 0, 1]
    );

    // The camera's matrix of the mosaics of conformance/raw-dng, as LibRaw gives it.
    private static readonly float[] s_rgbCam =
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

    private static void RegisterRaw(List<Check> checks)
    {
        checks.Add(new(RawModule, "simd RawDemosaic.Run on Bayer mosaics", BayerDemosaic));
        checks.Add(new(RawModule, "simd RawDemosaic.Run on X-Trans mosaics", XTransDemosaic));
    }

    private static void BayerDemosaic(CheckContext context)
    {
        foreach (DemosaicMethod method in Enum.GetValues<DemosaicMethod>())
        {
            Demosaic(context, s_bayer, method, 41, 37);
            Demosaic(context, s_bayer, method, 300, 70);
        }
    }

    private static void XTransDemosaic(CheckContext context)
    {
        foreach (DemosaicMethod method in Enum.GetValues<DemosaicMethod>())
            Demosaic(context, s_xTrans, method, 41, 47);
        Demosaic(context, s_xTrans, DemosaicMethod.Fast, 531, 41);
        Demosaic(context, s_xTrans, DemosaicMethod.Best, 531, 41);
    }

    private static void Demosaic(CheckContext context, RawMosaic pattern, DemosaicMethod method, int width, int height)
    {
        var random = new Random(9280 + width);
        var samples = new ushort[width * height];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (i / 97 % 3) switch
            {
                0 => (ushort)random.Next(65536),
                1 => (ushort)(20_000 + random.Next(400)),
                _ => random.Next(2) == 0 ? ushort.MaxValue : ushort.MinValue,
            };
        }

        ushort[] scalar = Rows(SimdWidth.Scalar);
        foreach (SimdWidth simd in (SimdWidth[])[SimdWidth.V128, SimdWidth.V256])
        {
            SimdHarness.Agree<ushort>(
                context,
                $"{method} of a {pattern.Columns}x{pattern.Rows} pattern at {width}x{height}",
                simd,
                scalar,
                Rows(simd),
                NaNRule.BitExact
            );
        }

        ushort[] Rows(SimdWidth simd)
        {
            byte[] buffer = CodecBuffers.Rent(samples.Length * sizeof(ushort));
            MemoryMarshal.AsBytes(samples.AsSpan()).CopyTo(buffer);
            using var mosaic = new RawPicture(buffer, 0, width * sizeof(ushort), width, height, 1, pattern);
            var rgb = new ushort[samples.Length * 3];
            RawDemosaic.Run(
                mosaic,
                new DemosaicOptions(method, [2, 1, 1.6f], s_rgbCam),
                (y, _, rows) => rows.CopyTo(rgb.AsSpan(y * width * 3)),
                new RawDecodeContext(DecodeLimits.Default, 1, CancellationToken.None),
                samples.Length * sizeof(ushort),
                simd
            );
            return rgb;
        }
    }
}
