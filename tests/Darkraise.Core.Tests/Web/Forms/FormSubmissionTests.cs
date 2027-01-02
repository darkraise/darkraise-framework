using System.Text;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Forms;

// What a form sends and where, without a page. Each expected text is what Chrome 150 sent to a server, but where a comment
// says otherwise.
[Trait("Category", "Webview")]
public sealed class FormSubmissionTests
{
    private const string Page = "http://site.test/dir/page?old=1#top";
    private const string Fields =
        "<input name='a b' value=\"é&=+ *-._~!'()%\"><input name=u value='漢€'><textarea name=ta>\nl1\nl2</textarea>";
    private const string Charset = "<input type=hidden name=_charset_ value=x>";
    private const string Boundary = "----WebKitFormBoundaryABCDEFGHIJKLMNOP";

    [Theory]
    [InlineData(
        "<form method=post action=/go>" + Fields,
        "a+b=%C3%A9%26%3D%2B+*-._%7E%21%27%28%29%25&u=%E6%BC%A2%E2%82%AC&ta=l1%0D%0Al2"
    )]
    [InlineData("<form method=post action=/go>", "")]
    [InlineData(
        "<form method=post action=/go><input name='q&quot;n&#10;m&#13;%é' value='v1&quot;%'>",
        "q%22n%0D%0Am%0D%0A%25%C3%A9=v1%22%25"
    )]
    [InlineData("<form method=post action=/go><input type=file name=fi><button id=b name=bn value=bv>", "fi=&bn=bv")]
    [InlineData(
        "<form method=post action=/go><button name=c value=1></button><input type=submit id=b name=s dirname=s.d>",
        "s.d=ltr&s=Submit"
    )]
    [InlineData("<form method=post action=/go><button id=b name=s value=1 dirname=s.d>", "s=1")]
    [InlineData("<form method=post action=/go><input type=image id=b name=im value=v><input type=image name=o>", "im.x=7&im.y=9")]
    [InlineData("<form method=post action=/go><input type=image id=b>", "x=7&y=9")]
    [InlineData("<form method=post action=/go><input name=_charset_ value=x>", "_charset_=x")]
    [InlineData(
        "<form method=post action=/go><input name=mu type=email multiple value=' a@b , c@d '><input name=dt type=date value=2020-01-02><input name=s value='a&#10;b'><select name=se><option disabled selected>x</select><object name=o></object><output name=ou>1</output>",
        "mu=a%40b%2Cc%40d&dt=2020-01-02&s=ab"
    )]
    [InlineData(
        "<form method=post action=/go id=f><input name=a value=1 form=g></form><input name=b value=2 form=f><form id=g></form>",
        "b=2"
    )]
    [InlineData(
        "<form method=post action=/go><input name=a dirname=a.d value=x><p dir=rtl><input name=b dirname=b.d value=y><input name=c dir=auto dirname=c.d value='1 ש a'><input type=hidden name=h dirname=h.d value=q><input type=number name=n dirname=n.d value=1><textarea name=t dirname=t.d dir=auto>1</textarea><input type=checkbox name=ck checked dirname=ck.d><input dirname=noname value=1><input name=e dirname='' value=2><input name=bad dir=xx dirname=bd></p><p dir=auto>ש<input name=z dirname=z.d></p>",
        "a=x&a.d=ltr&b=y&b.d=rtl&c=1+%D7%A9+a&c.d=rtl&h=q&h.d=rtl&n=1&t=1&t.d=ltr&ck=on&e=2&=rtl&bad=&bd=rtl&z=&z.d=rtl"
    )]
    [InlineData(
        "<form method=post action=/go><p dir=rtl><input type=tel name=a dirname=a.d value=1><input type=tel dir=auto name=b dirname=b.d value=א><input type=tel dir=rtl name=c dirname=c.d value=1><bdi>א<input name=d dirname=d.d value=1></bdi></p>",
        "a=1&a.d=ltr&b=%D7%90&b.d=rtl&c=1&c.d=rtl&d=1&d.d=rtl"
    )]
    public void Names_and_values_are_escaped_for_an_address(string markup, string expected)
    {
        WebNavigation sent = Assert.IsType<WebNavigation>(Create(markup).Navigation);
        Assert.Equal(expected, Encoding.ASCII.GetString(sent.Body!.Value.Span));
        Assert.Equal(
            ("POST", "http://site.test/go", "application/x-www-form-urlencoded"),
            (sent.Method, sent.Address, sent.ContentType)
        );
    }

