// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/frame_header.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

internal enum JxlFrameType : uint
{
    Regular = 0,
    Dc = 1,
    ReferenceOnly = 2,
    SkipProgressive = 3,
}

internal enum JxlFrameEncoding
{
    VarDct,
    Modular,
}

internal enum JxlColorTransform
{
    Xyb,
    None,
    YCbCr,
}

internal enum JxlBlendMode : uint
{
    Replace = 0,
    Add = 1,
    Blend = 2,
    AlphaWeightedAdd = 3,
    Mul = 4,
}

internal readonly record struct JxlBlendingInfo(JxlBlendMode Mode, uint AlphaChannel, bool Clamp, uint Source)
{
    public static JxlBlendingInfo Read(JxlFields fields, int extraChannels, bool isPartialFrame)
    {
        uint mode = fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.BitsOffset(2, 3), 0);
        if (mode > (uint)JxlBlendMode.Mul)
        {
            throw new MalformedFileException($"A JPEG XL frame has an unknown blend mode {mode}.");
        }

        var blend = (JxlBlendMode)mode;
        bool usesAlpha = extraChannels > 0 && blend is JxlBlendMode.Blend or JxlBlendMode.AlphaWeightedAdd;
        uint alpha = (usesAlpha ? fields : JxlFields.Defaults).U32(
            JxlU32.Val(0),
            JxlU32.Val(1),
            JxlU32.Val(2),
            JxlU32.BitsOffset(3, 3),
            0
        );
        if (fields.IsReading && usesAlpha && alpha >= extraChannels)
        {
            throw new MalformedFileException($"A JPEG XL frame blends with alpha channel {alpha} of {extraChannels}.");
        }

        bool clamp = (usesAlpha || blend == JxlBlendMode.Mul ? fields : JxlFields.Defaults).Bool(false);
        uint source = (blend != JxlBlendMode.Replace || isPartialFrame ? fields : JxlFields.Defaults).U32(
            JxlU32.Val(0),
            JxlU32.Val(1),
            JxlU32.Val(2),
            JxlU32.Val(3),
            0
        );
        return new JxlBlendingInfo(blend, alpha, clamp, source);
    }
}

// The passes of a progressive frame: shifts per pass and the pass after which each downsampled size is complete.
internal sealed record JxlPasses(int NumPasses, int NumDownsample, uint[] Shift, uint[] Downsample, uint[] LastPass)
{
    public static JxlPasses Read(JxlFields fields)
    {
        int passes = (int)fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.BitsOffset(3, 4), 1);
        var more = passes != 1 ? fields : JxlFields.Defaults;
        int downsamples = (int)more.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.BitsOffset(1, 3), 0);
        if (downsamples > passes)
        {
            throw new MalformedFileException($"A JPEG XL frame has {downsamples} downsampled passes of {passes}.");
        }

        uint[] shift = new uint[passes];
        for (int i = 0; i < passes - 1; i++)
        {
            shift[i] = more.Bits(2, 0);
        }

        uint[] downsample = new uint[downsamples];
        for (int i = 0; i < downsamples; i++)
        {
            downsample[i] = more.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(4), JxlU32.Val(8), 1);
            if (i > 0 && downsample[i] >= downsample[i - 1])
            {
                throw new MalformedFileException("A JPEG XL frame's downsampling factors do not decrease.");
            }
        }

        uint[] lastPass = new uint[downsamples];
        for (int i = 0; i < downsamples; i++)
        {
            lastPass[i] = more.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.BitsOffset(3, 0), 0);
            if ((i > 0 && lastPass[i] <= lastPass[i - 1]) || lastPass[i] >= passes)
            {
                throw new MalformedFileException("A JPEG XL frame's last passes do not increase within its passes.");
            }
        }

        return new JxlPasses(passes, downsamples, shift, downsample, lastPass);
    }
}

