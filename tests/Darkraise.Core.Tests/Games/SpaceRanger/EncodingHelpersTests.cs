using System.Text;
using Darkraise.Games.SpaceRanger.Helpers;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class EncodingHelpersTests
{
    [Fact]
    public void DetectEncoding_Utf8Bom_ReturnsUtf8()
    {
        var bom = Encoding.UTF8.GetPreamble();
        var data = new byte[bom.Length + 5];
        bom.CopyTo(data, 0);

        var encoding = EncodingHelpers.DetectEncoding(data);
        Assert.Equal(Encoding.UTF8, encoding);
    }

    [Fact]
    public void DetectEncoding_UnicodeBom_ReturnsUnicode()
    {
        var bom = Encoding.Unicode.GetPreamble();
        var data = new byte[bom.Length + 5];
        bom.CopyTo(data, 0);

        var encoding = EncodingHelpers.DetectEncoding(data);
        Assert.Equal(Encoding.Unicode, encoding);
    }

    [Fact]
    public void DetectEncoding_NoBom_ReturnsCyrillic1251()
    {
        // Windows-1251 has an empty preamble, so it matches any buffer without a UTF-8 or Unicode BOM
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var data = "Hello World"u8.ToArray();
        var encoding = EncodingHelpers.DetectEncoding(data);
        Assert.Equal(Encoding.GetEncoding(1251), encoding);
    }

    [Fact]
    public void DetectEncoding_EmptyArray_ReturnsCyrillic1251()
    {
        // Windows-1251 has an empty preamble, so it matches even empty arrays
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = EncodingHelpers.DetectEncoding([]);
        Assert.Equal(Encoding.GetEncoding(1251), encoding);
    }
}