    [Theory]
    [InlineData(
        "windows-1252",
        "utf-8",
        "a+b=%E9%26%3D%2B+*-._%7E%21%27%28%29%25&u=%26%2328450%3B%80&ta=l1%0D%0Al2&_charset_=windows-1252"
    )]
    [InlineData(
        "iso-8859-1",
        "utf-8",
        "a+b=%E9%26%3D%2B+*-._%7E%21%27%28%29%25&u=%26%2328450%3B%80&ta=l1%0D%0Al2&_charset_=windows-1252"
    )]
    [InlineData(
        "nope, x-sjis utf-8",
        "utf-8",
        "a+b=%26%23233%3B%26%3D%2B+*-._%7E%21%27%28%29%25&u=%8A%BF%26%238364%3B&ta=l1%0D%0Al2&_charset_=Shift_JIS"
    )]
    [InlineData(
        "utf-16",
        "utf-8",
        "a+b=%C3%A9%26%3D%2B+*-._%7E%21%27%28%29%25&u=%E6%BC%A2%E2%82%AC&ta=l1%0D%0Al2&_charset_=UTF-8"
    )]
    [InlineData("nope", "utf-8", "a+b=%C3%A9%26%3D%2B+*-._%7E%21%27%28%29%25&u=%E6%BC%A2%E2%82%AC&ta=l1%0D%0Al2&_charset_=UTF-8")]
    [InlineData(
        "",
        "windows-1252",
        "a+b=%E9%26%3D%2B+*-._%7E%21%27%28%29%25&u=%26%2328450%3B%80&ta=l1%0D%0Al2&_charset_=windows-1252"
    )]
    public void A_form_is_sent_in_the_charset_it_accepts_or_the_documents(string accepts, string document, string expected)
    {
        string markup = $"<form method=post action=/go accept-charset='{accepts}'>{Fields}{Charset}";
        Encoding encoding = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(document) ?? Encoding.UTF8;
        Assert.Equal(expected, Text(Create(markup, encoding: encoding)));
    }

    [Theory]
    [InlineData("gb2312", "漢é𝄞", "%9Dh%A8%A6%26%23119070%3B&_charset_=GBK")]
    [InlineData("euc-kr", "한é€", "%C7%D1%26%23233%3B%A2%E6&_charset_=EUC-KR")]
    [InlineData("shift_jis", "ｱ～―ソ", "%B1%81%60%81%5C%83%5C&_charset_=Shift_JIS")]
    [InlineData("iso-2022-jp", "漢a\\~€", "%1B%24B4A%1B%28Ba%5C%7E%26%238364%3B&_charset_=ISO-2022-JP")]
    [InlineData("big5", "漢é€", "%BA%7E%26%23233%3B%A3%E1&_charset_=Big5")]
    [InlineData("euc-jp", "漢é―～", "%B4%C1%26%23233%3B%A1%BD%A1%C1&_charset_=EUC-JP")]
    [InlineData("gb18030", "漢é𝄞", "%9Dh%A8%A6%942%BE4&_charset_=gb18030")]
    [InlineData("\tISO-8859-2,utf-8", "ł€", "%B3%26%238364%3B&_charset_=ISO-8859-2")]
    [InlineData("nope,koi8-r;utf-8", "жł", "%D0%B6%C5%82&_charset_=UTF-8")]
    public void What_a_charset_lacks_is_a_numeric_reference(string accepts, string value, string expected) =>
        Assert.Equal(
            "a=" + expected,
            Text(Create($"<form method=post action=/go accept-charset='{accepts}'><input name=a value='{value}'>{Charset}"))
        );

