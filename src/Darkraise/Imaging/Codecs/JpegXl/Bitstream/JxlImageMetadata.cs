// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/image_metadata.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Color;

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

internal enum JxlExtraChannelType : uint
{
    Alpha = 0,
    Depth = 1,
    SpotColor = 2,
    SelectionMask = 3,
    Black = 4,
    Cfa = 5,
    Thermal = 6,
    Unknown = 15,
    Optional = 16,
}

internal readonly record struct JxlBitDepth(bool FloatingPoint, uint BitsPerSample, uint ExponentBitsPerSample)
{
    public static JxlBitDepth Read(JxlFields fields)
    {
        bool floating = fields.Bool(false);
        if (!floating)
        {
            uint bits = fields.U32(JxlU32.Val(8), JxlU32.Val(10), JxlU32.Val(12), JxlU32.BitsOffset(6, 1), 8);
            if (bits > 31)
            {
                throw JxlImageMetadata.Malformed($"has {bits} bits per integer sample");
            }

            return new JxlBitDepth(false, bits, 0);
        }

        uint sampleBits = fields.U32(JxlU32.Val(32), JxlU32.Val(16), JxlU32.Val(24), JxlU32.BitsOffset(6, 1), 32);
        uint exponentBits = fields.Bits(4, 7) + 1;
        long mantissaBits = (long)sampleBits - exponentBits - 1;
        if (exponentBits is < 2 or > 8 || mantissaBits is < 2 or > 23)
        {
            throw JxlImageMetadata.Malformed(
                $"has a floating-point sample of {sampleBits} bits with {exponentBits} exponent bits"
            );
        }

        return new JxlBitDepth(true, sampleBits, exponentBits);
    }
}

internal sealed record JxlExtraChannelInfo(
    JxlExtraChannelType Type,
    JxlBitDepth BitDepth,
    int DimShift,
    string Name,
    bool AlphaAssociated,
    float[] SpotColor,
    uint CfaChannel
)
{
    public static JxlExtraChannelInfo Read(JxlFields fields)
    {
        if (fields.AllDefault())
        {
            fields = JxlFields.Defaults;
        }

        uint type = fields.Enum((uint)JxlExtraChannelType.Alpha);
        var bitDepth = JxlBitDepth.Read(fields);
        uint dimShift = fields.U32(JxlU32.Val(0), JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(3, 1), 0);
        if (dimShift > 3)
        {
            throw JxlImageMetadata.Malformed($"has an extra channel dimension shift of {dimShift}");
        }

        string name = fields.Name();
        bool alphaAssociated = (type == (uint)JxlExtraChannelType.Alpha ? fields : JxlFields.Defaults).Bool(false);
        var spot = type == (uint)JxlExtraChannelType.SpotColor ? fields : JxlFields.Defaults;
        float[] spotColor = [spot.F16(0), spot.F16(0), spot.F16(0), spot.F16(0)];
        uint cfaChannel = (type == (uint)JxlExtraChannelType.Cfa ? fields : JxlFields.Defaults).U32(
            JxlU32.Val(1),
            JxlU32.BitsOffset(2, 0),
            JxlU32.BitsOffset(4, 3),
            JxlU32.BitsOffset(8, 19),
            1
        );
        if (type > (uint)JxlExtraChannelType.Optional || type is >= 7 and <= (uint)JxlExtraChannelType.Unknown)
        {
            throw JxlImageMetadata.Malformed($"has an extra channel of unknown type {type}");
        }

        return new JxlExtraChannelInfo(
            (JxlExtraChannelType)type,
            bitDepth,
            (int)dimShift,
            name,
            alphaAssociated,
            spotColor,
            cfaChannel
        );
    }
}

internal readonly record struct JxlAnimationHeader(uint TpsNumerator, uint TpsDenominator, uint NumLoops, bool HaveTimecodes)
{
    public static JxlAnimationHeader Read(JxlFields fields) =>
        new(
            fields.U32(JxlU32.Val(100), JxlU32.Val(1000), JxlU32.BitsOffset(10, 1), JxlU32.BitsOffset(30, 1), 1),
            fields.U32(JxlU32.Val(1), JxlU32.Val(1001), JxlU32.BitsOffset(8, 1), JxlU32.BitsOffset(10, 1), 1),
            fields.U32(JxlU32.Val(0), JxlU32.BitsOffset(3, 0), JxlU32.BitsOffset(16, 0), JxlU32.BitsOffset(32, 0), 0),
            fields.Bool(false)
        );
}

