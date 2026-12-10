using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;

namespace Darkraise.AotTests.Modules;

// Resizes of one literal image, compared with the bytes the JIT run gave. Lanczos3's kernel calls Math.Sin and linear
// light the sRGB curve, whose last bit can differ between C runtimes, so those results may be one level off; the
// polynomial filters must match exactly.
internal static class ResamplingChecks
{
    private const int SourceWidth = 9;
    private const int SourceHeight = 7;

    // Straight-alpha RGBA, alpha cycling through 0, 255, 255, 128, 37, 255 and 200.
    private const string Source =
        "942A08009DD8C2FFB74262FF88E3078071E80C25362BFFFFD70ADCC8B71D690012BC58FF"
        + "6EB9BCFF90A02B80F25AF725E5535DFF5BA564C83A2A3200DA138DFF8FA937FFBD939C80"
        + "E86F84254C363DFFFC79A8C84833C40055E611FF1CD5C9FF0B53738006711D25E32FB1FF"
        + "08C1FBC86212260087EE64FFEB976EFF2E3456807A813325D75406FFE3AFD4C854D32300"
        + "7A97D9FFD1991AFF91370C8047AADC257F5428FFAC3A78C8F1E68B0002ADC1FF0C48CDFF"
        + "680F5880E6D82925D78DF5FF5A9887C82C731F00FEC109FFE9D295FFA3D0B2809A8CAE25"
        + "52C615FFD6F482C88E2DC4006F874AFFBD38ECFF3D8EE28003128425387EF0FF15D028C8";

    private static readonly (string Label, ResampleOptions Options, SizeI Size, int Tolerance, string Pinned)[] Cases =
    [
        (
            "Nearest 4x3",
            new() { Filter = ResampleFilter.Nearest },
            new(4, 3),
            0,
            "90A02B80E5535DFF3A2A32008FA937FF62122600EB976EFF7A813325E3AFD4C8E6D829255A9887C8FEC109FFA3D0B280"
        ),
        (
            "Box 4x3",
            new() { Filter = ResampleFilter.Box },
            new(4, 3),
            0,
            "88C0A1A0B473579F952FBBA666AC58A0728684A7A4975C9F6F7A599F6B71BEA78AB0479B9681A5A8C3A082A049AA9F9B"
        ),
        (
            "Bilinear 4x3",
            new() { Filter = ResampleFilter.Bilinear },
            new(4, 3),
            0,
            "8F9A9198A8865B9C705DAAA3837C76A8739691A2A29460A580805D9E88749F9894A462AA927F88A3A98A86A345A0A2A4"
        ),
        (
            "Bicubic 4x3",
            new() { Filter = ResampleFilter.Bicubic },
            new(4, 3),
            0,
            "8E9A939AAC89549D6E59AFA38D7A71A6748E90A2A69757A579864AA08C6FA99998A962A8937990A1BA8981A340A6A7A5"
        ),
        (
            "Mitchell 4x3",
            new() { Filter = ResampleFilter.Mitchell },
            new(4, 3),
            0,
            "8F9A9297A5895C9E735DA6A2877978A7789190A3A1945CA37F8456A08870A39A91A763AB977D8AA2AB8686A245A2A1A4"
        ),
        (
            "Lanczos3 4x3",
            new() { Filter = ResampleFilter.Lanczos3 },
            new(4, 3),
            1,
            "9095949AA98E53A0675AB3A0957370A7778992A3A89652A3778E40A2956CAE999BAE63A89576909FBF8383A539ACA9A4"
        ),
        (
            "Lanczos3 linear 13x11",
            new() { Filter = ResampleFilter.Lanczos3, LinearLight = true },
            new(13, 11),
            1,
            "7AD4CA0096F4D781A3C2B6FFB7506BFF999C2DB900FF00307CFF0019003EFFD48035F4FFE000E4A800FF000000D20054"
                + "1BBA5BFF5CB5C1888FD5B8A8A5CAA9ACAC57808CCB7A57C8C5A439C4619A69650000FF50B800EBACE024B2F0BB8E6FA2"
                + "43C3278F4ABB6AB971BABFFF7AA787CC8B83005DFF52FF1EFF00859BCB6F57FF5BAD60D600FF0022FF00A345D13485FF"
                + "9D9846FF94AC58C0D578B07ECAADA64A495E1FBD843B4AFEFF3DB59AFF00FF1C5FBB005E59DE2EFF35E4A5F94BB6C9AF"
                + "672A6E840082004FC06F8E9FE430B6FFAACFFF2E00008260726361CAD2B48FFFF9B89D84A3CA005343DF18C700E2B7D6"
                + "5CB1B3CF9B553CAAE479AE40FF6BD658EF18A7AE18C2F8DD0099FF3D4DFF001C7EF25FECD1C36EFFE4706BDE2E345680"
                + "0065861AD450006FD85B36FFE09EBAF3E7C4F361E8C8F90054ADECFFB3A5B7DED4AA00A452C10099BBC25E70CB6D819E"
                + "79034AEE73006AA8CB000037D200004B8FAAC3F05899CEFE0031CEA3777AD5D7B49282E4D38716E0C200A4AA3D35FE3C"
                + "009C6D417B6300C4BA724DFFE591749ED9FFCC2B00C9B9AC008DC0F8430CD2E16F007F8E6C5F003CF0A9CC53DA88F5F5"
                + "A292C4FF00983E6400850006FFBA00B2F8C55BFFE7D69BEBB3D7AB9E6BB7B651951CCC2D46A200BF95DB0089F7FFCD59"
                + "E6A2FF77898F91E76D8180DDC92CFF70DEA9BC9DE0C769BDD6C09CA790A0DEBB54B0C6944FE8005C35C604FFAADF68FF"
                + "EAFF8899A000E9000076007C947991FFBC39EAFF7662FCB40073D2210000CC181463FADC2BA1C9FF00D600D2"
        ),
    ];

