using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class WebTextDecoderTests
{
    // All 228 labels of the standard. The texts are Node's but the last character of EUC-KR, which is the standard's.
    [Theory]
    [InlineData("unicode-1-1-utf-8 unicode11utf8 unicode20utf8 utf-8 utf8 x-unicode20utf8", "41C3A9", "A\u00E9")]
    [InlineData("866 cp866 csibm866 ibm866", "41809FA4B0C5E6FE", "A\u0410\u042F\u0434\u2591\u253C\u0446\u25A0")]
    [InlineData(
        "csisolatin2 iso-8859-2 iso-ir-101 iso8859-2 iso88592 iso_8859-2 iso_8859-2:1987 l2 latin2",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u00A4\u00B0\u0139\u0107\u0163"
    )]
    [InlineData(
        "csisolatin3 iso-8859-3 iso-ir-109 iso8859-3 iso88593 iso_8859-3 iso_8859-3:1988 l3 latin3",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u00A4\u00B0\u010A\u0109\u015D"
    )]
    [InlineData(
        "csisolatin4 iso-8859-4 iso-ir-110 iso8859-4 iso88594 iso_8859-4 iso_8859-4:1988 l4 latin4",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u00A4\u00B0\u00C5\u00E6\u016B"
    )]
    [InlineData(
        "csisolatincyrillic cyrillic iso-8859-5 iso-ir-144 iso8859-5 iso88595 iso_8859-5 iso_8859-5:1988",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u0404\u0410\u0425\u0446\u045E"
    )]
    [InlineData(
        "arabic asmo-708 csiso88596e csiso88596i csisolatinarabic ecma-114 iso-8859-6 iso-8859-6-e iso-8859-6-i iso-ir-127 iso8859-6 iso88596 iso_8859-6 iso_8859-6:1987",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u00A4\uFFFD\u0625\u0646\uFFFD"
    )]
    [InlineData(
        "csisolatingreek ecma-118 elot_928 greek greek8 iso-8859-7 iso-ir-126 iso8859-7 iso88597 iso_8859-7 iso_8859-7:1987 sun_eu_greek",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u20AC\u00B0\u0395\u03B6\u03CE"
    )]
    [InlineData(
        "csiso88598e csisolatinhebrew hebrew iso-8859-8 iso-8859-8-e iso-ir-138 iso8859-8 iso88598 iso_8859-8 iso_8859-8:1988 visual",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u00A4\u00B0\uFFFD\u05D6\u200F"
    )]
    [InlineData("csiso88598i iso-8859-8-i logical", "41809FA4B0C5E6FE", "A\u0080\u009F\u00A4\u00B0\uFFFD\u05D6\u200F")]
    [InlineData(
        "csisolatin6 iso-8859-10 iso-ir-157 iso8859-10 iso885910 l6 latin6",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u012A\u00B0\u00C5\u00E6\u00FE"
    )]
    [InlineData("iso-8859-13 iso8859-13 iso885913", "41809FA4B0C5E6FE", "A\u0080\u009F\u00A4\u00B0\u00C5\u0119\u017E")]
    [InlineData("iso-8859-14 iso8859-14 iso885914", "41809FA4B0C5E6FE", "A\u0080\u009F\u010A\u1E1E\u00C5\u00E6\u0177")]
    [InlineData(
        "csisolatin9 iso-8859-15 iso8859-15 iso885915 iso_8859-15 l9",
        "41809FA4B0C5E6FE",
        "A\u0080\u009F\u20AC\u00B0\u00C5\u00E6\u00FE"
    )]
    [InlineData("iso-8859-16", "41809FA4B0C5E6FE", "A\u0080\u009F\u20AC\u00B0\u0106\u00E6\u021B")]
    [InlineData("cskoi8r koi koi8 koi8-r koi8_r", "41809FA4B0C5E6FE", "A\u2500\u00F7\u2553\u255F\u0435\u0424\u0427")]
    [InlineData("koi8-ru koi8-u", "41809FA4B0C5E6FE", "A\u2500\u00F7\u0454\u255F\u0435\u0424\u0427")]
    [InlineData("csmacintosh mac macintosh x-mac-roman", "41809FA4B0C5E6FE", "A\u00C4\u00FC\u00A7\u221E\u2248\u00CA\u02DB")]
    [InlineData(
        "dos-874 iso-8859-11 iso8859-11 iso885911 tis-620 windows-874",
        "41809FA4B0C5E6FE",
        "A\u20AC\u009F\u0E04\u0E10\u0E25\u0E46\uFFFD"
    )]
    [InlineData("cp1250 windows-1250 x-cp1250", "41809FA4B0C5E6FE", "A\u20AC\u017A\u00A4\u00B0\u0139\u0107\u0163")]
    [InlineData("cp1251 windows-1251 x-cp1251", "41809FA4B0C5E6FE", "A\u0402\u045F\u00A4\u00B0\u0415\u0436\u044E")]
    [InlineData(
        "ansi_x3.4-1968 ascii cp1252 cp819 csisolatin1 ibm819 iso-8859-1 iso-ir-100 iso8859-1 iso88591 iso_8859-1 iso_8859-1:1987 l1 latin1 us-ascii windows-1252 x-cp1252",
        "41809FA4B0C5E6FE",
        "A\u20AC\u0178\u00A4\u00B0\u00C5\u00E6\u00FE"
    )]
    [InlineData("cp1253 windows-1253 x-cp1253", "41809FA4B0C5E6FE", "A\u20AC\u009F\u00A4\u00B0\u0395\u03B6\u03CE")]
    [InlineData(
        "cp1254 csisolatin5 iso-8859-9 iso-ir-148 iso8859-9 iso88599 iso_8859-9 iso_8859-9:1989 l5 latin5 windows-1254 x-cp1254",
        "41809FA4B0C5E6FE",
        "A\u20AC\u0178\u00A4\u00B0\u00C5\u00E6\u015F"
    )]
    [InlineData("cp1255 windows-1255 x-cp1255", "41809FA4B0C5E6FE", "A\u20AC\u009F\u20AA\u00B0\u05B5\u05D6\u200F")]
    [InlineData("cp1256 windows-1256 x-cp1256", "41809FA4B0C5E6FE", "A\u20AC\u06BA\u00A4\u00B0\u0625\u0648\u200F")]
    [InlineData("cp1257 windows-1257 x-cp1257", "41809FA4B0C5E6FE", "A\u20AC\u009F\u00A4\u00B0\u00C5\u0119\u017E")]
    [InlineData("cp1258 windows-1258 x-cp1258", "41809FA4B0C5E6FE", "A\u20AC\u0178\u00A4\u00B0\u00C5\u00E6\u20AB")]
    [InlineData("x-mac-cyrillic x-mac-ukrainian", "41809FA4B0C5E6FE", "A\u0410\u042F\u00A7\u221E\u2248\u0436\u044E")]
    [InlineData("chinese csgb2312 csiso58gb231280 gb2312 gb_2312 gb_2312-80 gbk iso-ir-58 x-gbk", "C4E3BAC3", "\u4F60\u597D")]
    [InlineData("gb18030", "C4E3BAC381308130", "\u4F60\u597D\u0080")]
    [InlineData("big5 big5-hkscs cn-big5 csbig5 x-x-big5", "A7DAA4A3", "\u6211\u4E0D")]
    [InlineData("cseucpkdfmtjapanese euc-jp x-euc-jp", "C6FCCBDCA4A2", "\u65E5\u672C\u3042")]
    [InlineData("csiso2022jp iso-2022-jp", "1B2442467C4B5C1B284241", "\u65E5\u672CA")]
    [InlineData(
        "csshiftjis ms932 ms_kanji shift-jis shift_jis sjis windows-31j x-sjis",
        "93FA967B82A0B1",
        "\u65E5\u672C\u3042\uFF71"
    )]
    [InlineData(
        "cseuckr csksc56011987 euc-kr iso-ir-149 korean ks_c_5601-1987 ks_c_5601-1989 ksc5601 ksc_5601 windows-949",
        "C7D1B1DB8141",
        "\uD55C\uAE00\uAC02"
    )]
    [InlineData("unicodefffe utf-16be", "00E94E2D", "\u00E9\u4E2D")]
    [InlineData("csunicode iso-10646-ucs-2 ucs-2 unicode unicodefeff utf-16 utf-16le", "E9002D4E", "\u00E9\u4E2D")]
    [InlineData("x-user-defined", "41809FA4B0C5E6FE", "A\uF780\uF79F\uF7A4\uF7B0\uF7C5\uF7E6\uF7FE")]
    public void Every_label_has_its_encoding(string labels, string bytes, string expected)
    {
        foreach (string label in labels.Split(' '))
            Assert.Equal(expected, WebTextDecoder.Decode(Convert.FromHexString(bytes), label, Encoding.UTF8));
    }

    [Theory]
    [InlineData(" UTF-8\r\n", "é")]
    [InlineData("\tIso-8859-1 ", "Ã©")]
    [InlineData("\u00A0utf-8", null)]
    [InlineData("utf-7", null)]
    [InlineData("utf-32", null)]
    [InlineData("ibm037", null)]
    [InlineData("windows-65001", null)]
    [InlineData("1252", null)]
    [InlineData("a-label-longer-than-any-other", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_label_is_taken_in_any_case_and_an_unknown_one_not_at_all(string? label, string? expected) =>
        Assert.Equal(expected, WebTextDecoder.Find(label)?.GetString([0xC3, 0xA9]));

    [Theory]
    [InlineData("iso-2022-kr")]
    [InlineData("hz-gb-2312")]
    [InlineData("Replacement")]
    public void An_encoding_that_hides_markup_gives_no_text(string label)
    {
        Assert.Equal("\uFFFD", WebTextDecoder.Decode("<script>"u8, label, Encoding.UTF8));
        Assert.Equal("", WebTextDecoder.Decode([], label, Encoding.UTF8));
    }

    [Theory]
    [InlineData("41FF42", "utf-8", "A\uFFFDB")]
    [InlineData("41FF", "shift_jis", "A\uFFFD")]
    [InlineData("41FF42", "euc-jp", "A\uFFFDB")]
    [InlineData("41FF42", "gbk", "A\uFFFDB")]
    [InlineData("41803542", "gbk", "A\u20AC5B")]
    [InlineData("41FF42", "big5", "A\uFFFDB")]
    [InlineData("41FF42", "euc-kr", "A\uFFFDB")]
    [InlineData("41FF42", "windows-874", "A\uFFFDB")]
    [InlineData("004100", "utf-16be", "A\uFFFD")]
    public void What_cannot_be_read_is_replaced(string bytes, string label, string expected) =>
        Assert.Equal(expected, WebTextDecoder.Decode(Convert.FromHexString(bytes), label, Encoding.UTF8));

    [Theory]
    [InlineData("EFBBBFC3A9", "windows-1252", "é")]
    [InlineData("FEFF00E9", "utf-8", "é")]
    [InlineData("FFFEE900", null, "é")]
    [InlineData("FFFE0000E900", null, "\0é")]
    [InlineData("EFBBC3A9", "windows-1252", "ï»Ã©")]
    [InlineData("C3A9", "windows-1252", "Ã©")]
    [InlineData("C3A9", "unknown", "é")]
    [InlineData("C3A9", null, "é")]
    [InlineData("", null, "")]
    public void A_mark_comes_before_the_charset_and_that_before_the_fallback(string bytes, string? charset, string expected) =>
        Assert.Equal(expected, WebTextDecoder.Decode(Convert.FromHexString(bytes), charset, Encoding.UTF8));

    [Fact]
    public void A_page_is_told_the_mark_or_the_charset_or_neither()
    {
        Assert.Same(Encoding.UTF8, WebTextDecoder.Choose([0xEF, 0xBB, 0xBF], "windows-1252"));
        Assert.Same(Encoding.BigEndianUnicode, WebTextDecoder.Choose("<p>"u8, "utf-16be"));
        Assert.Null(WebTextDecoder.Choose("<p>"u8, "unknown"));
        Assert.Null(WebTextDecoder.Choose([], null));
    }

    [Fact]
    public void What_an_encoding_does_not_have_is_written_as_a_question_mark()
    {
        Assert.Equal("41BCFE3F", Convert.ToHexString(WebTextDecoder.Find("iso-8859-10")!.GetBytes("A\u017Eþ\u4E2D")));
        Assert.Equal("80FF", Convert.ToHexString(WebTextDecoder.Find("x-user-defined")!.GetBytes("\uF780\uF7FF")));
        Assert.Equal("80", Convert.ToHexString(WebTextDecoder.Find("iso-8859-1")!.GetBytes("€")));
        Assert.Equal("C3A9", Convert.ToHexString(WebTextDecoder.Find("replacement")!.GetBytes("é")));
    }
}
