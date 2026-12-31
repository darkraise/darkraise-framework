// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_fields.cc, enc_toc.cc, headers.cc, image_metadata.cc, color_encoding_internal.cc, frame_header.cc, loop_filter.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// The writing side of the header records the decoder reads: a bundle whose fields all have their defaults is written as
// all_default, as libjxl does. What a method writes, the record's Read gives back as an equal record.
internal static class JxlHeaderFields
{
    private const uint Signature = 0x0AFF;

    private static readonly JxlU32 Val0 = JxlU32.Val(0);
    private static readonly JxlU32 Val1 = JxlU32.Val(1);
    private static readonly JxlU32 Val2 = JxlU32.Val(2);
    private static readonly JxlU32 Val3 = JxlU32.Val(3);
    private static readonly JxlU32 Val4 = JxlU32.Val(4);
    private static readonly JxlU32 Val8 = JxlU32.Val(8);

    // The signature, the size, the image metadata and the transform data. An ICC profile, when metadata wants one,
    // follows through JxlIccWriter; the frame starts on the next byte.
    public static void WriteImageHeader(JxlBitWriter writer, JxlCodecMetadata metadata)
    {
        writer.WriteBits(Signature, 16);
        var header = new JxlFieldWriter(writer);
        WriteSize(header, metadata.Width, metadata.Height);
        header.Bundle(fields => WriteImageMetadata(fields, metadata.Image));
        header.Bundle(fields => WriteTransform(fields, metadata.Transform, metadata.Image.XybEncoded));
    }

    public static void WriteFrameHeader(JxlBitWriter writer, JxlFrameHeader header, JxlCodecMetadata metadata) =>
        new JxlFieldWriter(writer).Bundle(fields => WriteFrame(fields, header, metadata));

    // The table of contents in section order, without a permutation; sizes are bytes. Ends on a byte boundary.
    public static void WriteToc(JxlBitWriter writer, ReadOnlySpan<int> sizes)
    {
        writer.WriteBool(false);
        writer.ZeroPadToByte();
        foreach (int size in sizes)
        {
            writer.WriteU32(
                checked((uint)size),
                JxlU32.BitsOffset(10, 0),
                JxlU32.BitsOffset(14, 1024),
                JxlU32.BitsOffset(22, 17408),
                JxlU32.BitsOffset(30, 4211712)
            );
        }

        writer.ZeroPadToByte();
    }

    // SizeHeader::Set and VisitFields: eighths when both sides, or the height of a fixed ratio, are multiples of 8 up to
    // 256.
    private static void WriteSize(JxlFieldWriter fields, long width, long height)
    {
        uint ratio = FixedAspectRatio(width, height);
        bool small = IsSmall(height) && (ratio != 0 || IsSmall(width));
        fields.Bool(false, small);
        WriteSide(height);
        fields.Bits(3, 0, ratio);
        if (ratio == 0)
        {
            WriteSide(width);
        }

        static bool IsSmall(long side) => side <= 256 && side % 8 == 0;

        void WriteSide(long side)
        {
            if (small)
            {
                fields.Bits(5, 0, (uint)(side / 8) - 1);
                return;
            }

            fields.U32(
                JxlU32.BitsOffset(9, 1),
                JxlU32.BitsOffset(13, 1),
                JxlU32.BitsOffset(18, 1),
                JxlU32.BitsOffset(30, 1),
                1,
                checked((uint)side)
            );
        }
    }

    private static void WritePreviewSize(JxlFieldWriter fields, long width, long height)
    {
        uint ratio = FixedAspectRatio(width, height);
        bool eighths = width % 8 == 0 && height % 8 == 0;
        fields.Bool(false, eighths);
        WriteSide(height);
        fields.Bits(3, 0, ratio);
        if (ratio == 0)
        {
            WriteSide(width);
        }

        void WriteSide(long side)
        {
            if (eighths)
            {
                fields.U32(
                    JxlU32.Val(16),
                    JxlU32.Val(32),
                    JxlU32.BitsOffset(5, 1),
                    JxlU32.BitsOffset(9, 33),
                    1,
                    checked((uint)(side / 8))
                );
                return;
            }

            fields.U32(
                JxlU32.BitsOffset(6, 1),
                JxlU32.BitsOffset(8, 65),
                JxlU32.BitsOffset(10, 321),
                JxlU32.BitsOffset(12, 1345),
                1,
                checked((uint)side)
            );
        }
    }

