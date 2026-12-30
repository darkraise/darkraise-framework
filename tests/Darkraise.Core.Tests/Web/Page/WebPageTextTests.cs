using System.Text;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// The encoding of a page and of its files: whose word counts, by which names, and what a form then sends.
[Trait("Category", "Webview")]
public sealed class WebPageTextTests
{
    private const string Address = "https://site.test/dir/page.html";
    private const string Script = "<script>0</script>";

    private static Encoding Known(string name) =>
        CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);

    private static NetworkPage Open(string html, string written, string? charset = null) =>
        new FakeNetwork().Give(Address, "text/html", Known(written).GetBytes(html), charset: charset).Open(Address);

    [Fact]
    public void No_name_of_an_encoding_throws_and_none_is_utf_7()
    {
        string[] names =
        [
            .. Encoding.GetEncodings().Select(encoding => encoding.Name),
            .. CodePagesEncodingProvider.Instance.GetEncodings().Select(encoding => encoding.Name),
            "unicode-1-1-utf-7",
            "x-unicode-1-1-utf-7",
            "x-unicode-2-0-utf-7",
            "unicode-2-0-utf-7",
            "csunicode11utf7",
            "utf-7",
            "ebcdic-cp-us",
            "utf-32",
            "",
            "\0",
        ];
        foreach (string name in names)
            Assert.NotEqual(65000, PageText.EncodingOf(name)?.CodePage);
        Assert.Null(PageText.EncodingOf("unicode-1-1-utf-7"));
        Assert.Null(PageText.EncodingOf(null));
    }

    // Every name and alias of .NET's own tables (10.0) that is no label of the Encoding standard.
    private const string OnlyNet =
        "437 ansi_x3.4-1986 ccsid00858 ccsid00924 ccsid01140 ccsid01141 ccsid01142 ccsid01143 ccsid01144 ccsid01145 ccsid01146 "
        + "ccsid01147 ccsid01148 ccsid01149 cn-gb cp00858 cp00924 cp01140 cp01141 cp01142 cp01143 cp01144 cp01145 "
        + "cp01146 cp01147 cp01148 cp01149 cp037 cp1025 cp1026 cp273 cp278 cp280 cp284 cp285 cp290 cp297 cp367 cp420 "
        + "cp423 cp424 cp437 cp500 cp50227 cp850 cp852 cp855 cp857 cp858 cp860 cp861 cp862 cp863 cp864 cp865 cp869 "
        + "cp870 cp871 cp875 cp880 cp905 csascii csgb231280 csibm037 csibm1026 csibm273 csibm277 csibm278 csibm280 "
        + "csibm284 csibm285 csibm290 csibm297 csibm420 csibm423 csibm424 csibm500 csibm870 csibm871 csibm880 csibm905 "
        + "csibmthai cspc8codepage437 csunicode11utf7 cswindows31j din_66003 dos-720 dos-862 ebcdic-cp-ar1 ebcdic-cp-be "
        + "ebcdic-cp-ca ebcdic-cp-ch ebcdic-cp-dk ebcdic-cp-es ebcdic-cp-fi ebcdic-cp-fr ebcdic-cp-gb ebcdic-cp-gr "
        + "ebcdic-cp-he ebcdic-cp-is ebcdic-cp-it ebcdic-cp-nl ebcdic-cp-no ebcdic-cp-roece ebcdic-cp-se ebcdic-cp-tr "
        + "ebcdic-cp-us ebcdic-cp-wt ebcdic-cp-yu ebcdic-cyrillic ebcdic-de-273+euro ebcdic-dk-277+euro "
        + "ebcdic-es-284+euro ebcdic-fi-278+euro ebcdic-fr-297+euro ebcdic-gb-285+euro ebcdic-international-500+euro "
        + "ebcdic-is-871+euro ebcdic-it-280+euro ebcdic-jp-kana ebcdic-latin9--euro ebcdic-no-277+euro "
        + "ebcdic-se-278+euro ebcdic-us-37+euro euc-cn extended_unix_code_packed_format_for_japanese gb2312-80 gb231280 "
        + "german ibm-thai ibm00858 ibm00924 ibm01047 ibm01140 ibm01141 ibm01142 ibm01143 ibm01144 ibm01145 ibm01146 "
        + "ibm01147 ibm01148 ibm01149 ibm037 ibm1026 ibm273 ibm277 ibm278 ibm280 ibm284 ibm285 ibm290 ibm297 ibm367 "
        + "ibm420 ibm423 ibm424 ibm437 ibm500 ibm737 ibm775 ibm850 ibm852 ibm855 ibm857 ibm860 ibm861 ibm862 ibm863 "
        + "ibm864 ibm865 ibm869 ibm870 ibm871 ibm880 ibm905 irv iso-2022-jpeuc iso-2022-kr-7 iso-2022-kr-7bit "
        + "iso-2022-kr-8 iso-2022-kr-8bit iso-ir-6 iso646-us iso_646.irv:1991 johab koi8r ks-c-5601 ks-c5601 ks_c_5601 "
        + "ks_c_5601_1987 latin9 norwegian ns_4551-1 pc-multilingual-850+euro sen_850200_b swedish unicode-1-1-utf-7 "
        + "unicode-2-0-utf-7 unicode-2-0-utf-8 us utf-32 utf-32be utf-32le utf-7 x-ansi x-chinese-cns x-chinese-eten "
        + "x-cp20001 x-cp20003 x-cp20004 x-cp20005 x-cp20261 x-cp20269 x-cp20936 x-cp20949 x-cp50227 "
        + "x-ebcdic-koreanextended x-euc x-euc-cn x-europa x-ia5 x-ia5-german x-ia5-norwegian x-ia5-swedish x-iscii-as "
        + "x-iscii-be x-iscii-de x-iscii-gu x-iscii-ka x-iscii-ma x-iscii-or x-iscii-pa x-iscii-ta x-iscii-te "
        + "x-mac-arabic x-mac-ce x-mac-chinesesimp x-mac-chinesetrad x-mac-croatian x-mac-greek x-mac-hebrew "
        + "x-mac-icelandic x-mac-japanese x-mac-korean x-mac-romanian x-mac-thai x-mac-turkish x-ms-cp932 "
        + "x-unicode-1-1-utf-7 x-unicode-1-1-utf-8 x-unicode-2-0-utf-7 x-unicode-2-0-utf-8";

    [Fact]
    public void A_name_that_only_dotnet_knows_is_no_encoding_of_the_web()
    {
        string[] names = OnlyNet.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (string name in names)
        {
            // Of a name such as utf-7 it throws, which is why the page never asks it.
            if (!name.Contains("utf-7", StringComparison.Ordinal) && !name.Contains("utf7", StringComparison.Ordinal))
                Assert.NotNull(Known(name));
            foreach (string label in (string[])[name, name.ToUpperInvariant(), $" {name}\t"])
                Assert.True(PageText.EncodingOf(label) is null && PageText.EncodingInMarkup(label) is null, name);
        }

        FakeNetwork network = new FakeNetwork().Html(
            Address,
            "<title>Caf\u00e9</title><script>window.said = []</script>"
                + string.Concat(names.Select((name, i) => $"<script src=/{i}.js charset='{name}'></script>"))
        );
        for (int i = 0; i < names.Length; i++)
            network.Give($"https://site.test/{i}.js", "text/javascript", "said.push('\u00e9')", charset: names[i]);
        using NetworkPage page = network.Open(Address);
        Assert.Equal($"{names.Length} true", page.Eval("said.length + ' ' + said.every(one => one === '\u00e9')"));
    }

    [Theory]
    [InlineData("utf-7")]
    [InlineData("x-unicode-2-0-utf-7")]
    [InlineData("utf-32")]
    [InlineData("ibm037")]
    [InlineData("iso-2022-kr-7bit")]
    public void A_servers_encoding_that_the_web_does_not_know_is_passed_over(string charset)
    {
        foreach (string type in (string[])["text/html", "text/plain"])
        {
            using NetworkPage page = new FakeNetwork().Give(Address, type, "Caf\u00e9 +AGE-", charset: charset).Open(Address);
            Assert.Equal("Caf\u00e9 +AGE-", WebInteraction.Element(page.View, "body").InnerText);
        }
    }

    [Fact]
    public void A_page_and_a_script_that_say_utf_7_are_read_without_it()
    {
        using NetworkPage page = new FakeNetwork()
            .Html(
                Address,
                "<meta charset='unicode-1-1-utf-7'><title>+AGE-</title><script src=s.js charset='x-unicode-2-0-utf-7'></script>"
            )
            .Give("https://site.test/dir/s.js", "text/javascript", "window.a = '+AGE-'", charset: "csunicode11utf7")
            .Open(Address);

        Assert.Equal(("+AGE-", "+AGE-"), (page.View.Title, page.Eval("a")));
    }

    [Theory]
    [InlineData("cp1251", "\u0416", "windows-1251", "windows-1251")]
    [InlineData("ansi_x3.4-1968", "\u20ac", "windows-1252", "windows-1252")]
    [InlineData("l1", "\u20ac", "windows-1252", "windows-1252")]
    [InlineData("koi8_r", "\u0416", "koi8-r", "KOI8-R")]
    [InlineData("ms932", "\u3042", "shift_jis", "Shift_JIS")]
    [InlineData("windows-949", "\ud55c", "ks_c_5601-1987", "EUC-KR")]
    [InlineData("iso8859-15", "\u20ac", "iso-8859-15", "ISO-8859-15")]
    [InlineData("866", "\u0416", "ibm866", "IBM866")]
    [InlineData("gb2312", "\u6f22", "gb18030", "GBK")]
    [InlineData("gb18030", "\u6f22", "gb18030", "gb18030")]
    public void A_page_is_read_by_the_names_of_the_encoding_standard(string label, string title, string written, string named)
    {
        using NetworkPage page = Open($"<title>{title}</title>{Script}", written, label);

        Assert.Equal((title, named), (page.View.Title, page.Eval("document.characterSet")));
    }

    [Theory]
    [InlineData("windows-1252", "windows-1252")]
    [InlineData("utf-8", "UTF-8")]
    public void A_page_without_a_word_on_it_is_utf_8_or_an_old_one(string written, string named)
    {
        using NetworkPage page = Open($"<title>Caf\u00e9</title>{Script}", written);
        Assert.Equal(("Caf\u00e9", named), (page.View.Title, page.Eval("document.characterSet")));

        using NetworkPage text = new FakeNetwork()
            .Give(Address, "text/plain", Known(written).GetBytes("Caf\u00e9"))
            .Open(Address);
        Assert.Equal("Caf\u00e9", WebInteraction.Element(text.View, "pre").InnerText);
    }

    [Theory]
    [InlineData("<meta name=description content='about charset=koi8-r text'>", "UTF-8")]
    [InlineData("<!-- <meta charset=koi8-r> --><meta charset=utf-8>", "UTF-8")]
    [InlineData("<script>'<meta charset=koi8-r>'</script>", "UTF-8")]
    [InlineData("<meta content='text/html; charset=koi8-r'>", "UTF-8")]
    [InlineData("<meta charset=nonsense><meta charset=windows-1251>", "windows-1251")]
    [InlineData("<META content='text/html; CharSet = \"windows-1251\"' HTTP-EQUIV=Content-Type>", "windows-1251")]
    [InlineData("<meta http-equiv=content-type content='charset charset=windows-1251;x'>", "windows-1251")]
    [InlineData("<meta charset=utf-16>", "UTF-8")]
    [InlineData("<body><p><meta charset=windows-1251>", "windows-1251")]
    public void What_the_markup_declares_is_read_as_a_browser_does(string start, string named)
    {
        using NetworkPage page = Open(start + "<title>\u0416</title>" + Script, named);

        Assert.Equal(("\u0416", named), (page.View.Title, page.Eval("document.characterSet")));
    }

    [Fact]
    public void A_declaration_is_looked_for_to_the_end_of_the_head()
    {
        string style = $"<head><style>{new string(' ', 5000)}</style>";
        using NetworkPage late = Open($"{style}<meta charset=windows-1251><title>\u0416</title>", "windows-1251");
        Assert.Equal("\u0416", late.View.Title);

        using NetworkPage after = Open($"{style}</head><p><meta charset=windows-1251><title>\u0416</title>", "utf-8");
        Assert.Equal("\u0416", after.View.Title);
    }

    [Fact]
    public void A_form_of_a_gbk_page_is_sent_in_gbk()
    {
        using NetworkPage page = Open(
            "<form action=/go accept-charset=''><input name=q value='\u00e9\u20ac\U0001F600'><input type=hidden name=_charset_></form>"
                + Script,
            "gb18030",
            "gbk"
        );
        page.Run("document.forms[0].submit()");
        page.Settle();

        Assert.Equal("https://site.test/go?q=%A8%A6%80%26%23128512%3B&_charset_=GBK", page.Next.Address);
    }

    [Fact]
    public void Plain_text_breaks_only_where_its_lines_do()
    {
        using NetworkPage page = new FakeNetwork()
            .Give(Address, "text/plain", "a\r\nb\rc\nd\fe\u0085f\u2028g", charset: "utf-8")
            .Open(Address);

        Assert.Equal("a\nb\nc\nd\fe\u0085f\u2028g", WebInteraction.Element(page.View, "pre").InnerText);
    }

    [Fact]
    public void Without_a_network_a_script_that_says_utf_7_is_read_too()
    {
        using var folder = new TempFolder();
        folder.Write("s.js", "document.title = '+AGE-'");
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(WebPages.Options(), host);

        Task<WebLoadResult> load = page.LoadHtml("<script src=s.js charset='unicode-1-1-utf-7'></script>", folder.Path);
        host.RunUntilIdle();

        Assert.Equal((true, "+AGE-"), (load.Result.IsLoaded, page.Title));
    }
}