// The chroma subsampling of a YCbCr frame, one mode per channel in Cb, Y, Cr order.
internal sealed record JxlChromaSubsampling(uint[] ChannelMode)
{
    private static readonly int[] HShifts = [0, 1, 1, 0];
    private static readonly int[] VShifts = [0, 1, 0, 1];

    public static JxlChromaSubsampling Full { get; } = new([0, 0, 0]);

    public int MaxHShift => Math.Max(HShifts[ChannelMode[0]], Math.Max(HShifts[ChannelMode[1]], HShifts[ChannelMode[2]]));

    public int MaxVShift => Math.Max(VShifts[ChannelMode[0]], Math.Max(VShifts[ChannelMode[1]], VShifts[ChannelMode[2]]));

    public int HShift(int channel) => MaxHShift - HShifts[ChannelMode[channel]];

    public int VShift(int channel) => MaxVShift - VShifts[ChannelMode[channel]];

    // RawHShift and RawVShift: the channel's own shift, whose power of two is its JPEG sampling factor.
    public int RawHShift(int channel) => HShifts[ChannelMode[channel]];

    public int RawVShift(int channel) => VShifts[ChannelMode[channel]];

    public bool Is444 => HShift(0) == 0 && VShift(0) == 0 && HShift(1) == 0 && VShift(1) == 0 && HShift(2) == 0 && VShift(2) == 0;

    public static JxlChromaSubsampling Read(JxlFields fields) => new([fields.Bits(2, 0), fields.Bits(2, 0), fields.Bits(2, 0)]);
}

