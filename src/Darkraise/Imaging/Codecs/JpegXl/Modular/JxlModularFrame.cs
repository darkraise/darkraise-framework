// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_modular.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// ModularFrameDecoder: a modular frame's global stream (its tree and the channels no larger than a group), then each
// LF group's and pass group's stream into the full image, then the image as float samples.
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
    }

    public static int ModularDcStream(JxlFrameDimensions dimensions, long group) => (int)(1 + dimensions.NumDcGroups + group);

    public static int ModularAcStream(JxlFrameDimensions dimensions, long group, int pass) =>
        (int)(1 + (3 * dimensions.NumDcGroups) + NumQuantTables + (dimensions.NumGroups * pass) + group);

    // The colour channels the frame codes: one for a gray image without a colour transform, else three.
    public int ColorChannels =>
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
            _tree = JxlMaTree.Read(reader, limit, _budget);
        }

        var depth = _metadata.BitDepth;
        if (depth.BitsPerSample >= 32 && _header.ColorTransform != JxlColorTransform.Xyb)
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
            image.Channels.Add(
                JxlChannel.Create(DivCeil(xsize, 1 << hshift), DivCeil(ysize, 1 << vshift), hshift, vshift, _budget)
            );
        }

        for (int ec = 0; ec < extra.Count; ec++)
        {
            int upsampling = _header.ExtraChannelUpsampling[ec];
            int shift = JxlBitReader.CeilLog2Nonzero((uint)upsampling) - JxlBitReader.CeilLog2Nonzero((uint)_header.Upsampling);
            image.Channels.Add(
                JxlChannel.Create(
                    DivCeil(_dimensions.XSizeUpsampled, upsampling),
                    DivCeil(_dimensions.YSizeUpsampled, upsampling),
                    shift,
                    shift,
                    _budget
                )
            );
        }

        JxlModularDecoder.Decode(reader, image, 0, _dimensions.GroupDim, _dimensions.GroupDim, _tree, _budget, cancellationToken);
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

            group.Channels.Add(JxlChannel.Create((int)width, (int)height, channel.HShift, channel.VShift, _budget));
            targets.Add((channel, (int)x, (int)y));
        }

        if (group.Channels.Count == 0)
        {
            return;
        }

        JxlModularDecoder.Decode(
            reader,
            group,
            streamId,
            MaxChannelSizeDefault,
            GroupDimDefault,
            _tree,
            _budget,
            cancellationToken
        );
        for (int i = 0; i < targets.Count; i++)
        {
            var (target, x, y) = targets[i];
            var decoded = group.Channels[i];
            for (int row = 0; row < decoded.Height; row++)
            {
                decoded.Row(row).CopyTo(target.Pixels.AsSpan(((y + row) * target.Width) + x, decoded.Width));
            }
        }
    }

    // FinalizeDecoding and ModularImageToDecodedRect for the colour channels: integer samples scaled to 0-1 as libjxl
    // does, in float below 23 bits and through double above; one plane for gray.
    public float[][] ColorPlanes()
    {
        var image = _image ?? throw new InvalidOperationException("The global modular stream is not decoded.");
        int colors = ColorChannels;
        var planes = new float[colors][];
        double factor = image.BitDepth < 32 ? 1.0 / ((1u << image.BitDepth) - 1) : 0;
        for (int c = 0; c < colors; c++)
        {
            var channel = image.Channels[c];
            if (channel.Width == 0 || channel.Height == 0)
            {
                throw new MalformedFileException("A JPEG XL modular frame has an empty colour channel.");
            }

            int count = channel.Width * channel.Height;
            var plane = _budget.Allocate<float>(count, "colour plane");
            int[] samples = channel.Pixels;
            if (image.BitDepth < 23)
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

            planes[c] = plane;
        }

        return planes;
    }

    private static int DivCeil(long value, long divisor) => (int)((value + divisor - 1) / divisor);

    // Rect's ClampedSize: size, cut at end.
    private static long Clamped(long begin, long size, long end) =>
        begin + size <= end ? size
        : end > begin ? end - begin
        : 0;
}
