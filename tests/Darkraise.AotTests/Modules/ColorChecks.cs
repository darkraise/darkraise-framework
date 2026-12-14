using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// Two profiles written from literal tag values, conversions through them and the built-ins, and the table machinery
// of Color/Icc, compared with the values the JIT run gave. The sRGB curves and Lab's cube roots go through Math.Pow
// and Math.Cbrt, whose last bit can differ between C runtimes, so integer results may be a level off and floats carry
// a tolerance; the grid interpolates in fixed point and must match exactly.
internal static class ColorChecks
{
    private static readonly RenderingIntent[] Intents =
    [
        RenderingIntent.Perceptual,
        RenderingIntent.RelativeColorimetric,
        RenderingIntent.Saturation,
        RenderingIntent.AbsoluteColorimetric,
    ];

    // The A2B0 grid of the CMYK profile: two points per ink, cyan slowest, Lab in the v2 16-bit encoding of a simple
    // ink model over sRGB (any black ink, or all three colour inks, is black).
    private static readonly ushort[] CmykGrid =
    [
        0xFF00,
        0x8001,
        0x7FFA,
        0x0000,
        0x8000,
        0x8000,
        0xF8E6,
        0x7040,
        0xDD60,
        0x0000,
        0x8000,
        0x8000,
        0x996F,
        0xDD8E,
        0x437A,
        0x0000,
        0x8000,
        0x8000,
        0x8A72,
        0xD0D1,
        0xC5E1,
        0x0000,
        0x8000,
        0x8000,
        0xE732,
        0x4D56,
        0x7103,
        0x0000,
        0x8000,
        0x8000,
        0xDFF0,
        0x30B7,
        0xD0FA,
        0x0000,
        0x8000,
        0x8000,
        0x4B66,
        0xC44D,
        0x0FF2,
        0x0000,
        0x8000,
        0x8000,
        0x0000,
        0x8000,
        0x8000,
        0x0000,
        0x8000,
        0x8000,
    ];

    private static readonly byte[] RgbPixels = Convert.FromHexString("204080FF00FF0080FFFFFF00336699C0");
    private static readonly byte[] CmykPixels = Convert.FromHexString("00000000FF000000408020101A1A1AE6");
    private static readonly float[] LabPixels = [50f, 20f, -30f, 90f, -5f, 10f, 25f, 0f, 0f];

    private static readonly string P3Pinned = "274378FF4CFB7580FFFFFF003C6892C0";
    private static readonly string Cmyk8Pinned = "FFFFFF00FFFFD39ADE1B1C1C";
    private static readonly ushort[] Cmyk16Pinned = [65534, 65535, 65534, 0, 65535, 65535, 54149, 39625, 57130, 6708, 6967, 6956];
    private static readonly float[] LabPinned =
    [
        0.5211631f,
        0.4236613f,
        0.6683904f,
        0.8735935f,
        0.89784896f,
        0.8115472f,
        0.23251402f,
        0.23251091f,
        0.23245563f,
    ];
    private static readonly double[] BlackPointPinned =
    [
        -1.889361042856673E-09,
        0,
        4.04100270756189E-09,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
    ];
    private static readonly float[] GridPinned = [0.5803159f, 0.39830625f, 0.51635003f];
    private static readonly float[] LinkedPinned =
    [
        0.8271053f,
        0.606281f,
        0.8722302f,
        0.8271053f,
        0.606281f,
        0.8722302f,
        0.8271053f,
        0.606281f,
        0.8722302f,
        0.8183571f,
        0.6120335f,
        0.8592004f,
    ];

