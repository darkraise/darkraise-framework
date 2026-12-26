using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// Entropy-coded sections no encoder writes, for the loops and caps of D10 and D11 that no file reaches. Each context
// reads one value (ISO/IEC 18181-1 C.2): no LZ77, a simple context map giving each distinct value its cluster, and
// prefix codes of one symbol, which take no bits, every token below 2^15 its own value. One context may instead take
// a two-symbol code of 0 and another token (1 unless named), one bit a read, which the caller writes after the header.
internal static class JxlHandBuilt
{
    public static void WriteEntropyHeader(JxlBitWriter writer, uint[] values, int binaryContext = -1, uint binaryToken = 1)
    {
        var clusterValues = new List<uint?>();
        int[] map = new int[values.Length];
        for (int context = 0; context < values.Length; context++)
        {
            uint? value = context == binaryContext ? null : values[context];
            int cluster = clusterValues.IndexOf(value);
            if (cluster < 0)
            {
                cluster = clusterValues.Count;
                clusterValues.Add(value);
            }

            map[context] = cluster;
        }

        writer.WriteBool(false);
        if (values.Length > 1)
        {
            writer.WriteBool(true);
            writer.WriteBits(3, 2);
            foreach (int cluster in map)
                writer.WriteBits((uint)cluster, 3);
        }

        writer.WriteBool(true);
        foreach (var _ in clusterValues)
            writer.WriteBits(15, 4);
        foreach (uint? value in clusterValues)
        {
            uint largest = value ?? binaryToken;
            writer.WriteBool(largest != 0);
            if (largest == 0)
                continue;
            int bits = 31 - System.Numerics.BitOperations.LeadingZeroCount(largest);
            writer.WriteBits((uint)bits, 4);
            writer.WriteBits(largest - (1u << bits), bits);
        }

        foreach (uint? value in clusterValues)
        {
            if (value is null)
            {
                int bits = JxlBitReader.CeilLog2Nonzero(binaryToken + 1);
                writer.WriteBits(1, 2);
                writer.WriteBits(1, 2);
                writer.WriteBits(0, bits);
                writer.WriteBits(binaryToken, bits);
            }
            else if (value != 0)
            {
                writer.WriteBits(1, 2);
                writer.WriteBits(0, 2);
                writer.WriteBits(value.Value, JxlBitReader.CeilLog2Nonzero(value.Value + 1));
            }
        }
    }

    public static byte[] Section(params uint[] values)
    {
        var writer = new JxlBitWriter();
        WriteEntropyHeader(writer, values);
        writer.ZeroPadToByte();
        return writer.Written.ToArray();
    }

    // A spline section (C.4.4): the quantization adjustment and starting positions 0, so every spline starts at (0, 0),
    // the spline count, each spline's control point count, every control point delta of deltas and every colour and
    // sigma DCT coefficient as tokens.
    public static byte[] Splines(uint numSplinesMinusOne, uint controlPoints, uint deltaToken, uint dctToken = 0) =>
        Section(0, 0, numSplinesMinusOne, controlPoints, deltaToken, dctToken);

    // An MA tree (H.4.2) whose property tokens are the bits given, in the order the tree is read (0 a leaf, 1 a split
    // on property 0 at 0, every other field 0), then the leaves' histograms (one value 0 each).
    public static byte[] MaTree(params uint[] properties) => MaTreeSplittingOn(0, properties);

    // The same with every split on the property given.
    public static byte[] MaTreeSplittingOn(uint splitProperty, params uint[] properties)
    {
        var writer = new JxlBitWriter();
        WriteEntropyHeader(writer, [0, 0, 0, 0, 0, 0], binaryContext: 1, binaryToken: splitProperty + 1);
        foreach (uint property in properties)
            writer.WriteBits(property, 1);
        int leaves = properties.Count(property => property == 0);
        WriteEntropyHeader(writer, new uint[leaves]);
        writer.ZeroPadToByte();
        return writer.Written.ToArray();
    }
}
