using System.Text;
using Darkraise.Documents;

namespace Darkraise.Tests.Documents;

public sealed class XmlTextTests
{
    [Theory]
    [InlineData("euc-kr", "C7D1B1B9", "한국")]
    [InlineData("euc-jp", "C6FCCBDC", "日本")]
    [InlineData("iso-2022-jp", "1B2442467C4B5C1B2842", "日本")]
    [InlineData("euc-cn", "D6D0B9FA", "中国")]
    [InlineData("shift_jis", "93FA967B", "日本")]
    [InlineData("big5", "A4A4A4E5", "中文")]
    [InlineData("koi8-r", "EDC9D2", "Мир")]
    [InlineData("us-ascii", "4F6E65", "One")]
    public void The_encoding_that_a_file_names_is_used(string name, string bytes, string text) =>
        Assert.Equal(
            Head(name) + text,
            XmlText.Decode([.. Encoding.ASCII.GetBytes(Head(name)), .. Convert.FromHexString(bytes)])
        );

    // No file whose declaration is readable is in one of these, or .NET does not know them.
    [Theory]
    [InlineData("us-ascii")]
    [InlineData("utf-16")]
    [InlineData("utf-16be")]
    [InlineData("utf-32")]
    [InlineData("utf-7")]
    [InlineData("ibm037")]
    [InlineData("nothing")]
    public void A_name_that_cannot_be_right_is_passed_over(string name) =>
        Assert.Equal(Head(name) + "é日", XmlText.Decode(Encoding.UTF8.GetBytes(Head(name) + "é日")));

    [Fact]
    public void A_file_that_is_not_the_UTF8_it_names_is_Russian() =>
        Assert.Equal(Head("utf-8") + "Мир", XmlText.Decode([.. Encoding.ASCII.GetBytes(Head("utf-8")), 0xCC, 0xE8, 0xF0]));

    private static string Head(string encoding) => $"<?xml version=\"1.0\" encoding=\"{encoding}\"?>";
}
