// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_modular.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// A modular frame's samples as float planes: its colour channels (one for gray) and its extra channels, in order.
internal sealed record JxlModularPlanes(float[][] Color, float[][] Extra);

// ModularFrameDecoder: a modular frame's global stream (its tree and the channels no larger than a group), then each
// LF group's and pass group's stream into the full image, then the image as float samples. A VarDCT frame's full image
// holds its extra channels only (do_color is false), and its DC, AC metadata and raw quantisation table streams are
// decoded with the same tree.
internal sealed class JxlModularFrame
{
    // ModularStreamId: the global stream, then VarDCT DC, modular DC and AC metadata per LF group, the quant tables,
    // and the modular AC streams per pass and group.
    private const int NumQuantTables = 17;
    private const int MaxChannelSizeDefault = 0xFFFFFF;
    private const int GroupDimDefault = 0x1FFFFFFF;

    private readonly JxlFrameHeader _header;
    private readonly JxlFrameDimensions _dimensions;
    private readonly JxlImageMetadata _metadata;
    private readonly JxlDecodeBudget _budget;
    private JxlMaTree? _tree;
    private JxlModularImage? _image;
    private readonly bool _decodeColor;
    private JxlGroupHeader? _globalHeader;
    private (int Width, int Height)[] _requested = [];

    public JxlModularFrame(
        JxlFrameHeader header,
        JxlFrameDimensions dimensions,
        JxlImageMetadata metadata,
        JxlDecodeBudget budget
    )
    {
        _header = header;
        _dimensions = dimensions;
        _metadata = metadata;
        _budget = budget;
        _decodeColor = header.Encoding == JxlFrameEncoding.Modular;
    }

    public static int VarDctDcStream(long group) => (int)(1 + group);

    public static int ModularDcStream(JxlFrameDimensions dimensions, long group) => (int)(1 + dimensions.NumDcGroups + group);

    public static int AcMetadataStream(JxlFrameDimensions dimensions, long group) =>
        (int)(1 + (2 * dimensions.NumDcGroups) + group);

    public static int QuantTableStream(JxlFrameDimensions dimensions, int table) =>
        (int)(1 + (3 * dimensions.NumDcGroups) + table);

    public static int ModularAcStream(JxlFrameDimensions dimensions, long group, int pass) =>
        (int)(1 + (3 * dimensions.NumDcGroups) + NumQuantTables + (dimensions.NumGroups * pass) + group);

    // The colour channels the frame codes: one for a gray image without a colour transform, else three.
    private int ColorChannels =>
        _metadata.ColorEncoding.ColorSpace == JxlColorSpace.Gray && _header.ColorTransform == JxlColorTransform.None ? 1 : 3;

