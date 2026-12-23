using System.Text.Json;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// A link's address and its parts, read and set as the URL standard has them. Each answer is Chrome 150's.
[Trait("Category", "Webview")]
public sealed class LinkAddressTests
{
    private const string Script =
        "const l = document.getElementById('l'); const set = (href, part, value) => { l.setAttribute('href', href); l[part] = value; return l.getAttribute('href'); };";

    private static string Quoted(string text) => $"\"{JsonEncodedText.Encode(text)}\"";

    [Theory]
    [InlineData("https://ex.com/%7Eme/%zz/ü?%41&'\"", "https://ex.com/%7Eme/%zz/%C3%BC?%41&%27%22")]
    [InlineData("tel:+1 23 ", "tel:+1 23")]
    [InlineData("mailto:a b@c.d?subject=x y", "mailto:a b@c.d?subject=x%20y")]
    [InlineData("javascript:alert(1 + 2)", "javascript:alert(1 + 2)")]
    [InlineData("data:text/html,<b>x y</b>#a b", "data:text/html,<b>x y</b>#a%20b")]
    [InlineData("data:text/plain,a\nb#c\td", "data:text/plain,a%0Ab#c%09d")]
    [InlineData("DATA:text/plain,a\nb", "data:text/plain,ab")]
    [InlineData("urn:isbn:1 2?3#4", "urn:isbn:1 2?3#4")]
    [InlineData("HTTP://EX.com:80/a/../b/./c", "http://ex.com/b/c")]
    [InlineData("https:\\\\ex.com\\a\\b?c\\d#e\\f", "https://ex.com/a/b?c\\d#e\\f")]
    [InlineData("https:ex.com/a", "https://ex.com/a")]
    [InlineData("http://ex.com/{a}|b^c`d", "http://ex.com/%7Ba%7D%7Cb%5Ec%60d")]
    [InlineData("http://ex.com/a%2e%2E/b/%2e/c", "http://ex.com/a%2e%2E/b/c")]
    [InlineData("https://ex.com/a\n b", "https://ex.com/a%20b")]
    [InlineData("http://[2001:db8:0:0:0:0:0:1]:80/", "http://[2001:db8::1]/")]
    [InlineData("http://0x7f.1/", "http://127.0.0.1/")]
    [InlineData("http://münchen.de", "http://xn--mnchen-3ya.de/")]
    [InlineData("foo://Ho%20st/a/../b", "foo://Ho%20st/b")]
    [InlineData("x-y.z+1:foo/../bar", "x-y.z+1:foo/../bar")]
    [InlineData("http://[bad", "http://[bad")]
    [InlineData("http://256.1.1.1/", "http://256.1.1.1/")]
    [InlineData("http://ex.com:99999/", "http://ex.com:99999/")]
    public void An_address_reads_as_the_standard_writes_it(string href, string expected)
    {
        using Scripted.Page page = Scripted.Open("<a id=l></a>", Script);
        Assert.Equal(expected, page.Eval($"(l.href = {Quoted(href)}, l.href)"));
    }