    [Theory]
    [InlineData("utf-8", "%F0%9D%84%9E")]
    [InlineData("gb2312", "%26%23119070%3B")]
    public void A_long_text_is_sent_whole(string accepts, string expected)
    {
        // The leading letter puts a pair of surrogates across every place where the text might be cut.
        FormEntry[] entries = [new("a", "b" + string.Concat(Enumerable.Repeat("\U0001D11E", 10_000)))];
        string sent = Text(Create($"<form method=post action=/go accept-charset={accepts}>", entries));
        Assert.Equal("a=b" + string.Concat(Enumerable.Repeat(expected, 10_000)), sent);
    }

    [Fact]
    public void Multipart_has_a_part_for_each_entry_and_escapes_the_names()
    {
        FormEntry[] entries =
        [
            new("q\"n\nm\r%é", "1\n2\r3\r\n4"),
            new("n\nm", "a\"b\nc\r%é\\.txt", new FormFile("te/st", "x\ny"u8.ToArray())),
            new("b", "blob", new FormFile("", "z"u8.ToArray())),
            new("fi", "", new FormFile("application/octet-stream", default)),
        ];
        FormSubmission sent = Create("<form method=post enctype='MULTIPART/form-data' action=/go>", entries);
        Assert.Equal($"multipart/form-data; boundary={Boundary}", sent.Navigation!.ContentType);
        Assert.Equal(
            $"--{Boundary}\r\nContent-Disposition: form-data; name=\"q%22n%0D%0Am%0D%0A%é\"\r\n\r\n1\r\n2\r\n3\r\n4\r\n"
                + $"--{Boundary}\r\nContent-Disposition: form-data; name=\"n%0D%0Am\"; filename=\"a%22b%0Ac%0D%é\\.txt\"\r\nContent-Type: te/st\r\n\r\nx\ny\r\n"
                + $"--{Boundary}\r\nContent-Disposition: form-data; name=\"b\"; filename=\"blob\"\r\nContent-Type: application/octet-stream\r\n\r\nz\r\n"
                + $"--{Boundary}\r\nContent-Disposition: form-data; name=\"fi\"; filename=\"\"\r\nContent-Type: application/octet-stream\r\n\r\n\r\n"
                + $"--{Boundary}--\r\n",
            Text(sent)
        );
        Assert.Equal($"--{Boundary}--\r\n", Text(Create("<form method=post enctype=multipart/form-data action=/go>")));
    }

    [Fact]
    public void Multipart_names_and_values_are_in_the_forms_charset()
    {
        FormSubmission sent = Create(
            "<form method=post enctype=multipart/form-data accept-charset=windows-1252 action=/go><input name=漢 value='é€\"%'>"
        );
        byte[] expected =
        [
            .. Encoding.ASCII.GetBytes($"--{Boundary}\r\nContent-Disposition: form-data; name=\"&#28450;\"\r\n\r\n"),
            0xE9,
            0x80,
            .. Encoding.ASCII.GetBytes($"\"%\r\n--{Boundary}--\r\n"),
        ];
        Assert.Equal(expected, sent.Navigation!.Body!.Value.ToArray());
    }

    [Fact]
    public void Plain_text_has_a_line_for_each_entry()
    {
        FormEntry[] entries =
        [
            new("a b", "é&=+%"),
            new("q\"n\nm", "1\n2\r3"),
            new("f", "a\"b\n.txt", new FormFile("te/st", "x"u8.ToArray())),
        ];
        FormSubmission sent = Create("<form method=post enctype=text/plain action=/go>", entries);
        Assert.Equal("text/plain", sent.Navigation!.ContentType);
        Assert.Equal("a b=é&=+%\r\nq\"n\r\nm=1\r\n2\r\n3\r\nf=a\"b\r\n.txt\r\n", Text(sent));
        Assert.Equal("", Text(Create("<form method=post enctype=text/plain action=/go>")));
    }