internal readonly record struct JxlToneMappingInfo(
    float IntensityTarget,
    float MinNits,
    bool RelativeToMaxDisplay,
    float LinearBelow
)
{
    public const float DefaultIntensityTarget = 255;

    public static JxlToneMappingInfo Default => new(DefaultIntensityTarget, 0, false, 0);

    public static JxlToneMappingInfo Read(JxlFields fields)
    {
        if (fields.AllDefault())
        {
            return Default;
        }

        float intensityTarget = fields.F16(DefaultIntensityTarget);
        if (intensityTarget <= 0)
        {
            throw JxlImageMetadata.Malformed("has an invalid intensity target");
        }

        float minNits = fields.F16(0);
        if (minNits < 0 || minNits > intensityTarget)
        {
            throw JxlImageMetadata.Malformed("has invalid minimum nits");
        }

        bool relative = fields.Bool(false);
        float linearBelow = fields.F16(0);
        if (linearBelow < 0 || (relative && linearBelow > 1))
        {
            throw JxlImageMetadata.Malformed("has an invalid linear_below");
        }

        return new JxlToneMappingInfo(intensityTarget, minNits, relative, linearBelow);
    }
}

// CustomTransformData with OpsinInverseMatrix: the XYB inverse (a row-major 3x3 matrix, three biases), the four
// quantization biases and the upsampling weights of the 2x, 4x and 8x filters.
internal sealed record JxlCustomTransform(
    float[] InverseMatrix,
    float[] OpsinBiases,
    float[] QuantBiases,
    float[] Upsampling2Weights,
    float[] Upsampling4Weights,
    float[] Upsampling8Weights
)
{
    public static JxlCustomTransform Default { get; } = Read(JxlFields.Defaults, xybEncoded: true);

    public static JxlCustomTransform Read(JxlFields fields, bool xybEncoded)
    {
        if (fields.AllDefault())
        {
            fields = JxlFields.Defaults;
        }

        var opsin = xybEncoded ? fields : JxlFields.Defaults;
        if (opsin.AllDefault())
        {
            opsin = JxlFields.Defaults;
        }

        float[] matrix = ReadF16s(opsin, JxlOpsinParams.DefaultInverseOpsinMatrix);
        float[] biases = ReadF16s(opsin, JxlOpsinParams.DefaultOpsinBiases);
        float[] quantBiases = ReadF16s(opsin, JxlOpsinParams.DefaultQuantBiases);
        uint mask = fields.Bits(3, 0);
        return new JxlCustomTransform(
            matrix,
            biases,
            quantBiases,
            ReadF16s((mask & 1) != 0 ? fields : JxlFields.Defaults, JxlUpsamplingWeights.Upsampling2),
            ReadF16s((mask & 2) != 0 ? fields : JxlFields.Defaults, JxlUpsamplingWeights.Upsampling4),
            ReadF16s((mask & 4) != 0 ? fields : JxlFields.Defaults, JxlUpsamplingWeights.Upsampling8)
        );
    }

    private static float[] ReadF16s(JxlFields fields, ReadOnlySpan<float> defaults)
    {
        float[] values = new float[defaults.Length];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = fields.F16(defaults[i]);
        }

        return values;
    }
}

