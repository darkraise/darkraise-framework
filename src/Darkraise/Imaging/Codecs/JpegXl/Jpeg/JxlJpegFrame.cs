// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_frame.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Jpeg;

// The JPEG parts of FrameDecoder, with JpegOrder of frame_header.h: InitFrameOutput sizes the components from the
// frame, ProcessACGlobal takes their quantisation tables from the frame's raw table, and the groups fill their
// coefficients (JxlGroupDecoder). A frame decoded this way is never rendered.
internal static class JxlJpegFrame
{
    // The raw table's denominator a recompressed JPEG signals: 1 / (8 * 255).
    private const float JpegDenominator = 1.0f / (8 * 255);

    // JpegOrder: the JPEG component of each of the frame's channels (Cb, Y, Cr for YCbCr).
    public static int[] Order(JxlColorTransform transform, bool gray) =>
        gray ? [0, 0, 0]
        : transform == JxlColorTransform.YCbCr ? [1, 0, 2]
        : transform == JxlColorTransform.None ? [0, 1, 2]
        : throw new MalformedFileException("A JPEG XL frame in XYB cannot be rebuilt as a JPEG.");

    // InitFrameOutput: a VarDCT frame not in XYB, its size, each component's blocks and sampling factors, and the
    // coefficient arrays, charged to the budget.
    public static void InitOutput(
        JxlJpegData jpeg,
        JxlFrameHeader header,
        JxlFrameDimensions dimensions,
        JxlImageMetadata image,
        JxlDecodeBudget budget
    )
    {
        if (header.Encoding == JxlFrameEncoding.Modular)
        {
            throw new MalformedFileException("A modular JPEG XL frame cannot be rebuilt as a JPEG.");
        }

        int count = jpeg.Components.Length;
        if (image.XybEncoded)
        {
            throw new MalformedFileException("A JPEG XL image in XYB cannot be rebuilt as a JPEG.");
        }

        int[] order = Order(JxlColorTransform.YCbCr, count == 1);
        jpeg.Width = (int)Math.Min(dimensions.XSize, int.MaxValue);
        jpeg.Height = (int)Math.Min(dimensions.YSize, int.MaxValue);
        var subsampling = header.ChromaSubsampling;
        for (int c = 0; c < count; c++)
        {
            var component = jpeg.Components[order[c]];
            component.WidthInBlocks = (int)(dimensions.XSizeBlocks >> subsampling.HShift(c));
            component.HeightInBlocks = (int)(dimensions.YSizeBlocks >> subsampling.VShift(c));
            component.HSampFactor = 1 << subsampling.RawHShift(c);
            component.VSampFactor = 1 << subsampling.RawVShift(c);
            component.Coefficients = budget.Allocate<short>(
                (long)component.WidthInBlocks * component.HeightInBlocks * 64,
                "JPEG coefficients"
            );
        }
    }

    // The frame's first table, which a recompressed JPEG signals raw with the JPEG denominator: 3 x 64 values, the
    // channels in the frame's order, each block transposed.
    public static int[] RawTable(JxlQuantWeights matrices)
    {
        var encoding = matrices.Encodings[0];
        if (encoding.Mode != JxlQuantMode.Raw || MathF.Abs(encoding.RawDenominator - JpegDenominator) > 1e-8f)
        {
            throw new MalformedFileException("A JPEG XL frame's quantisation table is not a JPEG quantisation table.");
        }

        int[] table = encoding.RawTable!;
        if (table.Length != 3 * 64)
        {
            throw new MalformedFileException("A JPEG XL frame's JPEG quantisation table does not hold 3 x 64 values.");
        }

        return table;
    }

    // ProcessACGlobal: each component's table from its channel's (the Y one for gray), transposed; an unused table
    // copies the one before it.
    public static void SetQuantTables(JxlJpegData jpeg, JxlFrameHeader header, JxlQuantWeights matrices)
    {
        int[] table = RawTable(matrices);
        int count = jpeg.Components.Length;
        bool gray = count == 1;
        int[] order = Order(header.ColorTransform, gray);
        uint set = 0;
        for (int c = 0; c < count; c++)
        {
            int quantC = gray ? 1 : c;
            uint position = jpeg.Components[order[c]].QuantIndex;
            set |= 1u << (int)position;
            int[] values = jpeg.Quant[position].Values;
            for (int x = 0; x < 8; x++)
            {
                for (int y = 0; y < 8; y++)
                {
                    values[(x * 8) + y] = table[(quantC * 64) + (y * 8) + x];
                }
            }
        }

        for (int i = 0; i < jpeg.Quant.Length; i++)
        {
            if ((set & (1u << i)) != 0)
            {
                continue;
            }

            if (i == 0)
            {
                throw new MalformedFileException("The JPEG XL jbrd box leaves its first quantisation table unused.");
            }

            jpeg.Quant[i - 1].Values.CopyTo(jpeg.Quant[i].Values, 0);
        }
    }
}
