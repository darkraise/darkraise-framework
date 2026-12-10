using Darkraise.Imaging.Metadata.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class ContainerSnifferTests
{
    [Theory]
    [InlineData("FFD8FFE0", "jpeg")]
    [InlineData("89504E470D0A1A0A", "png")]
    [InlineData("524946460000000057454250", "webp")]
    [InlineData("474946383961", "gif")]
    [InlineData("49492A0008000000", "tiff")]
    [InlineData("4D4D002B00080000", "tiff")]
    [InlineData("4949524F08000000", "tiff")]
    [InlineData("4949525308000000", "tiff")]
    [InlineData("4D4D4F5200000008", "tiff")]
    [InlineData("4949550018000000", "tiff")]
    [InlineData("0000001866747970686569630000000068656963", "heif")]
    [InlineData("00000018667479706D7366310000000068657663", "heif")]
    [InlineData("00000018667479706D696631000000006D69663161766966", "avif")]
    [InlineData("000000186674797063727820000000016372782069736F6D", "cr3")]
    [InlineData("46554A4946494C4D4343442D52415720", "raf")]
    [InlineData("FF0A", "jxl")]
    [InlineData("0000000C4A584C200D0A870A", "jxl")]
    public void Identify_names_every_container(string hex, string expected)
    {
        Assert.Equal(expected, ContainerSniffer.Identify(Header(hex)));
    }

    [Fact]
    public void Identify_refuses_others()
    {
        Assert.Null(ContainerSniffer.Identify(Header("424D")));
        Assert.Null(ContainerSniffer.Identify(Header("38425053")));
        Assert.Null(ContainerSniffer.Identify(new byte[32]));
    }

    [Fact]
    public void Identify_reads_compatible_brands_only_inside_the_box()
    {
        // A 16-byte ftyp with major mif1 and no compatible brand, followed by bytes that spell avif.
        Assert.Equal("heif", ContainerSniffer.Identify(Header("00000010667479706D69663100000000617669660000")));
    }

    private static byte[] Header(string hex)
    {
        byte[] bytes = Convert.FromHexString(hex);
        Array.Resize(ref bytes, Math.Max(bytes.Length, 32));
        return bytes;
    }
}
