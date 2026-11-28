using System.Buffers;
using Darkraise.Imaging;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;
using Xunit;

namespace Darkraise.Tests.IO.Compression;

public sealed class HuffmanDecodeTableTests
{
    public static TheoryData<string, int> Builders()
    {
        var data = new TheoryData<string, int>();
        foreach (string kind in new[] { "jpeg", "msb", "lsb" })
            for (int maxLength = 1; maxLength <= 16; maxLength++)
                data.Add(kind, maxLength);
        return data;
    }

    [Theory]
    [MemberData(nameof(Builders))]
    public void Tables_decode_messages_encoded_with_canonical_codes(string kind, int maxLength)
    {
        var random = new Random(4);
        int alphabetLimit = Math.Min(kind == "jpeg" ? 255 : 300, 1 << maxLength);
        for (int round = 0; round < 20; round++)
        {
            int alphabet = random.Next(2, Math.Max(2, alphabetLimit) + 1);
            var frequencies = new long[alphabet];
            for (int s = 0; s < alphabet; s++)
                frequencies[s] = random.Next(3) == 0 ? 0 : random.Next(1, 5000);
            frequencies[random.Next(alphabet)] = 0;
            int first = random.Next(alphabet);
            int second = (first + 1 + random.Next(alphabet - 1)) % alphabet;
            frequencies[first] = Math.Max(frequencies[first], 1);
            frequencies[second] = Math.Max(frequencies[second], 1);
            while (frequencies.Count(f => f > 0) > 1 << maxLength)
                frequencies[Array.FindLastIndex(frequencies, f => f > 0)] = 0;

            byte[] lengths = HuffmanCodeBuilder.BuildLengths(frequencies, maxLength);
            int[] used = [.. Enumerable.Range(0, alphabet).Where(s => lengths[s] > 0)];
            int[] message = [.. Enumerable.Range(0, random.Next(0, 500)).Select(_ => used[random.Next(used.Length)])];
            BitOrder order = kind == "lsb" ? BitOrder.Lsb : BitOrder.Msb;
            uint[] codes = HuffmanCodeBuilder.CanonicalCodes(lengths, order);

            var output = new ArrayBufferWriter<byte>();
            if (order == BitOrder.Lsb)
            {
                var writer = new LsbBitWriter(output);
                foreach (int symbol in message)
                    writer.Write(codes[symbol], lengths[symbol]);
                writer.PadToByte(false);
                writer.Flush();
            }
            else
            {
                var writer = new MsbBitWriter(output);
                foreach (int symbol in message)
                    writer.Write(codes[symbol], lengths[symbol]);
                writer.PadToByte(false);
                writer.Flush();
            }

            HuffmanDecodeTable table = kind switch
            {
                "jpeg" => FromJpegLengths(lengths, allowIncomplete: false),
                _ => HuffmanDecodeTable.FromLengths(lengths, order, maxLength, allowIncomplete: false),
            };

            if (order == BitOrder.Lsb)
            {
                var reader = new LsbBitReader(output.WrittenSpan);
                foreach (int symbol in message)
                    Assert.Equal(symbol, table.Decode(ref reader));
                Assert.Equal(0, reader.OverrunBits);
            }
            else
            {
                var reader = new MsbBitReader(output.WrittenSpan);
                foreach (int symbol in message)
                    Assert.Equal(symbol, table.Decode(ref reader));
                Assert.Equal(0, reader.OverrunBits);
            }
        }
    }

    [Fact]
    public void Single_symbol_lsb_table_consumes_no_bits()
    {
        var lengths = new byte[12];
        lengths[5] = 1;
        HuffmanDecodeTable table = HuffmanDecodeTable.FromLengths(lengths, BitOrder.Lsb, 15, allowIncomplete: false);

        var reader = new LsbBitReader([]);
        Assert.Equal(5, table.Decode(ref reader));
        Assert.Equal(5, table.Decode(ref reader));
        Assert.Equal(5, table.Decode(ref reader));
        Assert.Equal(0, reader.OverrunBits);
    }

