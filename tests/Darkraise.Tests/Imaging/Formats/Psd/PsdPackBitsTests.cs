using Darkraise.Imaging.Formats.Psd;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Psd;

public sealed class PsdPackBitsTests
{
    [Fact]
    public void ARunOfThreeOrMore_BecomesARepeatPacket()
    {
        Assert.Equal(new byte[] { 0xFC, 5 }, PsdPackBits.EncodeRow(new byte[] { 5, 5, 5, 5, 5 })); // 257 - 5
    }

    [Fact]
    public void DistinctBytes_BecomeOneLiteralPacket()
    {
        Assert.Equal(new byte[] { 0x02, 1, 2, 3 }, PsdPackBits.EncodeRow(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void ARunOfTwo_StaysInsideTheLiteral()
    {
        Assert.Equal(new byte[] { 0x04, 1, 1, 2, 2, 3 }, PsdPackBits.EncodeRow(new byte[] { 1, 1, 2, 2, 3 }));
    }

    [Fact]
    public void LiteralsAndRepeatsAlternate()
    {
        Assert.Equal(new byte[] { 0x00, 9, 0xFD, 1, 0x00, 2 }, PsdPackBits.EncodeRow(new byte[] { 9, 1, 1, 1, 1, 2 }));
    }

    [Fact]
    public void ARepeatIsCappedAt128_AndTheRemainderContinues()
    {
        byte[] row = Enumerable.Repeat((byte)7, 130).ToArray();

        Assert.Equal(new byte[] { 0x81, 7, 0x01, 7, 7 }, PsdPackBits.EncodeRow(row));
    }

    [Fact]
    public void ALiteralIsCappedAt128Bytes()
    {
        byte[] row = Enumerable.Range(0, 200).Select(i => (byte)(i % 2 == 0 ? 1 : 2)).ToArray();

        byte[] packed = PsdPackBits.EncodeRow(row);

        Assert.Equal(202, packed.Length);
        Assert.Equal(0x7F, packed[0]);
        Assert.Equal(0x47, packed[129]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(300)]
    [InlineData(4096)]
    public void EveryRow_DecodesBackThroughThePsdRleDecoder(int length)
    {
        var random = new Random(7 + length);
        byte[] row = new byte[length];
        for (int i = 0; i < length; )
        {
            int run = random.Next(1, 6) * (random.Next(4) == 0 ? 40 : 1);
            byte value = (byte)random.Next(256);
            for (int j = 0; j < run && i < length; j++)
                row[i++] = value;
        }

        byte[] packed = PsdPackBits.EncodeRow(row);
        byte[] decoded = new byte[length];
        PsdRle.DecodeScanline(packed, decoded);

        Assert.Equal(row, decoded);
    }
}