    internal static void Register(List<Check> checks) =>
        checks.Add(new("Imaging/Resampling", "resizes match pinned bytes", Resizes));

    private static void Resizes(CheckContext context)
    {
        using PixelBuffer source = PixelBuffer.Wrap(
            Convert.FromHexString(Source),
            SourceWidth,
            SourceHeight,
            PixelFormat.Rgba8,
            SourceWidth * 4
        );
        List<string> failures = [];
        foreach (var (label, options, size, tolerance, pinned) in Cases)
        {
            using PixelBuffer resized = Resampler.Resize(source, size, options);
            byte[] bytes = Bytes(resized);
            int difference = Pins.MaxDifference(bytes, Convert.FromHexString(pinned));
            if (difference > tolerance)
                failures.Add($"{label}: {Convert.ToHexString(bytes)} (off by {difference})");

            foreach (int chunk in (int[])[1, 2, 5])
            {
                byte[] streamed = Streamed(source, size, options, chunk);
                context.Require(streamed.AsSpan().SequenceEqual(bytes), $"{label} in chunks of {chunk} rows differs");
            }
        }
        context.Require(failures.Count == 0, string.Join("; ", failures));
    }

    private static byte[] Streamed(PixelBuffer source, SizeI size, ResampleOptions options, int chunk)
    {
        using BufferSink buffer = new();
        using (ResamplingSink sink = new(buffer, size, options))
        {
            var extent = new RectI(0, 0, source.Width, source.Height);
            sink.Begin(new ImageHeader(new SizeI(source.Width, source.Height), source.Format, 1, null, extent));
            int stride = source.GetStride(0);
            for (int y = 0; y < source.Height; y += chunk)
            {
                int rows = Math.Min(chunk, source.Height - y);
                sink.WriteRows(0, y, rows, source.GetPlane(0).Span.Slice(y * stride, rows * stride), stride);
            }
        }
        using PixelBuffer result = buffer.TakeBuffer();
        return Bytes(result);
    }

    private static byte[] Bytes(PixelBuffer buffer)
    {
        int rowBytes = buffer.Width * 4;
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return bytes;
    }
}

internal static class Pins
{
    // The largest difference between two byte strings, or int.MaxValue when their lengths differ.
    internal static int MaxDifference(ReadOnlySpan<byte> got, ReadOnlySpan<byte> pinned)
    {
        if (got.Length != pinned.Length)
            return int.MaxValue;
        int worst = 0;
        for (int i = 0; i < got.Length; i++)
            worst = Math.Max(worst, Math.Abs(got[i] - pinned[i]));
        return worst;
    }
}
