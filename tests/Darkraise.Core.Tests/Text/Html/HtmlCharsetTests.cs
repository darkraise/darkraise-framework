using System.Text;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlCharsetTests
{
    [Theory]
    [InlineData("<meta charset=windows-1251><p>", "CFF0E8", "\u041F\u0440\u0438")]
    [InlineData("<meta http-equiv=Content-Type content='text/html; charset=Shift_JIS'><p>", "93FA967B", "\u65E5\u672C")]
    [InlineData("<meta http-equiv=Content-Type content=\"text/html; charset=windows-1251\"><p>", "CF", "\u041F")]
    [InlineData("<meta charset=\"GB2312\"><p>", "C4E3", "\u4F60")]
    [InlineData("<meta charset=iso-8859-1><p>", "80", "\u20AC")]
    [InlineData("<meta charset=utf-16le><p>", "C3A9", "\u00E9")]
    [InlineData("<meta charset=x-user-defined><p>", "80", "\u20AC")]
    [InlineData("<meta charset=unknown><meta charset=koi8-r><p>", "F0", "\u041F")]
    [InlineData("<meta charset=unknown><p>", "C3A9", "\u00E9")]
    public void A_meta_charset_is_a_label_of_the_web(string markup, string bytes, string expected)
    {
        byte[] page = [.. Encoding.ASCII.GetBytes(markup), .. Convert.FromHexString(bytes)];

        Assert.Equal(expected, HtmlParser.Parse(new MemoryStream(page)).Body!.InnerText);
    }
}
