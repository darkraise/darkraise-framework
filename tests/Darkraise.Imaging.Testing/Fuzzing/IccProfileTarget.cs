using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>icc-profile</c> target: the whole input is the profile, with no selector byte. Each run parses it under
/// <see cref="MaxProfileBytes"/>, then for every intent the profile supports links it to sRGB as a source and from
/// sRGB as a target at 16 bits and converts 64 fixed pixels; the first supported intent runs at 8 bits too, through
/// the fast table. A parse or link may refuse with a <c>FileFormatException</c> of the three kinds; anything else is
/// a finding.
/// </summary>
/// <remarks>
/// The colour module rents nothing from <c>CodecBuffers</c>, so the request budgets are nominal. The heap ceiling:
/// the reader holds a profile's tables to at most four bytes per profile byte (<c>IccTableBudget</c>), so four times
/// <see cref="MaxProfileBytes"/>, plus <see cref="FixedTableBytes"/> for what no profile byte pays for: the largest
/// fast table (17⁴ nodes of four floats, about 1.3 MiB), the sampled tone curves of a link, the pixel buffers and the
/// pipeline's stages, with room to spare. The built-in sRGB's written data (<c>ColorProfile.WrittenData</c>) is read
/// once per process, by the first run that links it, and that read of a profile of under 1 KiB is counted in
/// <see cref="FixedTableBytes"/> rather than linked ahead: under a campaign, instrumented code may run only once the
/// fuzzer's trace map exists, so nothing runs before the first input.
/// The slowest corpus profile under the ceiling, <c>cases/profiles/cmyk-lutab.icc</c> (237,476 bytes, a
/// <c>lutAToB</c>/<c>lutBToA</c> CMYK profile; <c>seeds/fuzz-worst.icc</c>), takes about 73 ms in a Debug build and
/// allocates 1.3 MB; the 2.3 MB <c>cmyk-lut16.icc</c> is over the ceiling and returns before the parser.
/// </remarks>
public static class IccProfileTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger profile returns before the parser.</summary>
    public const int MaxProfileBytes = 1_048_576;

    /// <summary>The heap a run may allocate whatever the profile's size.</summary>
    public const long FixedTableBytes = 16_777_216;

    private const int Pixels = 64;

    /// <summary>Called before each conversion with <c>"transform"</c> and the intent as an integer.</summary>
    [ThreadStatic]
    internal static Action<string, int>? RunHook;

    public static FuzzTarget Target { get; } =
        TargetFor(static (bytes, limits, token) => ColorProfile.Read(bytes, limits, token));

    internal static FuzzTarget TargetFor(Func<ReadOnlyMemory<byte>, ColorProfileLimits, CancellationToken, ColorProfile> parse) =>
        new(
            "icc-profile",
            ["Darkraise.Imaging.Color"],
            [
                "src/Darkraise/Imaging/Color/Icc",
                "src/Darkraise/Imaging/Color/ColorConversionOptions.cs",
                "src/Darkraise/Imaging/Color/ColorProfile.cs",
                "src/Darkraise/Imaging/Color/ColorProfileId.cs",
                "src/Darkraise/Imaging/Color/ColorProfileLimits.cs",
                "src/Darkraise/Imaging/Color/ColorTransform.cs",
                "src/Darkraise/Imaging/Color/IPixelDepth.cs",
                "src/Darkraise/Imaging/Color/Matrix3.cs",
                "src/Darkraise/Imaging/Color/ProfileClass.cs",
                "src/Darkraise/Imaging/Color/RenderingIntent.cs",
                "src/Darkraise/Imaging/Color/Srgb.cs",
                "src/Darkraise/Imaging/Color/ToneCurve.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs",
                "src/Darkraise/Imaging/Pixels/PixelFormat.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/IccProfileTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 65_536,
                IdentifyBudget: 262_144,
                BufferBudget: 655_360,
                HeapCeiling: (4L * MaxProfileBytes) + FixedTableBytes
            ),
            "icc-profile.dict",
            false,
            (input, context) => Run(input, context, parse),
            static error => error is MalformedFileException or UnsupportedFormatException or LimitExceededException
        );

    private static void Run(
        ReadOnlyMemory<byte> input,
        FuzzContext context,
        Func<ReadOnlyMemory<byte>, ColorProfileLimits, CancellationToken, ColorProfile> parse
    )
    {
        if (input.IsEmpty || input.Length > MaxProfileBytes)
            return;
        var limits = new ColorProfileLimits { MaxProfileBytes = MaxProfileBytes };
        ColorProfile profile = parse(input, limits, context.CancellationToken);
        context.MarkIdentifyDone();

        // An XYZ profile pairs with an Rgb-model format holding X, Y and Z, at 16 bits only.
        ColorModel model = profile.ColorSpace switch
        {
            ColorSpaceClass.Gray => ColorModel.Gray,
            ColorSpaceClass.Cmyk => ColorModel.Cmyk,
            ColorSpaceClass.Lab => ColorModel.Lab,
            _ => ColorModel.Rgb,
        };
        PixelFormat srgb16 = Format(ColorModel.Rgb, SampleType.UInt16);
        PixelFormat own16 = Format(model, SampleType.UInt16);
        bool narrow = profile.ColorSpace != ColorSpaceClass.Xyz;
        bool first = true;
        foreach (RenderingIntent intent in Enum.GetValues<RenderingIntent>())
        {
            var options = new ColorConversionOptions { Intent = intent };
            bool source = profile.CanBeSource(intent);
            bool target = profile.CanBeTarget(intent);
            if (!source && !target)
                continue;
            RunHook?.Invoke("transform", (int)intent);
            if (source)
                Convert(ColorTransform.Create(profile, own16, ColorProfile.SRgb, srgb16, options), own16);
            if (target)
                Convert(ColorTransform.Create(ColorProfile.SRgb, srgb16, profile, own16, options), srgb16);
            if (first && narrow)
            {
                PixelFormat own8 = Format(model, SampleType.UInt8);
                PixelFormat srgb8 = Format(ColorModel.Rgb, SampleType.UInt8);
                if (source)
                    Convert(ColorTransform.Create(profile, own8, ColorProfile.SRgb, srgb8, options), own8);
                else
                    Convert(ColorTransform.Create(ColorProfile.SRgb, srgb8, profile, own8, options), srgb8);
            }
            first = false;
        }
    }

    private static PixelFormat Format(ColorModel model, SampleType depth) =>
        new(model, depth, AlphaMode.None, model == ColorModel.Rgb ? ChannelOrder.Rgb : ChannelOrder.None);

    // 64 fixed pixels: every byte a deterministic function of its index, so a run is repeatable.
    private static void Convert(ColorTransform transform, PixelFormat from)
    {
        var source = new byte[Pixels * from.BytesPerPixel(0)];
        for (int i = 0; i < source.Length; i++)
            source[i] = (byte)((i * 37) + (i >> 3));
        var destination = new byte[Pixels * 16];
        transform.Transform(source, destination, Pixels);
    }
}
