// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/transform/enc_rct.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// FwdRCT: the reversible colour transforms, applied to three equal channels. A type is 7 times the permutation (RGB, GBR,
// BRG, RBG, GRB, BGR) plus the operation: YCoCg, or what is subtracted from the second channel (two bits) and whether the
// first is subtracted from the third (one bit). Each result is a sample or the difference of two values in the samples'
// range, so 16-bit samples stay within 17 bits and int arithmetic never overflows.
internal static class JxlForwardRct
{
    public const int YCoCg = 6;

    // How many rows a transform or a search handles between two looks at its token.
    public const int RowsPerCheck = 64;

    // Replaces the channels beginC to beginC + 2 and records the transform. Type 0 changes nothing and is not one.
    public static void Apply(JxlEncodeImage image, int beginC, int type, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(type);
        JxlEncodeChannel channel0 = image.Channels[beginC];
        JxlEncodeChannel channel1 = image.Channels[beginC + 1];
        JxlEncodeChannel channel2 = image.Channels[beginC + 2];
        for (int y = 0; y < channel0.Height; y++)
        {
            if (y % RowsPerCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            Span<int> row0 = channel0.Row(y);
            Span<int> row1 = channel1.Row(y);
            Span<int> row2 = channel2.Row(y);
            TransformRow(type, row0, row1, row2, row0, row1, row2);
        }

        image.Transforms.Add(new JxlEncodeTransform(JxlTransformId.Rct, beginC, RctType: type));
    }

    // One row of each channel; the outputs may be the inputs.
    public static void TransformRow(
        int type,
        ReadOnlySpan<int> row0,
        ReadOnlySpan<int> row1,
        ReadOnlySpan<int> row2,
        Span<int> out0,
        Span<int> out1,
        Span<int> out2
    )
    {
        int permutation = type / 7;
        ReadOnlySpan<int> in0 = Pick(permutation % 3, row0, row1, row2);
        ReadOnlySpan<int> in1 = Pick((permutation + 1 + (permutation / 3)) % 3, row0, row1, row2);
        ReadOnlySpan<int> in2 = Pick((permutation + 2 - (permutation / 3)) % 3, row0, row1, row2);
        int width = in0.Length;
        in1 = in1[..width];
        in2 = in2[..width];
        out0 = out0[..width];
        out1 = out1[..width];
        out2 = out2[..width];
        int operation = type % 7;
        if (operation == YCoCg)
        {
            for (int x = 0; x < width; x++)
            {
                int green = in1[x];
                int blue = in2[x];
                int orange = in0[x] - blue;
                int middle = blue + (orange >> 1);
                green -= middle;
                out0[x] = middle + (green >> 1);
                out1[x] = orange;
                out2[x] = green;
            }

            return;
        }

        int second = operation >> 1;
        bool subtractFromThird = (operation & 1) != 0;
        for (int x = 0; x < width; x++)
        {
            int value0 = in0[x];
            int value1 = in1[x];
            int value2 = in2[x];
            if (second == 1)
            {
                value1 -= value0;
            }
            else if (second == 2)
            {
                value1 -= (value0 + value2) >> 1;
            }

            out0[x] = value0;
            out1[x] = value1;
            out2[x] = subtractFromThird ? value2 - value0 : value2;
        }
    }

    private static ReadOnlySpan<int> Pick(int index, ReadOnlySpan<int> row0, ReadOnlySpan<int> row1, ReadOnlySpan<int> row2) =>
        index switch
        {
            0 => row0,
            1 => row1,
            _ => row2,
        };
}