    [Theory]
    [InlineData("<form action='/go?x=1#frag'><input name=a value='b c'>", "GET http://site.test/go?a=b+c#frag")]
    [InlineData("<form action='/go?x=1' enctype=multipart/form-data><input type=file name=fi>", "GET http://site.test/go?fi=")]
    [InlineData("<form action=/go>", "GET http://site.test/go?")]
    [InlineData("<form><input name=a value=1>", "GET http://site.test/dir/page?a=1#top")]
    [InlineData("<form action='#x'><input name=a value=1>", "GET http://site.test/dir/page?a=1#x")]
    [InlineData("<form method=post action='  /g o/é?é '>", "POST http://site.test/g%20o/%C3%A9?%C3%A9")]
    [InlineData("<form method=post action='https://other.test:444/x#y'>", "POST https://other.test:444/x#y")]
    [InlineData(
        "<form method=post enctype=text/plain action=/go><input type=hidden name=h value=1><button id=b formaction=/other formmethod=get formenctype=text/plain>",
        "GET http://site.test/other?h=1"
    )]
    [InlineData(
        "<form method=post enctype=text/plain action=/go><input type=hidden name=h value=1><button id=b formaction='' formmethod='' formenctype=''>",
        "GET http://site.test/dir/page?h=1#top"
    )]
    [InlineData("<form method=post enctype=text/plain action=/go><button id=b formmethod=xx>", "GET http://site.test/go?")]
    [InlineData("<form method=post enctype=text/plain action=/go><button id=b formenctype=xx>", "POST http://site.test/go")]
    // Not web addresses: the host has the address alone.
    [InlineData("<form method=post action='tel:123?x=1'><input name=a value=1>", "- tel:123?x=1")]
    [InlineData("<form action='tel:123?x=1'><input name=a value='1 2'>", "- tel:123?a=1+2")]
    [InlineData("<form action='ws://a/b'><input name=a value=1>", "- ws://a/b?a=1")]
    [InlineData(
        "<form action='mailto:x@y.z?subject=q'><input name='a b' value='1+ &amp;é'>",
        "- mailto:x@y.z?a+b=1%2B+%26%C3%A9"
    )]
    [InlineData(
        "<form method=post action='mailto:x@y.z?subject=q'><input name='a b' value='1+ &amp;é'><input name=c>",
        "- mailto:x@y.z?subject=q&body=a%2Bb%3D1%252B%2B%2526%25C3%25A9%26c%3D"
    )]
    [InlineData(
        "<form method=post enctype=multipart/form-data action='mailto:x@y.z'><input name=a value=1>",
        "- mailto:x@y.z?body=a%3D1"
    )]
    // Chrome turns the plus into a space, the ampersand into a line break and the é into two letters.
    [InlineData(
        "<form method=post enctype=text/plain action='mailto:x@y.z'><input name='a b' value='1+ &amp;é'>",
        "- mailto:x@y.z?body=a%20b%3D1%2B%20%26%C3%A9%0D%0A"
    )]
    public void A_form_goes_to_its_action_or_its_buttons(string markup, string expected)
    {
        FormSubmission sent = Create(markup);
        Assert.Null(sent.Refusal);
        Assert.Equal(expected, $"{sent.Navigation?.Method ?? "-"} {sent.Location}");
        if (sent.Navigation is { } navigation)
            Assert.Equal((sent.Location, navigation.Method == "POST"), (navigation.Address, navigation.Body is not null));
    }

    [Theory]
    [InlineData("<form>", false)]
    [InlineData("<form target=_blank>", true)]
    [InlineData("<form target=_SELF>", false)]
    [InlineData("<form target=_top><button id=b formtarget=other>", true)]
    [InlineData("<form target=_blank><button id=b formtarget=''>", false)]
    [InlineData("<base target=_blank><form>", true)]
    [InlineData("<base target=_blank><form target=_parent>", false)]
    public void A_target_other_than_the_pages_window_is_a_new_one(string markup, bool opens) =>
        Assert.Equal(opens, Create(markup).NewWindow);

    [Fact]
    public void A_web_page_does_not_send_a_form_to_a_local_file()
    {
        foreach (string action in new[] { "file:///etc/hosts", "FILE:/etc/hosts", "file://server/share/x" })
        {
            FormSubmission sent = Create($"<form action='{action}'>");
            Assert.Null(sent.Navigation);
            Assert.Equal("", sent.Location);
            Assert.Equal((PageIssueKind.Html, "The form was not sent: a web page does not open a local file."), sent.Refusal);
        }
    }