    // FindAspectRatio: the first ratio that gives the width from the height, 0 when none does.
    private static uint FixedAspectRatio(long width, long height)
    {
        ReadOnlySpan<(long Numerator, long Denominator)> ratios = [(1, 1), (12, 10), (4, 3), (3, 2), (16, 9), (5, 4), (2, 1)];
        for (int i = 0; i < ratios.Length; i++)
        {
            if (width == height * ratios[i].Numerator / ratios[i].Denominator)
            {
                return (uint)i + 1;
            }
        }

        return 0;
    }

    private static void WriteImageMetadata(JxlFieldWriter fields, JxlImageMetadata image)
    {
        bool extraFields =
            image.Orientation != 1
            || image.IntrinsicSize is not null
            || image.PreviewSize is not null
            || image.Animation is not null
            || !JxlFieldWriter.IsDefault(check => WriteToneMapping(check, image.ToneMapping));
        fields.Bool(false, extraFields);
        if (extraFields)
        {
            fields.Bits(3, 0, (uint)(image.Orientation - 1));
            fields.Bool(false, image.IntrinsicSize is not null);
            if (image.IntrinsicSize is { } intrinsic)
            {
                WriteSize(fields, intrinsic.Width, intrinsic.Height);
            }

            fields.Bool(false, image.PreviewSize is not null);
            if (image.PreviewSize is { } preview)
            {
                WritePreviewSize(fields, preview.Width, preview.Height);
            }

            fields.Bool(false, image.Animation is not null);
            if (image.Animation is { } animation)
            {
                WriteAnimation(fields, animation);
            }
        }

        WriteBitDepth(fields, image.BitDepth);
        fields.Bool(true, image.Modular16BitBufferSufficient);
        fields.U32(Val0, Val1, JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(12, 1), 0, (uint)image.ExtraChannels.Count);
        foreach (JxlExtraChannelInfo channel in image.ExtraChannels)
        {
            fields.Bundle(nested => WriteExtraChannel(nested, channel));
        }

        fields.Bool(true, image.XybEncoded);
        fields.Bundle(nested => WriteColorEncoding(nested, image.ColorEncoding));
        if (extraFields)
        {
            fields.Bundle(nested => WriteToneMapping(nested, image.ToneMapping));
        }

        fields.NoExtensions();
    }

    private static void WriteAnimation(JxlFieldWriter fields, JxlAnimationHeader animation)
    {
        fields.U32(
            JxlU32.Val(100),
            JxlU32.Val(1000),
            JxlU32.BitsOffset(10, 1),
            JxlU32.BitsOffset(30, 1),
            1,
            animation.TpsNumerator
        );
        fields.U32(Val1, JxlU32.Val(1001), JxlU32.BitsOffset(8, 1), JxlU32.BitsOffset(10, 1), 1, animation.TpsDenominator);
        fields.U32(Val0, JxlU32.BitsOffset(3, 0), JxlU32.BitsOffset(16, 0), JxlU32.BitsOffset(32, 0), 0, animation.NumLoops);
        fields.Bool(false, animation.HaveTimecodes);
    }

    private static void WriteBitDepth(JxlFieldWriter fields, JxlBitDepth depth)
    {
        fields.Bool(false, depth.FloatingPoint);
        if (!depth.FloatingPoint)
        {
            fields.U32(Val8, JxlU32.Val(10), JxlU32.Val(12), JxlU32.BitsOffset(6, 1), 8, depth.BitsPerSample);
            return;
        }

        fields.U32(JxlU32.Val(32), JxlU32.Val(16), JxlU32.Val(24), JxlU32.BitsOffset(6, 1), 32, depth.BitsPerSample);
        fields.Bits(4, 7, depth.ExponentBitsPerSample - 1);
    }