    [Fact]
    public void Single_jpeg_code_consumes_its_length()
    {
        var bits = new byte[16];
        bits[0] = 1;
        byte[] huffval = [5];
        HuffmanDecodeTable table = HuffmanDecodeTable.FromJpeg(bits, huffval, allowIncomplete: true);

        var reader = new MsbBitReader([0x00]);
        Assert.Equal(8, reader.BitsRemaining);
        Assert.Equal(5, table.Decode(ref reader));
        Assert.Equal(5, table.Decode(ref reader));
        Assert.Equal(5, table.Decode(ref reader));
        Assert.Equal(5, reader.BitsRemaining);

        Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromJpeg(bits, huffval, allowIncomplete: false));
    }

    [Fact]
    public void Inconsistent_inputs_and_the_wrong_bit_order_are_refused()
    {
        var bits = new byte[16];
        bits[0] = 2;
        bits[1] = 3;
        var values = Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromJpeg(bits, [1, 2, 3], true));
        Assert.Contains("declares 5 codes but holds 3 values", values.Message, StringComparison.Ordinal);

        var length = Assert.Throws<MalformedFileException>(() => HuffmanDecodeTable.FromLengths([17], BitOrder.Msb, 16, true));
        Assert.Contains("length 17 exceeds the maximum of 16", length.Message, StringComparison.Ordinal);

        HuffmanDecodeTable msb = HuffmanDecodeTable.FromLengths([1, 1], BitOrder.Msb, 16, allowIncomplete: false);
        Assert.Throws<InvalidOperationException>(() =>
        {
            var reader = new LsbBitReader([0]);
            return msb.Decode(ref reader);
        });
        HuffmanDecodeTable lsb = HuffmanDecodeTable.FromLengths([1, 1], BitOrder.Lsb, 16, allowIncomplete: false);
        Assert.Throws<InvalidOperationException>(() =>
        {
            var reader = new MsbBitReader([0]);
            return lsb.Decode(ref reader);
        });
    }

    [Fact]
    public void Malformed_code_sets()
    {
        byte[] oversubscribed = [1, 1, 1];
        Assert.Throws<MalformedFileException>(() => FromJpegLengths(oversubscribed, allowIncomplete: true));
        Assert.Throws<MalformedFileException>(() =>
            HuffmanDecodeTable.FromLengths(oversubscribed, BitOrder.Msb, 16, allowIncomplete: true)
        );

        byte[] incomplete = [1, 2];
        Assert.Throws<MalformedFileException>(() => FromJpegLengths(incomplete, allowIncomplete: false));
        Assert.Throws<MalformedFileException>(() =>
            HuffmanDecodeTable.FromLengths(incomplete, BitOrder.Msb, 16, allowIncomplete: false)
        );

        byte[] unassignedMsb = [0b1100_0000];
        HuffmanDecodeTable jpeg = FromJpegLengths(incomplete, allowIncomplete: true);
        Assert.Throws<MalformedFileException>(() =>
        {
            var reader = new MsbBitReader(unassignedMsb);
            return jpeg.Decode(ref reader);
        });
        HuffmanDecodeTable msb = HuffmanDecodeTable.FromLengths(incomplete, BitOrder.Msb, 16, allowIncomplete: true);
        Assert.Throws<MalformedFileException>(() =>
        {
            var reader = new MsbBitReader(unassignedMsb);
            return msb.Decode(ref reader);
        });

        byte[] unassignedLsb = [0b0000_0011];
        HuffmanDecodeTable lsb = HuffmanDecodeTable.FromLengths(incomplete, BitOrder.Lsb, 16, allowIncomplete: true);
        Assert.Throws<MalformedFileException>(() =>
        {
            var reader = new LsbBitReader(unassignedLsb);
            return lsb.Decode(ref reader);
        });
    }

    // BITS and HUFFVAL for the canonical code of these lengths: HUFFVAL lists symbols by length, then symbol index.
    private static HuffmanDecodeTable FromJpegLengths(byte[] lengths, bool allowIncomplete)
    {
        var bits = new byte[16];
        var huffval = new List<byte>();
        for (int length = 1; length <= 16; length++)
        {
            for (int symbol = 0; symbol < lengths.Length; symbol++)
            {
                if (lengths[symbol] == length)
                {
                    bits[length - 1]++;
                    huffval.Add((byte)symbol);
                }
            }
        }
        return HuffmanDecodeTable.FromJpeg(bits, huffval.ToArray(), allowIncomplete);
    }
}