// ImageMetadata (§A.6). Sizes are kept in long: a ratio can make a width twice the largest height.
internal sealed record JxlImageMetadata(
    int Orientation,
    (long Width, long Height)? IntrinsicSize,
    (long Width, long Height)? PreviewSize,
    JxlAnimationHeader? Animation,
    JxlBitDepth BitDepth,
    bool Modular16BitBufferSufficient,
    IReadOnlyList<JxlExtraChannelInfo> ExtraChannels,
    bool XybEncoded,
    JxlColorEncoding ColorEncoding,
    JxlToneMappingInfo ToneMapping
)
{
    private const uint GammaMul = JxlColorEncoding.GammaMul;
    private const uint MaxGamma = 8192;

    private static readonly JxlU32 Size0 = JxlU32.BitsOffset(9, 1);
    private static readonly JxlU32 Size1 = JxlU32.BitsOffset(13, 1);
    private static readonly JxlU32 Size2 = JxlU32.BitsOffset(18, 1);
    private static readonly JxlU32 Size3 = JxlU32.BitsOffset(30, 1);

    public bool AllDefault { get; init; }

    public JxlExtraChannelInfo? Find(JxlExtraChannelType type) => ExtraChannels.FirstOrDefault(info => info.Type == type);

    // OutputEncodingInfo::SetFromMetadata (dec_xyb.cc): the encoding decoded pixels are in. An XYB image whose encoding
    // CanOutputToColorEncoding refuses (an ICC profile, an unknown transfer, a gray one off D65) is output in linear
    // sRGB, gray when the original is.
    public JxlColorEncoding OutputEncoding =>
        OutputIsOriginal ? ColorEncoding : JxlColorEncoding.LinearSrgb(ColorEncoding.ColorSpace == JxlColorSpace.Gray);

    // color_encoding_is_original: whether OutputEncoding is the image's own encoding.
    public bool OutputIsOriginal =>
        !(
            XybEncoded
            && (
                ColorEncoding.WantIcc
                || ColorEncoding.Transfer == JxlTransfer.Unknown
                || (ColorEncoding.ColorSpace == JxlColorSpace.Gray && ColorEncoding.WhitePoint != JxlWhitePoint.D65)
            )
        );

    // The metadata and, in colorEncoding, the bits of its ColorEncoding bundle (empty at the end when all_default).
    public static JxlImageMetadata Read(JxlFields fields, out JxlBitRange colorEncoding)
    {
        if (fields.AllDefault())
        {
            long end = fields.IsReading ? fields.Reader.Position : 0;
            colorEncoding = new JxlBitRange(end, end);
            return ReadFields(JxlFields.Defaults, out _) with { AllDefault = true };
        }

        return ReadFields(fields, out colorEncoding);
    }

    private static JxlImageMetadata ReadFields(JxlFields fields, out JxlBitRange colorEncoding)
    {
        bool extraFields = fields.Bool(false);
        var extra = extraFields ? fields : JxlFields.Defaults;
        int orientation = (int)extra.Bits(3, 0) + 1;
        (long, long)? intrinsic = extra.Bool(false) ? ReadSize(fields) : null;
        (long, long)? preview = extra.Bool(false) ? ReadPreviewSize(fields) : null;
        JxlAnimationHeader? animation = extra.Bool(false) ? JxlAnimationHeader.Read(fields) : null;
        var bitDepth = JxlBitDepth.Read(fields);
        bool modular16 = fields.Bool(true);
        uint count = fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(12, 1), 0);
        var extraChannels = new JxlExtraChannelInfo[count];
        for (int i = 0; i < extraChannels.Length; i++)
        {
            extraChannels[i] = JxlExtraChannelInfo.Read(fields);
        }

        bool xybEncoded = fields.Bool(true);
        long colorStart = fields.IsReading ? fields.Reader.Position : 0;
        var color = ReadColorEncoding(fields);
        colorEncoding = new JxlBitRange(colorStart, fields.IsReading ? fields.Reader.Position : 0);
        var toneMapping = extraFields ? JxlToneMappingInfo.Read(fields) : JxlToneMappingInfo.Default;
        fields.SkipExtensions();
        return new JxlImageMetadata(
            orientation,
            intrinsic,
            preview,
            animation,
            bitDepth,
            modular16,
            extraChannels,
            xybEncoded,
            color,
            toneMapping
        );
    }

    // SizeHeader (headers.cc): a height, then a width or a fixed aspect ratio of the height.
    public static (long Width, long Height) ReadSize(JxlFields fields)
    {
        bool small = fields.Bool(false);
        long height = small ? (fields.Bits(5, 0) + 1L) * 8 : fields.U32(Size0, Size1, Size2, Size3, 1);
        uint ratio = fields.Bits(3, 0);
        if (ratio != 0)
        {
            return (FixedAspectRatio(ratio, height), height);
        }

        long width = small ? (fields.Bits(5, 0) + 1L) * 8 : fields.U32(Size0, Size1, Size2, Size3, 1);
        return (width, height);
    }

    private static (long Width, long Height) ReadPreviewSize(JxlFields fields)
    {
        bool div8 = fields.Bool(false);
        long height = ReadPreviewDimension(fields, div8);
        uint ratio = fields.Bits(3, 0);
        return ratio != 0 ? (FixedAspectRatio(ratio, height), height) : (ReadPreviewDimension(fields, div8), height);
    }

    private static long ReadPreviewDimension(JxlFields fields, bool div8) =>
        div8
            ? fields.U32(JxlU32.Val(16), JxlU32.Val(32), JxlU32.BitsOffset(5, 1), JxlU32.BitsOffset(9, 33), 1) * 8L
            : fields.U32(
                JxlU32.BitsOffset(6, 1),
                JxlU32.BitsOffset(8, 65),
                JxlU32.BitsOffset(10, 321),
                JxlU32.BitsOffset(12, 1345),
                1
            );

    private static long FixedAspectRatio(uint ratio, long height)
    {
        (long numerator, long denominator) = ratio switch
        {
            1 => (1, 1),
            2 => (12, 10),
            3 => (4, 3),
            4 => (3, 2),
            5 => (16, 9),
            6 => (5, 4),
            _ => (2, 1),
        };
        return height * numerator / denominator;
    }

    // ColorEncoding (color_encoding_internal.cc); want_icc leaves everything but the colour space to the profile.
    private static JxlColorEncoding ReadColorEncoding(JxlFields fields)
    {
        if (fields.AllDefault())
        {
            return JxlColorEncoding.Srgb;
        }

        bool wantIcc = fields.Bool(false);
        uint colorSpace = fields.Enum((uint)JxlColorSpace.Rgb);
        if (colorSpace > (uint)JxlColorSpace.Unknown)
        {
            throw Malformed($"has an unknown colour space {colorSpace}");
        }

        var space = (JxlColorSpace)colorSpace;
        var described = wantIcc ? JxlFields.Defaults : fields;
        var white = space == JxlColorSpace.Xyb ? JxlFields.Defaults : described;
        uint whitePoint = white.Enum((uint)JxlWhitePoint.D65);
        if (whitePoint is not (1 or 2 or 10 or 11))
        {
            throw Malformed($"has an unknown white point {whitePoint}");
        }

        JxlCustomXy whiteXy = whitePoint == (uint)JxlWhitePoint.Custom ? ReadCustomXy(white) : default;
        var primariesFields = space is JxlColorSpace.Gray or JxlColorSpace.Xyb ? JxlFields.Defaults : described;
        uint primaries = primariesFields.Enum((uint)JxlPrimaries.Srgb);
        if (primaries is not (1 or 2 or 9 or 11))
        {
            throw Malformed($"has unknown primaries {primaries}");
        }

        JxlCustomXy red = default,
            green = default,
            blue = default;
        if (primaries == (uint)JxlPrimaries.Custom)
        {
            red = ReadCustomXy(primariesFields);
            green = ReadCustomXy(primariesFields);
            blue = ReadCustomXy(primariesFields);
        }

        // An XYB colour space implies gamma 1/3 (CustomTransferFunction::SetImplicit).
        JxlTransfer transfer = JxlTransfer.Gamma;
        uint gamma = GammaMul / 3;
        if (space != JxlColorSpace.Xyb)
        {
            if (described.Bool(false))
            {
                gamma = described.Bits(24, GammaMul);
                if (gamma > GammaMul || (ulong)gamma * MaxGamma < GammaMul)
                {
                    throw Malformed($"has an invalid gamma {gamma}");
                }
            }
            else
            {
                gamma = 0;
                uint value = described.Enum((uint)JxlTransfer.Srgb);
                if (value is not (1 or 2 or 8 or 13 or 16 or 17 or 18))
                {
                    throw Malformed($"has an unknown transfer function {value}");
                }

                transfer = (JxlTransfer)value;
            }
        }

        uint intent = described.Enum((uint)JxlRenderingIntent.Relative);
        if (intent > 3)
        {
            throw Malformed($"has an unknown rendering intent {intent}");
        }

        if (!wantIcc && (space == JxlColorSpace.Unknown || transfer == JxlTransfer.Unknown))
        {
            throw Malformed("has no ICC profile and an unknown colour space or transfer function");
        }

        return new JxlColorEncoding(
            wantIcc,
            space,
            (JxlWhitePoint)whitePoint,
            whiteXy,
            (JxlPrimaries)primaries,
            red,
            green,
            blue,
            transfer,
            gamma,
            (JxlRenderingIntent)intent
        );
    }

    private static JxlCustomXy ReadCustomXy(JxlFields fields)
    {
        int x = UnpackSigned(ReadCustomValue(fields));
        int y = UnpackSigned(ReadCustomValue(fields));
        return new JxlCustomXy(x, y);
    }

    private static uint ReadCustomValue(JxlFields fields) =>
        fields.U32(
            JxlU32.BitsOffset(19, 0),
            JxlU32.BitsOffset(19, 524288),
            JxlU32.BitsOffset(20, 1048576),
            JxlU32.BitsOffset(21, 2097152),
            0
        );

    private static int UnpackSigned(uint value) => (int)(value >> 1) ^ -(int)(value & 1);

    internal static MalformedFileException Malformed(string what) => new($"The JPEG XL header {what}.");
}