    private static void WriteExtraChannel(JxlFieldWriter fields, JxlExtraChannelInfo channel)
    {
        fields.Enum((uint)JxlExtraChannelType.Alpha, (uint)channel.Type);
        WriteBitDepth(fields, channel.BitDepth);
        fields.U32(Val0, Val3, Val4, JxlU32.BitsOffset(3, 1), 0, (uint)channel.DimShift);
        fields.Name(channel.Name);
        switch (channel.Type)
        {
            case JxlExtraChannelType.Alpha:
                fields.Bool(false, channel.AlphaAssociated);
                break;
            case JxlExtraChannelType.SpotColor:
                fields.F16s([0, 0, 0, 0], channel.SpotColor);
                break;
            case JxlExtraChannelType.Cfa:
                fields.U32(
                    Val1,
                    JxlU32.BitsOffset(2, 0),
                    JxlU32.BitsOffset(4, 3),
                    JxlU32.BitsOffset(8, 19),
                    1,
                    channel.CfaChannel
                );
                break;
        }
    }

    // An encoding with a profile keeps its colour space, which the frames' channel count depends on.
    private static void WriteColorEncoding(JxlFieldWriter fields, JxlColorEncoding color)
    {
        fields.Bool(false, color.WantIcc);
        fields.Enum((uint)JxlColorSpace.Rgb, (uint)color.ColorSpace);
        if (color.WantIcc)
        {
            return;
        }

        bool isXyb = color.ColorSpace == JxlColorSpace.Xyb;
        if (!isXyb)
        {
            fields.Enum((uint)JxlWhitePoint.D65, (uint)color.WhitePoint);
            if (color.WhitePoint == JxlWhitePoint.Custom)
            {
                WriteCustomXy(fields, color.White);
            }
        }

        if (color.HasPrimaries)
        {
            fields.Enum((uint)JxlPrimaries.Srgb, (uint)color.Primaries);
            if (color.Primaries == JxlPrimaries.Custom)
            {
                WriteCustomXy(fields, color.Red);
                WriteCustomXy(fields, color.Green);
                WriteCustomXy(fields, color.Blue);
            }
        }

        if (!isXyb)
        {
            bool hasGamma = color.Transfer == JxlTransfer.Gamma;
            fields.Bool(false, hasGamma);
            if (hasGamma)
            {
                fields.Bits(24, JxlColorEncoding.GammaMul, color.Gamma);
            }
            else
            {
                fields.Enum((uint)JxlTransfer.Srgb, (uint)color.Transfer);
            }
        }

        fields.Enum((uint)JxlRenderingIntent.Relative, (uint)color.RenderingIntent);
    }

    private static void WriteCustomXy(JxlFieldWriter fields, JxlCustomXy xy)
    {
        WriteCoordinate(xy.X);
        WriteCoordinate(xy.Y);

        void WriteCoordinate(int value) =>
            fields.U32(
                JxlU32.BitsOffset(19, 0),
                JxlU32.BitsOffset(19, 524288),
                JxlU32.BitsOffset(20, 1048576),
                JxlU32.BitsOffset(21, 2097152),
                0,
                PackSigned(value)
            );
    }

    private static void WriteToneMapping(JxlFieldWriter fields, JxlToneMappingInfo toneMapping)
    {
        fields.F16(JxlToneMappingInfo.DefaultIntensityTarget, toneMapping.IntensityTarget);
        fields.F16(0, toneMapping.MinNits);
        fields.Bool(false, toneMapping.RelativeToMaxDisplay);
        fields.F16(0, toneMapping.LinearBelow);
    }

    private static void WriteTransform(JxlFieldWriter fields, JxlCustomTransform transform, bool xybEncoded)
    {
        JxlCustomTransform defaults = JxlCustomTransform.Default;
        if (xybEncoded)
        {
            fields.Bundle(opsin =>
            {
                opsin.F16s(defaults.InverseMatrix, transform.InverseMatrix);
                opsin.F16s(defaults.OpsinBiases, transform.OpsinBiases);
                opsin.F16s(defaults.QuantBiases, transform.QuantBiases);
            });
        }

        (float[] Defaults, float[] Values)[] weights =
        [
            (defaults.Upsampling2Weights, transform.Upsampling2Weights),
            (defaults.Upsampling4Weights, transform.Upsampling4Weights),
            (defaults.Upsampling8Weights, transform.Upsampling8Weights),
        ];
        uint mask = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            var (standard, values) = weights[i];
            mask |= JxlFieldWriter.IsDefault(check => check.F16s(standard, values)) ? 0 : 1u << i;
        }