    [Theory]
    [InlineData("https://a.b/c", "host", "z.y:99", "https://z.y:99/c")]
    [InlineData("https://a.b:1/c", "host", "z:443", "https://z/c")]
    [InlineData("https://a.b/c", "host", "", "https://a.b/c")]
    [InlineData("https://a.b:1/c", "hostname", "z", "https://z:1/c")]
    [InlineData("https://a.b/c", "hostname", "z:80", "https://a.b/c")]
    [InlineData("https://a.b/c", "protocol", "http", "http://a.b/c")]
    [InlineData("https://a.b/c", "protocol", "mailto", "https://a.b/c")]
    [InlineData("mailto:a@b", "protocol", "tel", "tel:a@b")]
    [InlineData("https://a.b/c", "port", "81", "https://a.b:81/c")]
    [InlineData("https://a.b:81/c", "port", "", "https://a.b/c")]
    [InlineData("https://a.b:81/c", "port", "8x", "https://a.b:8/c")]
    [InlineData("https://a.b:81/c", "port", "70000", "https://a.b:81/c")]
    [InlineData("https://a.b/c?x#y", "pathname", "q r?s#t", "https://a.b/q%20r%3Fs%23t?x#y")]
    [InlineData("https://a.b/c", "pathname", "../../x/./y", "https://a.b/x/y")]
    [InlineData("mailto:a@b", "pathname", "c@d", "mailto:a@b")]
    [InlineData("https://a.b/c", "username", "m e", "https://m%20e@a.b/c")]
    [InlineData("https://a.b/c", "password", "p:w@", "https://:p%3Aw%40@a.b/c")]
    [InlineData("https://a.b/c", "search", "a#b'", "https://a.b/c?a%23b%27")]
    [InlineData("https://a.b/%7E", "hash", "z", "https://a.b/%7E#z")]
    [InlineData("https://a.b/c", "origin", "https://z", "https://a.b/c")]
    [InlineData("http://[bad", "host", "x", "http://[bad")]
    public void A_part_that_is_set_changes_the_address(string href, string part, string value, string expected)
    {
        using Scripted.Page page = Scripted.Open("<a id=l></a>", Script);
        string[] arguments = [.. new[] { href, part, value }.Select(Quoted)];
        Assert.Equal(expected, page.Eval($"set({string.Join(", ", arguments)})"));
    }

    [Theory]
    [InlineData("", "file:///C:/a/b/page.html")]
    [InlineData("x.html?q#h", "file:///C:/a/b/x.html?q#h")]
    [InlineData("../../../x.html", "file:///C:/x.html")]
    [InlineData("/x.html", "file:///C:/x.html")]
    [InlineData("file:/x.html", "file:///C:/x.html")]
    [InlineData("file:///x.html", "file:///x.html")]
    [InlineData("file:///D:/x.html", "file:///D:/x.html")]
    [InlineData("file:D|/x.html", "file:///D:/x.html")]
    [InlineData("//host/x.html", "file://host/x.html")]
    public void An_address_read_from_a_page_on_a_drive_keeps_the_drive(string href, string expected)
    {
        Assert.Equal(expected, WebAddress.Parse(href, WebAddress.Parse("file:///C:/a/b/page.html", null))?.ToString());
    }

    [Theory]
    [InlineData(@"C:\Users\Nguyễn\My%20Project\a b.html", "file:///C:/Users/Nguy%E1%BB%85n/My%2520Project/a%20b.html")]
    [InlineData("/tmp/báo%20cáo.html", "file:///tmp/b%C3%A1o%2520c%C3%A1o.html")]
    [InlineData("/100% #1?;[x].html", "file:///100%25%20%231%3F%3B[x].html")]
    [InlineData(@"/a\b.html", "file:///a%5Cb.html")]
    [InlineData(@"\\server\share\a b.html", "file://server/share/a%20b.html")]
    public void A_file_has_the_address_chrome_gives_it(string path, string address) =>
        Assert.Equal(address, WebAddress.OfFile(path));

    [Fact]
    public void A_relative_address_is_read_from_the_pages_file()
    {
        using var folder = new TempFolder();
        string file = folder.Write(
            "page.html",
            $"<a id=l></a><script>{Script}const read = href => (l.href = href, l.href.replace(document.baseURI.replace('page.html', ''), ''));</script>"
        );
        var host = new ManualWebHost();
        using var page = new Scripted.Page(WebPage.Create(Scripted.Options([]), host), host, []);
        _ = page.View.LoadAsync(file);
        host.RunUntilIdle();
        // On Windows an address without a drive keeps the page's.
        string root = WebAddress.OfFile(Path.GetPathRoot(file)!);
        Assert.Equal(
            $"sub/x.html?q#h|page.html#f|page.html?q|page.html|file://host/p|{root}p|https://a.b/",
            page.Eval("['./sub/y/../x.html?q#h', '#f', '?q', '', '//host/p', 'file:/p', 'https://a.b'].map(read).join('|')")
        );
    }
}