    private static readonly PixelFormat RgbFloat = new(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);
    private static readonly PixelFormat LabFloat = new(ColorModel.Lab, SampleType.Float32);

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Imaging/Color", "profiles parse, convert and write", Profiles));
        checks.Add(new("Imaging/Color/Icc", "table profiles link and interpolate", Tables));
    }

    private static void Profiles(CheckContext context)
    {
        byte[] matrixBytes = MatrixProfile();
        ColorProfile matrix = ColorProfile.Parse(matrixBytes);
        context.Require(matrix.IsMatrixShaper && matrix.ColorSpace == ColorSpaceClass.Rgb, "the matrix profile parses");
        context.Require(matrix.ProfileClass == ProfileClass.Display, $"the matrix profile's class is {matrix.ProfileClass}");
        context.Require(matrix.Description == "aot matrix", $"the matrix profile's description is {matrix.Description}");

        ColorProfile cmyk = ColorProfile.Parse(CmykProfile());
        context.Require(!cmyk.IsMatrixShaper && cmyk.ColorSpace == ColorSpaceClass.Cmyk, "the CMYK profile parses");
        context.Require(cmyk.ProfileClass == ProfileClass.Output, $"the CMYK profile's class is {cmyk.ProfileClass}");
        foreach (RenderingIntent intent in Intents)
            context.Require(cmyk.CanBeSource(intent), $"the CMYK profile is no source under {intent}");

        List<string> failures = [];
        byte[] p3 = Converted(ColorProfile.SRgb, PixelFormat.Bgra8, ColorProfile.DisplayP3, PixelFormat.Bgra8, RgbPixels, 4);
        Compare(failures, "sRGB to Display P3 at Bgra8", p3, Convert.FromHexString(P3Pinned), 1);

        byte[] cmyk8 = Converted(cmyk, PixelFormat.Cmyk8, ColorProfile.SRgb, PixelFormat.Rgb8, CmykPixels, 4);
        Compare(failures, "CMYK to sRGB at 8 bits", cmyk8, Convert.FromHexString(Cmyk8Pinned), 1);

        ushort[] wideCmyk = [.. CmykPixels.Select(b => (ushort)(b * 257))];
        byte[] cmyk16Bytes = Converted(
            cmyk,
            PixelFormat.Cmyk16,
            ColorProfile.SRgb,
            PixelFormat.Rgb16,
            MemoryMarshal.AsBytes(wideCmyk.AsSpan()).ToArray(),
            4
        );
        ushort[] cmyk16 = MemoryMarshal.Cast<byte, ushort>(cmyk16Bytes).ToArray();
        Compare(failures, "CMYK to sRGB at 16 bits", cmyk16, Cmyk16Pinned, 2);

        byte[] labBytes = Converted(
            ColorProfile.LabD50,
            LabFloat,
            ColorProfile.SRgb,
            RgbFloat,
            MemoryMarshal.AsBytes(LabPixels.AsSpan()).ToArray(),
            3
        );
        Compare(failures, "Lab to sRGB at Float32", MemoryMarshal.Cast<byte, float>(labBytes).ToArray(), LabPinned, 1e-5);
        context.Require(failures.Count == 0, string.Join("; ", failures));

        foreach (
            ColorProfile builtIn in (ColorProfile[])
                [ColorProfile.SRgb, ColorProfile.AdobeRgbCompatible, ColorProfile.DisplayP3, ColorProfile.LabD50]
        )
        {
            ColorProfile parsed = ColorProfile.Parse(builtIn.ToIcc());
            context.Require(ReferenceEquals(parsed, builtIn), $"{builtIn.Id} does not parse back to itself");
        }

        // Cut inside the tag table: a cut inside one tag's data only drops that tag.
        bool refused = false;
        try
        {
            ColorProfile.Parse(matrixBytes.AsMemory(0, 140));
        }
        catch (MalformedFileException)
        {
            refused = true;
        }
        context.Require(refused, "a truncated profile parses");
    }

    private static void Tables(CheckContext context)
    {
        ColorProfile cmyk = ColorProfile.Parse(CmykProfile());
        List<string> failures = [];

        List<double> blackPoints = [];
        foreach (RenderingIntent intent in Intents)
        {
            var (x, y, z) = IccBlackPoint.Detect(cmyk, intent);
            blackPoints.AddRange([x, y, z]);
        }
        Compare(failures, "black points", [.. blackPoints], BlackPointPinned, 1e-6);

        ushort[] words = new ushort[27 * 3];
        for (int i = 0; i < words.Length; i++)
            words[i] = (ushort)((i * 40503) & 0xFFFF);
        var grid = new IccGrid([3, 3, 3], 3, words, trilinear: false);
        float[] interpolated = new float[3];
        grid.Evaluate([0.3f, 0.65f, 0.9f], interpolated);
        Compare(failures, "tetrahedral interpolation", interpolated, GridPinned, 0);

        List<float> linked = [];
        foreach (RenderingIntent intent in Intents)
        {
            IccPipeline pipeline = IccLink.Build(cmyk, ColorProfile.SRgb, intent, blackPointCompensation: true);
            float[] rgb = new float[3];
            pipeline.Evaluate([0.25f, 0.5f, 0.125f, 0.0625f], rgb, 1);
            linked.AddRange(rgb);
        }
        Compare(failures, "linked CMYK to sRGB per intent", [.. linked], LinkedPinned, 1e-5);
        context.Require(failures.Count == 0, string.Join("; ", failures));
    }

    private static byte[] Converted(
        ColorProfile source,
        PixelFormat sourceFormat,
        ColorProfile target,
        PixelFormat targetFormat,
        byte[] pixels,
        int count
    )
    {
        ColorTransform transform = ColorTransform.Create(source, sourceFormat, target, targetFormat);
        byte[] result = new byte[targetFormat.MinStride(0, count)];
        transform.Transform(pixels, result, count);
        return result;
    }

    private static void Compare(List<string> failures, string label, byte[] got, byte[] pinned, int tolerance)
    {
        int difference = Pins.MaxDifference(got, pinned);
        if (difference > tolerance)
            failures.Add($"{label}: {Convert.ToHexString(got)} (off by {difference})");
    }

    private static void Compare(List<string> failures, string label, ushort[] got, ushort[] pinned, int tolerance)
    {
        bool same = got.Length == pinned.Length && got.Zip(pinned).All(p => Math.Abs(p.First - p.Second) <= tolerance);
        if (!same)
            failures.Add($"{label}: {string.Join(", ", got)}");
    }

    private static void Compare(List<string> failures, string label, float[] got, float[] pinned, double tolerance)
    {
        bool same = got.Length == pinned.Length && got.Zip(pinned).All(p => Math.Abs(p.First - p.Second) <= tolerance);
        if (!same)
            failures.Add($"{label}: {string.Join(", ", got.Select(v => v.ToString("R", CultureInfo.InvariantCulture) + "f"))}");
    }

    private static void Compare(List<string> failures, string label, double[] got, double[] pinned, double tolerance)
    {
        bool same = got.Length == pinned.Length && got.Zip(pinned).All(p => Math.Abs(p.First - p.Second) <= tolerance);
        if (!same)
            failures.Add($"{label}: {string.Join(", ", got.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))}");
    }

    // A version 2 display profile: sRGB's colourants adapted to D50 and a gamma 1.8 curve on each channel.
    private static byte[] MatrixProfile()
    {
        byte[] curve = [.. Tag("curv", 1), 0x01, 0xCD];
        return Profile(
            "mntr",
            "RGB ",
            "XYZ ",
            ("desc", Description("aot matrix")),
            ("wtpt", Tag("XYZ ", 0x0000F6D6, 0x00010000, 0x0000D32D)),
            ("rXYZ", Tag("XYZ ", 0x00006FA3, 0x000038F6, 0x00000391)),
            ("gXYZ", Tag("XYZ ", 0x00006294, 0x0000B785, 0x000018DC)),
            ("bXYZ", Tag("XYZ ", 0x000024A1, 0x00000F85, 0x0000B6D4)),
            ("rTRC", curve),
            ("gTRC", curve),
            ("bTRC", curve)
        );
    }

    // A version 2 output profile whose only table is a lut16 A2B0 over CmykGrid, with identity curves, and a paper
    // white that is not D50, so the absolute intent differs from the relative one.
    private static byte[] CmykProfile()
    {
        byte[] lut = new byte[52 + (2 * ((4 * 2) + CmykGrid.Length + (3 * 2)))];
        Encoding.ASCII.GetBytes("mft2", lut);
        lut[8] = 4;
        lut[9] = 3;
        lut[10] = 2;
        for (int i = 0; i < 9; i++)
            BinaryPrimitives.WriteInt32BigEndian(lut.AsSpan(12 + (i * 4)), i % 4 == 0 ? 0x00010000 : 0);
        BinaryPrimitives.WriteUInt16BigEndian(lut.AsSpan(48), 2);
        BinaryPrimitives.WriteUInt16BigEndian(lut.AsSpan(50), 2);
        int at = 52;
        foreach (ushort word in IdentityCurves(4).Concat(CmykGrid).Concat(IdentityCurves(3)))
        {
            BinaryPrimitives.WriteUInt16BigEndian(lut.AsSpan(at), word);
            at += 2;
        }
        return Profile(
            "prtr",
            "CMYK",
            "Lab ",
            ("desc", Description("aot cmyk")),
            ("wtpt", Tag("XYZ ", 0x0000F333, 0x00010000, 0x0000CCCD)),
            ("A2B0", lut)
        );
    }

    private static IEnumerable<ushort> IdentityCurves(int channels) =>
        Enumerable.Range(0, channels).SelectMany(_ => (ushort[])[0x0000, 0xFFFF]);

    private static byte[] Profile(
        string deviceClass,
        string colorSpace,
        string connectionSpace,
        params (string Signature, byte[] Data)[] tags
    )
    {
        const int header = 128;
        int position = header + 4 + (tags.Length * 12);
        List<(byte[] Data, int Offset)> placed = [];
        int[] offsets = new int[tags.Length];
        for (int i = 0; i < tags.Length; i++)
        {
            int at = placed.FindIndex(p => ReferenceEquals(p.Data, tags[i].Data));
            if (at < 0)
            {
                placed.Add((tags[i].Data, position));
                at = placed.Count - 1;
                position += (tags[i].Data.Length + 3) & ~3;
            }
            offsets[i] = placed[at].Offset;
        }

        byte[] profile = new byte[position];
        BinaryPrimitives.WriteUInt32BigEndian(profile, (uint)position);
        profile[8] = 2;
        profile[9] = 0x10;
        Encoding.ASCII.GetBytes(deviceClass, profile.AsSpan(12));
        Encoding.ASCII.GetBytes(colorSpace, profile.AsSpan(16));
        Encoding.ASCII.GetBytes(connectionSpace, profile.AsSpan(20));
        Encoding.ASCII.GetBytes("acsp", profile.AsSpan(36));
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(68), 0x0000F6D6);
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(72), 0x00010000);
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(76), 0x0000D32D);
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(header), (uint)tags.Length);
        for (int i = 0; i < tags.Length; i++)
        {
            Span<byte> entry = profile.AsSpan(header + 4 + (i * 12), 12);
            Encoding.ASCII.GetBytes(tags[i].Signature, entry);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], (uint)offsets[i]);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], (uint)tags[i].Data.Length);
        }
        foreach (var (data, offset) in placed)
            data.CopyTo(profile, offset);
        return profile;
    }

    // A tag of the type, a reserved word, then the words.
    private static byte[] Tag(string type, params int[] words)
    {
        byte[] tag = new byte[8 + (words.Length * 4)];
        Encoding.ASCII.GetBytes(type, tag);
        for (int i = 0; i < words.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8 + (i * 4)), words[i]);
        return tag;
    }

    // A textDescriptionType tag with its ASCII part only.
    private static byte[] Description(string text)
    {
        byte[] tag = new byte[8 + 4 + text.Length + 1 + 4 + 4 + 2 + 1 + 67];
        Encoding.ASCII.GetBytes("desc", tag);
        BinaryPrimitives.WriteUInt32BigEndian(tag.AsSpan(8), (uint)(text.Length + 1));
        Encoding.ASCII.GetBytes(text, tag.AsSpan(12));
        return tag;
    }
}