// A frame header (§C.2). Duration is in ticks of the animation header; crop sizes of 0 mean the image's size.
internal sealed record JxlFrameHeader(
    JxlFrameType FrameType,
    JxlFrameEncoding Encoding,
    ulong Flags,
    JxlColorTransform ColorTransform,
    JxlChromaSubsampling ChromaSubsampling,
    int Upsampling,
    int[] ExtraChannelUpsampling,
    int GroupSizeShift,
    uint XQmScale,
    uint BQmScale,
    JxlPasses Passes,
    int DcLevel,
    bool CustomSizeOrOrigin,
    int X0,
    int Y0,
    long XSize,
    long YSize,
    JxlBlendingInfo Blending,
    JxlBlendingInfo[] ExtraChannelBlending,
    uint Duration,
    uint Timecode,
    bool IsLast,
    uint SaveAsReference,
    bool SaveBeforeColorTransform,
    string Name,
    JxlLoopFilter LoopFilter,
    bool IsPreview
)
{
    public const ulong Noise = 1;
    public const ulong Patches = 2;
    public const ulong Splines = 16;
    public const ulong UseDcFrame = 32;
    public const ulong SkipAdaptiveDcSmoothing = 128;

    private static readonly JxlU32 Crop0 = JxlU32.BitsOffset(8, 0);
    private static readonly JxlU32 Crop1 = JxlU32.BitsOffset(11, 256);
    private static readonly JxlU32 Crop2 = JxlU32.BitsOffset(14, 2304);
    private static readonly JxlU32 Crop3 = JxlU32.BitsOffset(30, 18688);

    public bool CanBeReferenced => !IsLast && FrameType != JxlFrameType.Dc && (Duration == 0 || SaveAsReference != 0);

    // The image size the frame defaults to: the preview's for the preview frame.
    public static (long Width, long Height) DefaultSize(JxlCodecMetadata codec, bool isPreview) =>
        isPreview && codec.Image.PreviewSize is { } preview ? preview : (codec.Width, codec.Height);

    public JxlFrameDimensions Dimensions(JxlCodecMetadata codec)
    {
        var (xsize, ysize) = DefaultSize(codec, IsPreview);
        xsize = XSize != 0 ? XSize : xsize;
        ysize = YSize != 0 ? YSize : ysize;
        if (DcLevel != 0)
        {
            long scale = 1L << (3 * DcLevel);
            xsize = (xsize + scale - 1) / scale;
            ysize = (ysize + scale - 1) / scale;
        }

        return JxlFrameDimensions.Create(
            xsize,
            ysize,
            GroupSizeShift,
            ChromaSubsampling.MaxHShift,
            ChromaSubsampling.MaxVShift,
            Encoding == JxlFrameEncoding.Modular,
            Upsampling
        );
    }

    public static JxlFrameHeader Read(JxlFields fields, JxlCodecMetadata codec, bool isPreview)
    {
        ArgumentNullException.ThrowIfNull(codec);
        if (fields.AllDefault())
        {
            fields = JxlFields.Defaults;
        }

        var metadata = codec.Image;
        var frameType = (JxlFrameType)fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), 0);
        if (fields.IsReading && isPreview && frameType != JxlFrameType.Regular)
        {
            throw new MalformedFileException("A JPEG XL preview frame is not a regular frame.");
        }

        var encoding = fields.Bool(false) ? JxlFrameEncoding.Modular : JxlFrameEncoding.VarDct;
        ulong flags = fields.U64(0);
        var colorTransform =
            metadata.XybEncoded ? JxlColorTransform.Xyb
            : fields.Bool(false) ? JxlColorTransform.YCbCr
            : JxlColorTransform.None;
        bool usesDcFrame = (flags & UseDcFrame) != 0;
        var subsampling =
            colorTransform == JxlColorTransform.YCbCr && !usesDcFrame
                ? JxlChromaSubsampling.Read(fields)
                : JxlChromaSubsampling.Full;

        int extraChannels = metadata.ExtraChannels.Count;
        var sizes = usesDcFrame ? JxlFields.Defaults : fields;
        int upsampling = (int)sizes.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(4), JxlU32.Val(8), 1);
        // A frame that skips the field keeps FrameHeader's Init values: 1 << dim_shift for each extra channel.
        int[] extraUpsampling = new int[extraChannels];
        for (int i = 0; i < extraUpsampling.Length; i++)
        {
            int dimShift = metadata.ExtraChannels[i].DimShift;
            extraUpsampling[i] = (int)sizes.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(4), JxlU32.Val(8), 1) << dimShift;
            if (extraUpsampling[i] < upsampling || extraUpsampling[i] > 8)
            {
                throw new MalformedFileException(
                    $"A JPEG XL frame upsamples extra channel {i} by {extraUpsampling[i]}, the colour by {upsampling}."
                );
            }
        }

        int groupSizeShift = (int)(encoding == JxlFrameEncoding.Modular ? fields : JxlFields.Defaults).Bits(2, 1);
        uint xQmScale = 2,
            bQmScale = 2;
        if (encoding == JxlFrameEncoding.VarDct && colorTransform == JxlColorTransform.Xyb)
        {
            xQmScale = fields.Bits(3, 3);
            bQmScale = fields.Bits(3, 2);
        }

        var passes = JxlPasses.Read(frameType != JxlFrameType.ReferenceOnly ? fields : JxlFields.Defaults);
        int dcLevel = (int)
            (frameType == JxlFrameType.Dc ? fields : JxlFields.Defaults).U32(
                JxlU32.Val(1),
                JxlU32.Val(2),
                JxlU32.Val(3),
                JxlU32.Val(4),
                1
            );
        if (frameType != JxlFrameType.Dc)
        {
            dcLevel = 0;
        }

        bool regular = frameType is JxlFrameType.Regular or JxlFrameType.SkipProgressive;
        bool custom = (frameType != JxlFrameType.Dc ? fields : JxlFields.Defaults).Bool(false);
        var crop = custom ? fields : JxlFields.Defaults;
        var origin = regular ? crop : JxlFields.Defaults;
        int x0 = UnpackSigned(origin.U32(Crop0, Crop1, Crop2, Crop3, 0));
        int y0 = UnpackSigned(origin.U32(Crop0, Crop1, Crop2, Crop3, 0));
        long xsize = crop.U32(Crop0, Crop1, Crop2, Crop3, 0);
        long ysize = crop.U32(Crop0, Crop1, Crop2, Crop3, 0);
        bool isPartial = false;
        if (custom)
        {
            if (xsize == 0 || ysize == 0)
            {
                throw new MalformedFileException("A JPEG XL frame is cropped to a zero width or height.");
            }

            var (imageX, imageY) = DefaultSize(codec, isPreview);
            if (regular)
            {
                // libjxl compares in 32-bit signed arithmetic.
                int imageXSize = unchecked((int)imageX);
                int imageYSize = unchecked((int)imageY);
                isPartial =
                    x0 > 0
                    || y0 > 0
                    || unchecked((int)(uint)xsize + x0) < imageXSize
                    || unchecked((int)(uint)ysize + y0) < imageYSize;
            }
        }

        var blending = default(JxlBlendingInfo);
        var extraBlending = new JxlBlendingInfo[regular ? extraChannels : 0];
        uint duration = 0,
            timecode = 0;
        bool isLast = false;
        if (regular)
        {
            blending = JxlBlendingInfo.Read(fields, extraChannels, isPartial);
            bool replaceAll = blending.Mode == JxlBlendMode.Replace;
            for (int i = 0; i < extraBlending.Length; i++)
            {
                extraBlending[i] = JxlBlendingInfo.Read(fields, extraChannels, isPartial);
                replaceAll &= extraBlending[i].Mode == JxlBlendMode.Replace;
            }

            if (fields.IsReading && isPreview && (!replaceAll || custom))
            {
                throw new MalformedFileException("A JPEG XL preview frame blends or is cropped.");
            }

            if (metadata.Animation is { } animation)
            {
                duration = fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(8, 0), JxlU32.BitsOffset(32, 0), 0);
                timecode = (animation.HaveTimecodes ? fields : JxlFields.Defaults).Bits(32, 0);
            }

            isLast = fields.Bool(true);
        }

        uint saveAsReference = (frameType != JxlFrameType.Dc && !isLast ? fields : JxlFields.Defaults).U32(
            JxlU32.Val(0),
            JxlU32.Val(1),
            JxlU32.Val(2),
            JxlU32.Val(3),
            0
        );

        bool saveBefore = true;
        if (frameType != JxlFrameType.Dc)
        {
            bool canBeReferenced = !isLast && (duration == 0 || saveAsReference != 0);
            if (canBeReferenced && blending.Mode == JxlBlendMode.Replace && !isPartial && regular)
            {
                saveBefore = fields.Bool(false);
            }
            else if (frameType == JxlFrameType.ReferenceOnly)
            {
                saveBefore = fields.Bool(true);
                long refX = custom ? xsize : codec.Width;
                long refY = custom ? ysize : codec.Height;
                if (!saveBefore && (refX < codec.Width || refY < codec.Height || x0 != 0 || y0 != 0))
                {
                    throw new MalformedFileException("A JPEG XL reference frame saved after its colour transform is cropped.");
                }
            }
            else
            {
                saveBefore = false;
            }
        }

        string name = fields.Name();
        var loopFilter = JxlLoopFilter.Read(fields, encoding == JxlFrameEncoding.Modular);
        fields.SkipExtensions();
        return new JxlFrameHeader(
            frameType,
            encoding,
            flags,
            colorTransform,
            subsampling,
            upsampling,
            extraUpsampling,
            groupSizeShift,
            xQmScale,
            bQmScale,
            passes,
            dcLevel,
            custom,
            x0,
            y0,
            xsize,
            ysize,
            blending,
            extraBlending,
            duration,
            timecode,
            isLast,
            saveAsReference,
            saveBefore,
            name,
            loopFilter,
            isPreview
        );
    }

    private static int UnpackSigned(uint value) => (int)(value >> 1) ^ -(int)(value & 1);
}
