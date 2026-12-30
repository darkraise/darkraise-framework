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