// The default weights of the 2x, 4x and 8x upsampling filters (image_metadata.cc, CustomTransformData).
internal static class JxlUpsamplingWeights
{
    public static ReadOnlySpan<float> Upsampling2 =>
        [
            -0.01716200f,
            -0.03452303f,
            -0.04022174f,
            -0.02921014f,
            -0.00624645f,
            0.14111091f,
            0.28896755f,
            0.00278718f,
            -0.01610267f,
            0.56661550f,
            0.03777607f,
            -0.01986694f,
            -0.03144731f,
            -0.01185068f,
            -0.00213539f,
        ];

    public static ReadOnlySpan<float> Upsampling4 =>
        [
            -0.02419067f,
            -0.03491987f,
            -0.03693351f,
            -0.03094285f,
            -0.00529785f,
            -0.01663432f,
            -0.03556863f,
            -0.03888905f,
            -0.03516850f,
            -0.00989469f,
            0.23651958f,
            0.33392945f,
            -0.01073543f,
            -0.01313181f,
            -0.03556694f,
            0.13048175f,
            0.40103025f,
            0.03951150f,
            -0.02077584f,
            0.46914198f,
            -0.00209270f,
            -0.01484589f,
            -0.04064806f,
            0.18942530f,
            0.56279892f,
            0.06674400f,
            -0.02335494f,
            -0.03551682f,
            -0.00754830f,
            -0.02267919f,
            -0.02363578f,
            0.00315804f,
            -0.03399098f,
            -0.01359519f,
            -0.00091653f,
            -0.00335467f,
            -0.01163294f,
            -0.01610294f,
            -0.00974088f,
            -0.00191622f,
            -0.01095446f,
            -0.03198464f,
            -0.04455121f,
            -0.02799790f,
            -0.00645912f,
            0.06390599f,
            0.22963888f,
            0.00630981f,
            -0.01897349f,
            0.67537268f,
            0.08483369f,
            -0.02534994f,
            -0.02205197f,
            -0.01667999f,
            -0.00384443f,
        ];

