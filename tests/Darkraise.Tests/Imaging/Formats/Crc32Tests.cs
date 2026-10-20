using Darkraise.Imaging.Formats.Dfp;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class Crc32Tests
{
    [Fact]
    public void TheCheckValue_IsTheIeeeOne() => Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(9)]
    public void TwoParts_GiveTheCrcOfTheirConcatenation(int split)
    {
        ReadOnlySpan<byte> whole = "123456789"u8;

        Assert.Equal(Crc32.Compute(whole), Crc32.Compute(whole[..split], whole[split..]));
    }
}