        fields.Bits(3, 0, mask);
        for (int i = 0; i < weights.Length; i++)
        {
            if ((mask & (1u << i)) != 0)
            {
                fields.F16s(weights[i].Defaults, weights[i].Values);
            }
        }
    }

    private static void WriteFrame(JxlFieldWriter fields, JxlFrameHeader header, JxlCodecMetadata metadata)
    {
        JxlImageMetadata image = metadata.Image;
        bool modular = header.Encoding == JxlFrameEncoding.Modular;
        fields.U32(Val0, Val1, Val2, Val3, 0, (uint)header.FrameType);
        fields.Bool(false, modular);
        fields.U64(0, header.Flags);
        if (!image.XybEncoded)
        {
            fields.Bool(false, header.ColorTransform == JxlColorTransform.YCbCr);
        }

        if ((header.Flags & JxlFrameHeader.UseDcFrame) == 0)
        {
            if (header.ColorTransform == JxlColorTransform.YCbCr)
            {
                foreach (uint mode in header.ChromaSubsampling.ChannelMode)
                {
                    fields.Bits(2, 0, mode);
                }
            }

            fields.U32(Val1, Val2, Val4, Val8, 1, (uint)header.Upsampling);
            for (int i = 0; i < image.ExtraChannels.Count; i++)
            {
                uint upsampling = (uint)header.ExtraChannelUpsampling[i] >> image.ExtraChannels[i].DimShift;
                fields.U32(Val1, Val2, Val4, Val8, 1, upsampling);
            }
        }

        if (modular)
        {
            fields.Bits(2, 1, (uint)header.GroupSizeShift);
        }
        else if (header.ColorTransform == JxlColorTransform.Xyb)
        {
            fields.Bits(3, 3, header.XQmScale);
            fields.Bits(3, 2, header.BQmScale);
        }

        if (header.FrameType != JxlFrameType.ReferenceOnly)
        {
            WritePasses(fields, header.Passes);
        }

        bool regular = header.FrameType is JxlFrameType.Regular or JxlFrameType.SkipProgressive;
        if (header.FrameType == JxlFrameType.Dc)
        {
            fields.U32(Val1, Val2, Val3, Val4, 1, (uint)header.DcLevel);
        }
        else
        {
            WriteCrop(fields, header, regular);
        }

        bool isPartial = regular && IsPartial(header, metadata);
        if (regular)
        {
            WriteBlending(fields, header.Blending, image.ExtraChannels.Count, isPartial);
            foreach (JxlBlendingInfo blending in header.ExtraChannelBlending)
            {
                WriteBlending(fields, blending, image.ExtraChannels.Count, isPartial);
            }

            if (image.Animation is { } animation)
            {
                fields.U32(Val0, Val1, JxlU32.BitsOffset(8, 0), JxlU32.BitsOffset(32, 0), 0, header.Duration);
                if (animation.HaveTimecodes)
                {
                    fields.Bits(32, 0, header.Timecode);
                }
            }

            fields.Bool(true, header.IsLast);
        }

        if (header.FrameType != JxlFrameType.Dc && !header.IsLast)
        {
            fields.U32(Val0, Val1, Val2, Val3, 0, header.SaveAsReference);
        }

        // A frame blended or laid over another one is always saved after its colour transform.
        if (regular && header.CanBeReferenced && header.Blending.Mode == JxlBlendMode.Replace && !isPartial)
        {
            fields.Bool(false, header.SaveBeforeColorTransform);
        }
        else if (header.FrameType == JxlFrameType.ReferenceOnly)
        {
            fields.Bool(true, header.SaveBeforeColorTransform);
        }

        fields.Name(header.Name);
        fields.Bundle(nested => WriteLoopFilter(nested, header.LoopFilter, modular));
        fields.NoExtensions();
    }

    private static void WritePasses(JxlFieldWriter fields, JxlPasses passes)
    {
        fields.U32(Val1, Val2, Val3, JxlU32.BitsOffset(3, 4), 1, (uint)passes.NumPasses);
        if (passes.NumPasses == 1)
        {
            return;
        }

        fields.U32(Val0, Val1, Val2, JxlU32.BitsOffset(1, 3), 0, (uint)passes.NumDownsample);
        for (int i = 0; i < passes.NumPasses - 1; i++)
        {
            fields.Bits(2, 0, passes.Shift[i]);
        }

        foreach (uint downsample in passes.Downsample)
        {
            fields.U32(Val1, Val2, Val4, Val8, 1, downsample);
        }

        foreach (uint lastPass in passes.LastPass)
        {
            fields.U32(Val0, Val1, Val2, JxlU32.BitsOffset(3, 0), 0, lastPass);
        }
    }

    private static void WriteCrop(JxlFieldWriter fields, JxlFrameHeader header, bool regular)
    {
        fields.Bool(false, header.CustomSizeOrOrigin);
        if (!header.CustomSizeOrOrigin)
        {
            return;
        }

        if (regular)
        {
            WriteValue(PackSigned(header.X0));
            WriteValue(PackSigned(header.Y0));
        }

        WriteValue(checked((uint)header.XSize));
        WriteValue(checked((uint)header.YSize));

        void WriteValue(uint value) =>
            fields.U32(
                JxlU32.BitsOffset(8, 0),
                JxlU32.BitsOffset(11, 256),
                JxlU32.BitsOffset(14, 2304),
                JxlU32.BitsOffset(30, 18688),
                0,
                value
            );
    }

    // Whether the frame leaves a part of the image uncovered; libjxl compares in 32-bit signed arithmetic.
    private static bool IsPartial(JxlFrameHeader header, JxlCodecMetadata metadata)
    {
        var (width, height) = JxlFrameHeader.DefaultSize(metadata, header.IsPreview);
        return header.CustomSizeOrOrigin
            && (
                header.X0 > 0
                || header.Y0 > 0
                || unchecked((int)header.XSize + header.X0 < (int)width)
                || unchecked((int)header.YSize + header.Y0 < (int)height)
            );
    }

    private static void WriteBlending(JxlFieldWriter fields, JxlBlendingInfo blending, int extraChannels, bool isPartialFrame)
    {
        fields.U32(Val0, Val1, Val2, JxlU32.BitsOffset(2, 3), 0, (uint)blending.Mode);
        bool usesAlpha = extraChannels > 0 && blending.Mode is JxlBlendMode.Blend or JxlBlendMode.AlphaWeightedAdd;
        if (usesAlpha)
        {
            fields.U32(Val0, Val1, Val2, JxlU32.BitsOffset(3, 3), 0, blending.AlphaChannel);
        }

        if (usesAlpha || blending.Mode == JxlBlendMode.Mul)
        {
            fields.Bool(false, blending.Clamp);
        }

        if (blending.Mode != JxlBlendMode.Replace || isPartialFrame)
        {
            fields.U32(Val0, Val1, Val2, Val3, 0, blending.Source);
        }
    }

    private static void WriteLoopFilter(JxlFieldWriter fields, JxlLoopFilter filter, bool isModular)
    {
        JxlLoopFilter defaults = JxlLoopFilter.Read(JxlFields.Defaults, isModular);
        fields.Bool(true, filter.Gaborish);
        if (filter.Gaborish)
        {
            fields.Custom(weights => weights.F16s(defaults.GaborishWeights, filter.GaborishWeights));
        }

        fields.Bits(2, 2, (uint)filter.EpfIterations);
        if (filter.EpfIterations > 0)
        {
            if (!isModular)
            {
                fields.Custom(sharpness => sharpness.F16s(defaults.EpfSharpLut, filter.EpfSharpLut));
            }

            fields.Custom(weights =>
            {
                weights.F16s(defaults.EpfChannelScale, filter.EpfChannelScale);
                weights.F16(defaults.EpfPass1ZeroFlush, filter.EpfPass1ZeroFlush);
                weights.F16(defaults.EpfPass2ZeroFlush, filter.EpfPass2ZeroFlush);
            });
            fields.Custom(sigma =>
            {
                if (!isModular)
                {
                    sigma.F16(defaults.EpfQuantMul, filter.EpfQuantMul);
                }

                sigma.F16(defaults.EpfPass0SigmaScale, filter.EpfPass0SigmaScale);
                sigma.F16(defaults.EpfPass2SigmaScale, filter.EpfPass2SigmaScale);
                sigma.F16(defaults.EpfBorderSadMul, filter.EpfBorderSadMul);
            });
            if (isModular)
            {
                fields.F16(defaults.EpfSigmaForModular, filter.EpfSigmaForModular);
            }
        }

        fields.NoExtensions();
    }

    private static uint PackSigned(int value) => (uint)((value << 1) ^ (value >> 31));
}