    public static ReadOnlySpan<float> Upsampling8 =>
        [
            -0.02928613f,
            -0.03706353f,
            -0.03783812f,
            -0.03324558f,
            -0.00447632f,
            -0.02519406f,
            -0.03752601f,
            -0.03901508f,
            -0.03663285f,
            -0.00646649f,
            -0.02066407f,
            -0.03838633f,
            -0.04002101f,
            -0.03900035f,
            -0.00901973f,
            -0.01626393f,
            -0.03954148f,
            -0.04046620f,
            -0.03979621f,
            -0.01224485f,
            0.29895328f,
            0.35757708f,
            -0.02447552f,
            -0.01081748f,
            -0.04314594f,
            0.23903219f,
            0.41119301f,
            -0.00573046f,
            -0.01450239f,
            -0.04246845f,
            0.17567618f,
            0.45220643f,
            0.02287757f,
            -0.01936783f,
            -0.03583255f,
            0.11572472f,
            0.47416733f,
            0.06284440f,
            -0.02685066f,
            0.42720050f,
            -0.02248939f,
            -0.01155273f,
            -0.04562755f,
            0.28689496f,
            0.49093869f,
            -0.00007891f,
            -0.01545926f,
            -0.04562659f,
            0.21238920f,
            0.53980934f,
            0.03369474f,
            -0.02070211f,
            -0.03866988f,
            0.14229550f,
            0.56593398f,
            0.08045181f,
            -0.02888298f,
            -0.03680918f,
            -0.00542229f,
            -0.02920477f,
            -0.02788574f,
            -0.02118180f,
            -0.03942402f,
            -0.00775547f,
            -0.02433614f,
            -0.03193943f,
            -0.02030828f,
            -0.04044014f,
            -0.01074016f,
            -0.01930822f,
            -0.03620399f,
            -0.01974125f,
            -0.03919545f,
            -0.01456093f,
            -0.00045072f,
            -0.00360110f,
            -0.01020207f,
            -0.01231907f,
            -0.00638988f,
            -0.00071592f,
            -0.00279122f,
            -0.00957115f,
            -0.01288327f,
            -0.00730937f,
            -0.00107783f,
            -0.00210156f,
            -0.00890705f,
            -0.01317668f,
            -0.00813895f,
            -0.00153491f,
            -0.02128481f,
            -0.04173044f,
            -0.04831487f,
            -0.03293190f,
            -0.00525260f,
            -0.01720322f,
            -0.04052736f,
            -0.05045706f,
            -0.03607317f,
            -0.00738030f,
            -0.01341764f,
            -0.03965629f,
            -0.05151616f,
            -0.03814886f,
            -0.01005819f,
            0.18968273f,
            0.33063684f,
            -0.01300105f,
            -0.01372950f,
            -0.04017465f,
            0.13727832f,
            0.36402234f,
            0.01027890f,
            -0.01832107f,
            -0.03365072f,
            0.08734506f,
            0.38194295f,
            0.04338228f,
            -0.02525993f,
            0.56408126f,
            0.00458352f,
            -0.01648227f,
            -0.04887868f,
            0.24585519f,
            0.62026135f,
            0.04314807f,
            -0.02213737f,
            -0.04158014f,
            0.16637289f,
            0.65027023f,
            0.09621636f,
            -0.03101388f,
            -0.04082742f,
            -0.00904519f,
            -0.02790922f,
            -0.02117818f,
            0.00798662f,
            -0.03995711f,
            -0.01243427f,
            -0.02231705f,
            -0.02946266f,
            0.00992055f,
            -0.03600283f,
            -0.01684920f,
            -0.00111684f,
            -0.00411204f,
            -0.01297130f,
            -0.01723725f,
            -0.01022545f,
            -0.00165306f,
            -0.00313110f,
            -0.01218016f,
            -0.01763266f,
            -0.01125620f,
            -0.00231663f,
            -0.01374149f,
            -0.03797620f,
            -0.05142937f,
            -0.03117307f,
            -0.00581914f,
            -0.01064003f,
            -0.03608089f,
            -0.05272168f,
            -0.03375670f,
            -0.00795586f,
            0.09628104f,
            0.27129991f,
            -0.00353779f,
            -0.01734151f,
            -0.03153981f,
            0.05686230f,
            0.28500998f,
            0.02230594f,
            -0.02374955f,
            0.68214326f,
            0.05018048f,
            -0.02320852f,
            -0.04383616f,
            0.18459474f,
            0.71517975f,
            0.10805613f,
            -0.03263677f,
            -0.03637639f,
            -0.01394373f,
            -0.02511203f,
            -0.01728636f,
            0.05407331f,
            -0.02867568f,
            -0.01893131f,
            -0.00240854f,
            -0.00446511f,
            -0.01636187f,
            -0.02377053f,
            -0.01522848f,
            -0.00333334f,
            -0.00819975f,
            -0.02964169f,
            -0.04499287f,
            -0.02745350f,
            -0.00612408f,
            0.02727416f,
            0.19446600f,
            0.00159832f,
            -0.02232473f,
            0.74982506f,
            0.11452620f,
            -0.03348048f,
            -0.01605681f,
            -0.02070339f,
            -0.00458223f,
        ];
}