    // DecodeGlobalInfo.
    public void DecodeGlobalInfo(JxlBitReader reader, CancellationToken cancellationToken)
    {
        int colors = ColorChannels;
        var extra = _metadata.ExtraChannels;
        long xsize = _dimensions.XSize;
        long ysize = _dimensions.YSize;
        if (reader.ReadBool())
        {
            long limit = Math.Min(JxlMaTree.MaxTreeSize, 1024 + (xsize * ysize * (colors + extra.Count) / 16));
            _tree = JxlMaTree.Read(reader, limit, _budget, cancellationToken);
        }

        if (!_decodeColor)
        {
            colors = 0;
        }

        var depth = _metadata.BitDepth;
        if (depth.BitsPerSample >= 32 && _decodeColor && _header.ColorTransform != JxlColorTransform.Xyb)
        {
            if (depth.BitsPerSample == 32 && !depth.FloatingPoint)
            {
                throw new UnsupportedFormatException("A JPEG XL modular image of 32-bit integers is not supported.");
            }

            if (depth.BitsPerSample > 32)
            {
                throw new MalformedFileException($"A JPEG XL modular image has {depth.BitsPerSample} bits per sample.");
            }
        }

        var image = new JxlModularImage((int)xsize, (int)ysize, (int)depth.BitsPerSample);
        for (int c = 0; c < colors; c++)
        {
            int hshift = _header.ColorTransform == JxlColorTransform.YCbCr ? _header.ChromaSubsampling.HShift(c) : 0;
            int vshift = _header.ColorTransform == JxlColorTransform.YCbCr ? _header.ChromaSubsampling.VShift(c) : 0;
            image.Channels.Add(JxlChannel.Placeholder(DivCeil(xsize, 1 << hshift), DivCeil(ysize, 1 << vshift), hshift, vshift));
        }

        for (int ec = 0; ec < extra.Count; ec++)
        {
            int upsampling = _header.ExtraChannelUpsampling[ec];
            int shift = JxlBitReader.CeilLog2Nonzero((uint)upsampling) - JxlBitReader.CeilLog2Nonzero((uint)_header.Upsampling);
            image.Channels.Add(
                JxlChannel.Placeholder(
                    DivCeil(_dimensions.XSizeUpsampled, upsampling),
                    DivCeil(_dimensions.YSizeUpsampled, upsampling),
                    shift,
                    shift
                )
            );
        }

        // The full image keeps its transforms until Finish, libjxl's lone global RCT included: libjxl undoes that one
        // per group only when it drops the full image, and an RCT gives the same samples either way.
        _requested = Sizes(image);
        _globalHeader = JxlModularDecoder.Decode(
            reader,
            image,
            0,
            _dimensions.GroupDim,
            _dimensions.GroupDim,
            _tree,
            _budget,
            cancellationToken
        );
        _image = image;
    }

    // DecodeGroup: the channels of the full image beyond the global stream whose smaller shift is within
    // [minShift, maxShift], cut to rect (in frame pixels, shifted per channel), decoded as one stream and copied back.
    public void DecodeGroup(
        JxlBitReader reader,
        long x0,
        long y0,
        long size,
        int minShift,
        int maxShift,
        int streamId,
        CancellationToken cancellationToken
    )
    {
        var full = _image ?? throw new InvalidOperationException("The global modular stream is not decoded.");
        int groupDim = _dimensions.GroupDim;
        var group = new JxlModularImage((int)size, (int)size, full.BitDepth);
        var targets = new List<(JxlChannel Channel, int X, int Y)>();
        int c = full.MetaChannels;
        while (c < full.Channels.Count && full.Channels[c].Width <= groupDim && full.Channels[c].Height <= groupDim)
        {
            c++;
        }

        for (; c < full.Channels.Count; c++)
        {
            var channel = full.Channels[c];
            int shift = Math.Min(channel.HShift, channel.VShift);
            if (shift > maxShift || shift < minShift)
            {
                continue;
            }

            long x = x0 >> channel.HShift;
            long y = y0 >> channel.VShift;
            long width = Clamped(x, size >> channel.HShift, channel.Width);
            long height = Clamped(y, size >> channel.VShift, channel.Height);
            if (width == 0 || height == 0)
            {
                continue;
            }

            group.Channels.Add(JxlChannel.Placeholder((int)width, (int)height, channel.HShift, channel.VShift));
            targets.Add((channel, (int)x, (int)y));
        }

        if (group.Channels.Count == 0)
        {
            return;
        }

        var requested = Sizes(group);
        var header = JxlModularDecoder.Decode(
            reader,
            group,
            streamId,
            MaxChannelSizeDefault,
            GroupDimDefault,
            _tree,
            _budget,
            cancellationToken
        );
        group.UndoTransforms(header!.WpHeader, _budget, cancellationToken);
        CheckRestored(group, requested);
        for (int i = 0; i < targets.Count; i++)
        {
            var (target, x, y) = targets[i];
            var decoded = group.Channels[i];
            for (int row = 0; row < decoded.Height; row++)
            {
                decoded.Row(row).CopyTo(target.Pixels.AsSpan(((y + row) * target.Width) + x, decoded.Width));
            }
        }

        group.RemoveChannels(0, group.Channels.Count, _budget);
    }