    [Fact]
    public void A_local_pages_form_leads_to_a_file_without_what_it_sends()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "a b", "page.html");
        string address = WebAddress.OfFile(file);
        string other = Path.Combine(AppContext.BaseDirectory, "a b", "other.html");
        foreach (string method in new[] { "get", "post" })
        {
            WebNavigation? sent = Create(
                $"<form method={method} action='other.html?x#y'><input name=a value=1>",
                address: address
            ).Navigation;
            Assert.Equal((other + "#y", "GET", null, null), (sent!.Address, sent.Method, sent.Body, sent.ContentType));
        }
        Assert.Equal(file, Create("<form><input name=a value=1>", address: address).Navigation!.Address);
        Assert.NotNull(Create("<form action='file://server/share/x'>", address: address).Refusal);
    }

    [Fact]
    public void An_action_that_is_no_address_is_refused()
    {
        FormSubmission sent = Create("<form action='http://[/'>");
        Assert.Null(sent.Navigation);
        Assert.Equal((PageIssueKind.Html, "The form was not sent: http://[/ is not an address."), sent.Refusal);
    }

    [Fact]
    public void A_form_larger_than_its_limit_is_refused()
    {
        const string TooLarge = "The form was not sent: it is larger than a page may send.";
        // a=123 is five bytes.
        Assert.Null(Create("<form method=post action=/go><input name=a value=123>", maxBytes: 5).Refusal);
        FormSubmission sent = Create("<form method=post action=/go><input name=a value=1234>", maxBytes: 5);
        Assert.Null(sent.Navigation);
        Assert.Equal((PageIssueKind.Limit, TooLarge), sent.Refusal);

        // One set of bytes that many entries share is counted for each.
        var file = new FormFile("a/b", new byte[1 << 20]);
        FormEntry[] files = [.. Enumerable.Repeat(new FormEntry("f", "x", file), 1000)];
        foreach (string type in new[] { "multipart/form-data", "text/plain" })
        {
            sent = Create($"<form method=post enctype={type} action=/go>", files, maxBytes: 4 << 20);
            Assert.Equal(type != "text/plain", sent.Refusal is not null);
        }

        // An address has a limit of its own, as in Chrome.
        FormEntry[] text = [new("a", new string('x', FormSubmission.MaxAddressLength))];
        Assert.Equal((PageIssueKind.Limit, TooLarge), Create("<form action=/go>", text).Refusal);
        Assert.Equal((PageIssueKind.Limit, TooLarge), Create("<form method=post action=mailto:a@b>", text).Refusal);
        Assert.Null(Create("<form method=post action=/go>", text).Refusal);
    }

    private static string Text(FormSubmission sent) => Encoding.UTF8.GetString(sent.Navigation!.Body!.Value.Span);

    // The first form of the markup, submitted by the button b if there is one, clicked at 7, 9.
    private static FormSubmission Create(
        string markup,
        FormEntry[]? entries = null,
        string address = Page,
        Encoding? encoding = null,
        int maxBytes = 64 << 20
    )
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<!doctype html><body>" + markup,
            new HtmlParserOptions { BrowserLineBreaks = true }
        );
        HtmlElement form = document.QuerySelector("form")!;
        HtmlElement? submitter = document.QuerySelector("#b");
        encoding ??= Encoding.UTF8;
        var source = new FormEntrySource
        {
            FieldOf = FormFieldState.FromMarkup,
            Layout = static () => (DocumentLayout?)null,
            Charset = PageText.NameOf(FormSubmissionEncoding.Of(form, encoding)),
            ClickedAt = (7, 9),
        };
        WebAddress page = WebAddress.Parse(address, null)!;
        return FormSubmission.Create(
            form,
            submitter,
            entries ?? [.. FormSubmissionEntries.Of(form, submitter, source)],
            new FormPage(page, page, encoding),
            static bytes =>
            {
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = (byte)i;
            },
            maxBytes
        );
    }
}
