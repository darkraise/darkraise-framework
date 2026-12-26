using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Syntax;

public class HevcBitWriterTests
{
    [Theory]
    [InlineData("000000", "0000030080")]
    [InlineData("000001", "0000030180")]
    [InlineData("000003", "0000030380")]
    [InlineData("000004", "00000480")]
    [InlineData("0000000000", "0000030000030080")]
    [InlineData("01000000000204", "01000003000003020480")]
    [InlineData("000400000300", "0004000003030080")]
    public void A_unit_escapes_its_payload(string payload, string escaped)
    {
        var writer = new HevcBitWriter();
        foreach (byte value in Convert.FromHexString(payload))
            writer.WriteBits(value, 8);
        writer.WriteTrailingBits();
        Assert.Equal("2601" + escaped, Convert.ToHexString(writer.ToNalUnit(19)));
    }

    // A unit of four bytes that may hold 20 bins for its picture's size: 42 more need 3.94 bytes, 43 need 4.03 and 80 need
    // 7.5. A cabac_zero_word is 00 00, which the escape follows.
    [Theory]
    [InlineData(62, "26010080")]
    [InlineData(63, "26010080000003")]
    [InlineData(100, "26010080000003000003")]
    public void A_unit_too_short_for_its_bins_ends_in_zero_words(int bins, string unit)
    {
        var writer = new HevcBitWriter { Bins = bins, BinsForSize = 20 };
        writer.WriteBits(0, 8);
        writer.WriteTrailingBits();
        Assert.Equal(unit, Convert.ToHexString(writer.ToNalUnit(19)));
    }

    [Fact]
    public void A_payload_announces_each_array_it_grows_into()
    {
        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            var writer = new HevcBitWriter();
            for (int i = 0; i < 3000; i++)
                writer.WriteBits(0xff, 8);
            writer.WriteTrailingBits();
            writer.ToNalUnit(19);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal([512, 1024, 2048, 4096, 3003], requests);
    }

    [Theory]
    [InlineData(0u, "1")]
    [InlineData(1u, "010")]
    [InlineData(3u, "00100")]
    [InlineData(51u, "00000110100")]
    [InlineData(uint.MaxValue - 1, "000000000000000000000000000000011111111111111111111111111111111")]
    public void An_unsigned_code_leads_with_its_length_in_zeros(uint value, string bits)
    {
        var writer = new HevcBitWriter();
        writer.WriteUnsignedExpGolomb(value);
        Assert.Equal(bits.Length, writer.BitCount);
        Assert.Equal(bits, Bits(writer, bits.Length));
    }

    [Theory]
    [InlineData(0, "1")]
    [InlineData(1, "010")]
    [InlineData(-1, "011")]
    [InlineData(25, "00000110010")]
    [InlineData(-26, "00000110101")]
    public void A_signed_code_alternates_from_the_positive_side(int value, string bits)
    {
        var writer = new HevcBitWriter();
        writer.WriteSignedExpGolomb(value);
        Assert.Equal(bits, Bits(writer, bits.Length));
    }

    [Theory]
    [InlineData(8, "80")]
    [InlineData(5, "04")]
    [InlineData(7, "01")]
    public void Trailing_bits_end_the_byte(int count, string last)
    {
        var writer = new HevcBitWriter();
        writer.WriteBits(0, count);
        writer.WriteTrailingBits();
        Assert.Equal(0, writer.BitCount % 8);
        Assert.EndsWith(last, Convert.ToHexString(writer.ToNalUnit(32)), StringComparison.Ordinal);
    }

    // 60,000 random bins, most of them the more probable symbol, so runs of 0xff and the carries into them occur.
    [Fact]
    public void The_arithmetic_coder_writes_what_the_decoder_reads()
    {
        var random = new Random(27);
        (int Kind, uint Value, int Count)[] bins =
        [
            .. Enumerable
                .Range(0, 60_000)
                .Select(_ =>
                    random.Next(8) switch
                    {
                        0 => Bypass(random.Next(33)),
                        1 => (2, 0u, 0),
                        _ => (0, random.Next(24) == 0 ? 1u : 0u, random.Next(HevcContexts.Count)),
                    }
                ),
        ];
        (int Kind, uint Value, int Count) Bypass(int count) =>
            (1, count == 0 ? 0 : (uint)random.NextInt64(1L << 32) >> (32 - count), count);

        byte[] contexts = new byte[HevcContexts.Count];
        HevcContexts.Initialize(contexts, 30);
        var output = new HevcBitWriter();
        var writer = new HevcCabacWriter(output, contexts);
        foreach ((int kind, uint value, int count) in bins)
        {
            if (kind == 0)
                writer.Bin(count, (int)value);
            else if (kind == 1)
                writer.Bypass(value, count);
            else
                writer.Terminate(0);
        }

        writer.Terminate(1);
        writer.Finish();

        byte[] data = HevcNalUnit.Parse(output.ToNalUnit(19)).Rbsp.ToArray();
        byte[] decoded = new byte[HevcContexts.Count];
        HevcContexts.Initialize(decoded, 30);
        var reader = new HevcCabacDecoder();
        reader.Start(data, 0, data.Length);
        foreach ((int kind, uint value, int count) in bins)
        {
            uint read = kind switch
            {
                0 => (uint)reader.DecodeBin(ref decoded[count]),
                1 => count == 0 ? 0 : reader.DecodeBypassBins(count),
                _ => (uint)reader.DecodeTerminate(),
            };
            Assert.Equal(value, read);
        }

        Assert.Equal(1, reader.DecodeTerminate());
        reader.Finish();
        Assert.Equal(data.Length, reader.Position);
        Assert.Equal(contexts, decoded);
    }

    private static string Bits(HevcBitWriter writer, int count)
    {
        writer.WriteTrailingBits();
        byte[] unit = HevcNalUnit.Parse(writer.ToNalUnit(33)).Rbsp.ToArray();
        return string.Concat(unit.Select(value => value.ToString("b8", null)))[..count];
    }
}