    // ModularGenericDecompress with the global tree and the default options, its transforms undone: one of a VarDCT
    // frame's own streams (DC, AC metadata, a raw quantisation table) into image, whose channels hold their sizes.
    public void DecodeStream(JxlBitReader reader, JxlModularImage image, int streamId, CancellationToken cancellationToken)
    {
        var requested = Sizes(image);
        var header = JxlModularDecoder.Decode(
            reader,
            image,
            streamId,
            MaxChannelSizeDefault,
            GroupDimDefault,
            _tree,
            _budget,
            cancellationToken
        );
        if (header is not null)
        {
            image.UndoTransforms(header.WpHeader, _budget, cancellationToken);
        }

        CheckRestored(image, requested);
    }

    // FinalizeDecoding and ModularImageToDecodedRect: the full image's transforms undone, then its colour channels (one
    // for gray, none for VarDCT) and extra channels as float samples. Integers are scaled to 0-1 as libjxl does, in float below 23 bits
    // of the image's depth and through double above; float samples are unpacked from their stored bits. An XYB frame's
    // colour channels are scaled by dcQuant, the frame's DC quantisation factors, instead.
    public JxlModularPlanes Finish(float[] dcQuant, CancellationToken cancellationToken)
    {
        var image = _image ?? throw new InvalidOperationException("The global modular stream is not decoded.");
        if (_globalHeader is not null)
        {
            image.UndoTransforms(_globalHeader.WpHeader, _budget, cancellationToken);
        }

        CheckRestored(image, _requested);
        var depth = _metadata.BitDepth;
        int colors = _decodeColor ? ColorChannels : 0;
        var color = new float[colors][];
        for (int c = 0; c < colors; c++)
        {
            var channel = image.Channels[c];
            if (channel.Width == 0 || channel.Height == 0)
            {
                throw new MalformedFileException("A JPEG XL modular frame has an empty colour channel.");
            }

            color[c] =
                _header.ColorTransform == JxlColorTransform.Xyb
                    ? XybToFloat(image, c, dcQuant[c], cancellationToken)
                    : ToFloat(channel, depth, image.BitDepth, cancellationToken);
        }

        var extraInfo = _metadata.ExtraChannels;
        var extra = new float[extraInfo.Count][];
        for (int ec = 0; ec < extra.Length; ec++)
        {
            extra[ec] = ToFloat(image.Channels[colors + ec], extraInfo[ec].BitDepth, image.BitDepth, cancellationToken);
        }

        image.RemoveChannels(0, image.Channels.Count, _budget);
        return new JxlModularPlanes(color, extra);
    }

    // ModularImageToDecodedRect's XYB branch: XYB is coded as Y, X and B - Y; channel c of X, Y and B is its coded channel
    // times factor (MultiplySum adds Y back to B as integers first, SingleFromSingleAccurate scales through double from 23
    // bits of the image's depth on).
    private float[] XybToFloat(JxlModularImage image, int c, float factor, CancellationToken cancellationToken)
    {
        JxlCheckpoints.Check(JxlCheckpoint.ModularToFloat, c, cancellationToken);
        var channel = image.Channels[c < 2 ? 1 - c : c];
        int count = channel.Width * channel.Height;
        var plane = _budget.Allocate<float>(count, "float plane");
        int[] samples = channel.Pixels;
        if (c == 2)
        {
            int[] luma = image.Channels[0].Pixels;
            for (int i = 0; i < count; i++)
            {
                plane[i] = unchecked(samples[i] + luma[i]) * factor;
            }
        }
        else if (image.BitDepth < 23)
        {
            for (int i = 0; i < count; i++)
            {
                plane[i] = samples[i] * factor;
            }
        }
        else
        {
            double wide = factor;
            for (int i = 0; i < count; i++)
            {
                plane[i] = (float)(samples[i] * wide);
            }
        }

        return plane;
    }

    // One channel as float samples of depth; imageBits picks libjxl's single or double scaling.
    private float[] ToFloat(JxlChannel channel, JxlBitDepth depth, int imageBits, CancellationToken cancellationToken)
    {
        int count = channel.Width * channel.Height;
        var plane = _budget.Allocate<float>(count, "float plane");
        int[] samples = channel.Pixels;
        int bits = (int)depth.BitsPerSample;
        if (depth.FloatingPoint)
        {
            IntToFloat(samples, plane, bits, (int)depth.ExponentBitsPerSample, cancellationToken);
            return plane;
        }

        double factor = 1.0 / ((1UL << bits) - 1);
        if (imageBits < 23)
        {
            float single = (float)factor;
            for (int i = 0; i < count; i++)
            {
                plane[i] = samples[i] * single;
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                plane[i] = (float)(samples[i] * factor);
            }
        }

        return plane;
    }

    // int_to_float: a stored float of bits bits, expBits of them exponent, as a single, subnormals normalised.
    internal static void IntToFloat(int[] input, float[] output, int bits, int expBits, CancellationToken cancellationToken)
    {
        if (bits == 32)
        {
            if (expBits != 8)
            {
                throw new MalformedFileException("A JPEG XL 32-bit float sample does not have 8 exponent bits.");
            }

            System.Runtime.InteropServices.MemoryMarshal.Cast<int, float>(input).CopyTo(output);
            return;
        }

        int expBias = (1 << (expBits - 1)) - 1;
        int signShift = bits - 1;
        int mantBits = bits - expBits - 1;
        int mantShift = 23 - mantBits;
        for (int x = 0; x < input.Length; x++)
        {
            if ((x & 0xFFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.ModularToFloat, x, cancellationToken);
            }

            uint f = unchecked((uint)input[x]);
            uint signBit = f >> signShift;
            f &= (1u << signShift) - 1;
            if (f == 0)
            {
                output[x] = signBit != 0 ? -0f : 0f;
                continue;
            }

            int exp = (int)(f >> mantBits);
            int mantissa = (int)(f & ((1u << mantBits) - 1));
            mantissa <<= mantShift;
            if (exp == 0 && expBits < 8)
            {
                while ((mantissa & 0x800000) == 0)
                {
                    mantissa <<= 1;
                    exp--;
                }

                exp++;
                mantissa &= 0x7FFFFF;
            }

            exp -= expBias;
            exp += 127;
            if (exp < 0)
            {
                throw new MalformedFileException("A JPEG XL float sample has an exponent out of range.");
            }

            uint result = (signBit != 0 ? 0x80000000u : 0) | ((uint)exp << 23) | (uint)mantissa;
            output[x] = BitConverter.UInt32BitsToSingle(result);
        }
    }

    private static (int Width, int Height)[] Sizes(JxlModularImage image) =>
        [.. image.Channels.Select(channel => (channel.Width, channel.Height))];

    // ModularGenericDecompress's check: undoing the transforms gives back the channels the stream was asked for.
    private static void CheckRestored(JxlModularImage image, (int Width, int Height)[] requested)
    {
        var channels = image.Channels;
        bool restored = channels.Count == requested.Length && image.MetaChannels == 0;
        for (int c = 0; restored && c < requested.Length; c++)
        {
            restored = channels[c].Width == requested[c].Width && channels[c].Height == requested[c].Height;
        }

        if (!restored)
        {
            throw new MalformedFileException("A JPEG XL modular stream's transforms do not give back its channels.");
        }
    }

    private static int DivCeil(long value, long divisor) => (int)((value + divisor - 1) / divisor);

    // Rect's ClampedSize: size, cut at end.
    private static long Clamped(long begin, long size, long end) =>
        begin + size <= end ? size
        : end > begin ? end - begin
        : 0;
}
