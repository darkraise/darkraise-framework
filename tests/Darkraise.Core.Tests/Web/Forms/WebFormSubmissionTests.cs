using System.Text;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Tests.Layout;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;
using Darkraise.Web.Networking;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

// Forms a page with a network sends: who may submit one, what its scripts hear and what the host is asked for. Orders,
// events and errors are Chrome 150's.
[Trait("Category", "Webview")]
public sealed class WebFormSubmissionTests
{
    private const string Hears =
        "var heard = []; for (const type of ['click', 'invalid', 'submit', 'formdata']) document.addEventListener(type, e => heard.push(type + ':' + e.target.id + (type == 'submit' ? ':' + (e.submitter && e.submitter.id) : '')), true);";

    private const string Form =
        "<form id=f method=post action='https://site.test/go'><input id=a name=a value=1><button id=b name=b value=2>Go</button></form><button id=other>o</button>";

    [Fact]
    public void A_click_asks_the_host_to_go_with_what_the_form_sends()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(Form, Hears);
        using (page)
        {
            Click(page.View, "#b");
            WebNavigationEventArgs e = Assert.Single(asked);
            Assert.Equal(("https://site.test/go", "https://site.test/go", false), (e.Href, e.Location, e.NewWindow));
            Assert.Equal("POST https://site.test/go application/x-www-form-urlencoded a=1&b=2", Told(e));
            Assert.Equal("click:b,submit:f:b,formdata:f", page.Eval("heard.join()"));
            Assert.Empty(page.View.Report.Items);
        }
    }

    [Fact]
    public void A_page_without_scripts_sends_its_forms_too()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(Form, runsScripts: false);
        using (page)
        {
            page.View.SetFieldValue(page.View.FieldOf("#a")!, "x y");
            Click(page.View, "#b");
            Assert.Equal("POST https://site.test/go application/x-www-form-urlencoded a=x+y&b=2", Told(Assert.Single(asked)));
        }
    }

    [Fact]
    public void Scripts_change_what_is_sent_or_stop_it()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            Form.Replace("method=post", "method=post enctype=multipart/form-data", StringComparison.Ordinal),
            """
            f.onformdata = e => {
                e.formData.set('a', '\ud800');
                e.formData.append('up', new File(['xyz'], 'n\u00e4me "1".txt', { type: 'text/plain' }));
                f.submit(); f.requestSubmit();
            };
            """
        );
        using (page)
        {
            Click(page.View, "#b");
            WebNavigation sent = Assert.Single(asked).Navigation!;
            string boundary = sent.ContentType!["multipart/form-data; boundary=".Length..];
            Assert.StartsWith("----WebKitFormBoundary", boundary, StringComparison.Ordinal);
            Assert.Equal(
                $"--{boundary}\r\nContent-Disposition: form-data; name=\"a\"\r\n\r\n\ufffd\r\n"
                    + $"--{boundary}\r\nContent-Disposition: form-data; name=\"b\"\r\n\r\n2\r\n"
                    + $"--{boundary}\r\nContent-Disposition: form-data; name=\"up\"; filename=\"näme %221%22.txt\"\r\nContent-Type: text/plain\r\n\r\nxyz\r\n"
                    + $"--{boundary}--\r\n",
                Encoding.UTF8.GetString(sent.Body!.Value.Span)
            );

            page.Eval("f.onsubmit = e => e.preventDefault()");
            Click(page.View, "#b");
            Assert.Single(asked);
        }
    }

    [Theory]
    [InlineData("f.submit()", "formdata:f", "r=")]
    [InlineData("f.requestSubmit()", "invalid:r", null)]
    [InlineData("r.value = 1, f.requestSubmit()", "submit:f:null,formdata:f", "r=1")]
    [InlineData("r.value = 1, f.requestSubmit(null)", "submit:f:null,formdata:f", "r=1")]
    [InlineData("r.value = 1, f.requestSubmit(b)", "submit:f:b,formdata:f", "r=1&b=1")]
    [InlineData("r.value = 1, f.requestSubmit(im)", "submit:f:im,formdata:f", "r=1&im.x=0&im.y=0")]
    [InlineData("b.click()", "click:b,invalid:r", null)]
    [InlineData("im.click()", "click:im,invalid:r", null)]
    [InlineData("im.formNoValidate = true, im.click()", "click:im,submit:f:im,formdata:f", "r=&im.x=0&im.y=0")]
    public void A_script_submits_with_or_without_the_checks(string source, string heard, string? sent)
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            "<form id=f action='https://site.test/go'><input id=r name=r required><button id=b name=b value=1>x</button><input type=image id=im name=im></form>",
            Hears
        );
        using (page)
        {
            Click(page.View, (700, 500));
            page.Eval($"(heard = [], {source})");
            Assert.Equal(heard, page.Eval("heard.join()"));
            Assert.Equal(sent is null ? [] : ["GET https://site.test/go?" + sent], asked.ConvertAll(Told));
        }
    }

    [Theory]
    [InlineData("f.submit()")]
    [InlineData("f.requestSubmit()")]
    [InlineData("b.click()")]
    public void A_script_sends_a_form_without_the_user(string source)
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(Form);
        using (page)
        {
            page.Eval(source);
            Assert.False(Assert.Single(asked).Navigation!.ReplacesEntry);
            Assert.Empty(page.View.Report.Items);
        }
    }

    [Theory]
    [InlineData("(f.target = '_blank', f.submit())")]
    [InlineData("(f.target = 'other', b.click())")]
    public void A_script_needs_the_users_action_for_another_window_and_uses_it_up(string source)
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(Form);
        using (page)
        {
            page.Eval(source);
            Assert.Empty(asked);
            Assert.Equal(
                ["Navigation to https://site.test/go was refused: no click or key press led to it."],
                page.View.Report.Items.Select(item => item.Message)
            );
            Click(page.View, (700, 500));
            page.Eval(source);
            Assert.Single(asked);
            page.Eval(source);
            Assert.Single(asked);
        }
    }

    [Theory]
    // The entries are those of the call; where several lead away the last one counts.
    [InlineData("f.submit(); a.value = 2", "POST https://site.test/go application/x-www-form-urlencoded a=1")]
    [InlineData(
        "a.value = 2; f.submit(); a.value = 3; f.submit()",
        "POST https://site.test/go application/x-www-form-urlencoded a=3"
    )]
    [InlineData("f.submit(); location = 'https://site.test/x'", "https://site.test/x")]
    [InlineData(
        "location = 'https://site.test/x'; f.submit()",
        "POST https://site.test/go application/x-www-form-urlencoded a=1"
    )]
    public void The_page_leaves_once_when_the_script_has_ended(string source, string expected)
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            Form,
            $"other.onclick = () => {{ {source}; console.log('ended') }}"
        );
        using (page)
        {
            page.View.NavigationRequested += (_, _) => page.Log.Add("left");
            Click(page.View, "#other");
            Assert.Equal(["ended", "left"], page.Log);
            WebNavigationEventArgs e = Assert.Single(asked);
            Assert.Equal(expected, expected.Contains(' ') ? Told(e) : e.Location);
        }
    }

    [Fact]
    public void A_target_or_control_asks_for_another_window()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(Form);
        using (page)
        {
            Click(page.View, Centre(page.View, "#b"), modifiers: WebModifiers.Control);
            page.Eval("f.target = '_blank'");
            Click(page.View, "#b");
            page.Eval("f.submit()");
            page.Eval("b.formTarget = '_self'");
            Click(page.View, "#b");
            Assert.Equal([true, true, true, false], asked.Select(e => e.NewWindow));
            Assert.All(asked, e => Assert.Equal("POST", e.Navigation!.Method));
        }
    }

    [Fact]
    public void An_image_button_tells_where_it_was_clicked()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            "<form action='https://site.test/go'><label for=im id=l>label</label><input type=image id=im name=im style='width:60px;height:40px;border:3px solid;padding:2px'><input id=t name=t></form>"
        );
        using (page)
        {
            LayoutRect box = Box(page.View, "#im");
            Click(page.View, (box.X + 13, box.Y + 24));
            Click(page.View, "#l");
            // Enter in a field clicks the form's first submit button, which an image button is.
            page.View.FocusElement("#t");
            Key(page.View, "Enter");
            Assert.Equal(
                [
                    "GET https://site.test/go?im.x=10&im.y=21&t=",
                    "GET https://site.test/go?im.x=0&im.y=0&t=",
                    "GET https://site.test/go?im.x=0&im.y=0&t=",
                ],
                asked.ConvertAll(Told)
            );
        }
    }

    [Fact]
    public void A_dialogs_form_closes_it_and_sends_nothing()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            "<dialog id=d open><form id=f method=dialog action='https://site.test/go'><button id=b value=rv>x</button></form></dialog><form id=g method=dialog action='https://site.test/go'></form>",
            Hears
        );
        using (page)
        {
            Click(page.View, "#b");
            Assert.Equal("false,rv,click:b,submit:f:b", page.Eval("[d.open, d.returnValue, ...heard].join()"));
            page.Eval("(d.show(), heard = [], f.submit())");
            Assert.Equal("false,rv,", page.Eval("[d.open, d.returnValue, ...heard].join() + ','"));
            page.Eval("(g.submit(), g.requestSubmit())");
            Assert.Equal("submit:g:null", page.Eval("heard.join()"));
            Assert.Empty(asked);
            Assert.Empty(page.View.Report.Items);
        }
    }

    [Fact]
    public void A_javascript_action_runs_in_the_page_and_others_leave_it_to_the_host()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            "<form id=f action='javascript:void(ran = heard.join())'><button id=b>x</button></form>",
            "var ran = 'no';" + Hears
        );
        using (page)
        {
            Click(page.View, "#b");
            Assert.Equal("click:b,submit:f:b,formdata:f", page.Eval("ran"));
            Assert.Empty(asked);

            page.Eval("f.action = URL.createObjectURL(new Blob(['x']))");
            Click(page.View, "#b");
            Assert.Empty(asked);
            Assert.Equal(
                ["An object URL was not opened: only a link with a download attribute saves its file."],
                page.View.Report.Items.Select(item => item.Message)
            );

            page.Eval("(f.action = 'mailto:a@b.c')");
            Click(page.View, "#b");
            WebNavigationEventArgs mail = Assert.Single(asked);
            Assert.Equal(("mailto:a@b.c", "mailto:a@b.c?", null), (mail.Href, mail.Location, mail.Navigation));
        }
    }

    [Fact]
    public void A_file_field_sends_no_file()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            "<form id=f method=post action='https://site.test/go'><input type=file name=up><button id=b>x</button></form>"
        );
        using (page)
        {
            Click(page.View, "#b");
            page.Eval("(f.enctype = 'multipart/form-data')");
            Click(page.View, "#b");
            Assert.EndsWith(" up=", Told(asked[0]), StringComparison.Ordinal);
            Assert.Contains(
                "\r\nContent-Disposition: form-data; name=\"up\"; filename=\"\"\r\nContent-Type: application/octet-stream\r\n\r\n\r\n--",
                Told(asked[1]),
                StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public void A_hard_wrapped_text_area_sends_the_lines_it_shows()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            "<form id=f action='https://site.test/go'><textarea name=t wrap=HARD style='width:70px;padding:0;border:0;font-size:10px'>aaaa bbbb cc\n\nddddddd</textarea><textarea name=u wrap=hard style='display:none'>aaaa bbbb cc</textarea><button id=b>x</button></form>"
        );
        using (page)
        {
            Click(page.View, "#b");
            Assert.Equal(
                "GET https://site.test/go?t=aaaa+%0D%0Abbbb+cc%0D%0A%0D%0Addddddd&u=aaaa+bbbb+cc",
                Told(Assert.Single(asked))
            );
            Assert.Equal("aaaa \nbbbb cc", page.Eval("new FormData(f).get('t').split('\\n\\n')[0]"));
        }
    }

    [Theory]
    [InlineData(
        "f.requestSubmit(a)",
        "TypeError: Failed to execute 'requestSubmit' on 'HTMLFormElement': The specified element is not a submit button."
    )]
    [InlineData(
        "f.requestSubmit('a')",
        "TypeError: Failed to execute 'requestSubmit' on 'HTMLFormElement': parameter 1 is not of type 'HTMLElement'."
    )]
    [InlineData(
        "f.requestSubmit(other)",
        "NotFoundError: Failed to execute 'requestSubmit' on 'HTMLFormElement': The specified element is not owned by this form element."
    )]
    public void Only_a_button_of_the_form_submits_it(string source, string expected)
    {
        (Scripted.Page page, _) = Open(Form);
        using (page)
            Assert.Equal(expected, page.Throws(source));
    }

    [Fact]
    public void What_cannot_be_sent_is_reported_and_a_form_outside_the_page_is_not_sent()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(
            Form,
            "f.onformdata = e => { const file = new Blob(['x'.repeat(1000)]); for (let i = 0; i < 100; i++) e.formData.append('x', file) }",
            limits: new WebLimits { MaxResourceBytes = 50_000 }
        );
        using (page)
        {
            page.Eval("(f.enctype = 'multipart/form-data')");
            Click(page.View, "#b");
            PageReportItem item = Assert.Single(page.View.Report.Items);
            Assert.Equal(
                (PageIssueKind.Limit, "The form was not sent: it is larger than a page may send."),
                (item.Kind, item.Message)
            );
            page.Eval(
                "(g => { g.action = 'https://site.test/'; g.submit(); g.requestSubmit() })(document.createElement('form'))"
            );
            Assert.Empty(asked);
            Assert.Single(page.View.Report.Items);
        }
    }

    [Fact]
    public void A_host_that_closes_the_page_meanwhile_is_asked_for_nothing_more()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(Form, "f.onformdata = () => alert('x')");
        using (page)
        {
            page.Host.AlertShown = _ => page.View.Unload();
            Click(page.View, "#b");
            Assert.Empty(asked);
        }
    }

    [Fact]
    public void Without_a_network_every_way_to_submit_is_reported_as_before()
    {
        (Scripted.Page page, List<WebNavigationEventArgs> asked) = Open(Form, Hears, isOnline: false);
        using (page)
        {
            Click(page.View, "#b");
            page.Eval("(b.click(), f.requestSubmit(), f.submit())");
            Assert.Equal("click:b,submit:f:b,click:b,submit:f:b,submit:f:null", page.Eval("heard.join()"));
            Assert.Empty(asked);
            Assert.All(
                page.View.Report.Items,
                item => Assert.Equal("Form submission is not supported: the form was not sent.", item.Message)
            );
            Assert.Equal(4, page.View.Report.Items.Sum(item => item.Count));
        }
    }

    [Theory]
    [InlineData(
        "[f, g].map(e => [e.method, e.enctype, e.encoding, e.action, e.target, e.acceptCharset].join()).join(';')",
        "get,application/x-www-form-urlencoded,application/x-www-form-urlencoded,,,;get,application/x-www-form-urlencoded,application/x-www-form-urlencoded,https://site.test/a%20b,t,u"
    )]
    [InlineData(
        "[b, c, i, j].map(e => [e.formMethod, e.formEnctype, e.formAction, e.formTarget, e.formNoValidate].join()).join(';')",
        ",,,,false;get,application/x-www-form-urlencoded,https://site.test/q?r,z,false;,,,,false;post,text/plain,,,false"
    )]
    [InlineData(
        "(g.encoding = 'multipart/form-data', g.method = 'post', c.formMethod = 'dialog', c.formNoValidate = true, g.outerHTML + c.outerHTML)",
        "<form id=\"g\" method=\"post\" enctype=\"multipart/form-data\" action=\"https://site.test/a b\" target=\"t\" accept-charset=\"u\"></form><button id=\"c\" formmethod=\"dialog\" formenctype=\"yy\" formaction=\"https://site.test/q?r\" formtarget=\"z\" formnovalidate=\"\"></button>"
    )]
    public void Scripts_read_and_write_what_a_form_does(string source, string expected)
    {
        (Scripted.Page page, _) = Open(
            "<form id=f></form><form id=g method=XX enctype=YY action='https://site.test/a b' target=t accept-charset=u></form><button id=b></button><button id=c formmethod=xx formenctype=yy formaction='https://site.test/q?r' formtarget=z></button><input id=i type=submit><input id=j type=submit formmethod=POST formenctype=TEXT/PLAIN>"
        );
        using (page)
            Assert.Equal(expected, page.Eval(source).Replace("about:blank", "", StringComparison.Ordinal));
    }

    private static string Told(WebNavigationEventArgs e)
    {
        WebNavigation sent = e.Navigation!;
        Assert.Equal(e.Location, sent.Address);
        return sent.Body is { } body
            ? $"{sent.Method} {sent.Address} {sent.ContentType} {Encoding.UTF8.GetString(body.Span)}"
            : $"{sent.Method} {sent.Address}";
    }

    private static (Scripted.Page Page, List<WebNavigationEventArgs> Asked) Open(
        string body,
        string script = "",
        bool isOnline = true,
        bool runsScripts = true,
        WebLimits? limits = null
    )
    {
        var log = new List<string>();
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = WebUnitLayout.Measurer(),
                Media = new CssMedia { ViewportWidth = 800, ViewportHeight = 600 },
                Limits = limits ?? WebLimits.Default,
                Network = isOnline ? new NoNetwork() : null,
                RunsScripts = runsScripts,
                ScriptConsole = (_, line) => log.Add(line),
            },
            host
        );
        var asked = new List<WebNavigationEventArgs>();
        page.NavigationRequested += (_, e) => asked.Add(e);
        Task<WebLoadResult> load = page.LoadHtml(
            $"<!doctype html><title>Test</title><body>{body}{(runsScripts ? $"<script>{script}</script>" : "")}",
            AppContext.BaseDirectory
        );
        host.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);
        page.Update();
        return (new Scripted.Page(page, host, log), asked);
    }

    // A page asks its host to go, and nothing itself.
    private sealed class NoNetwork : IPageNetwork
    {
        public Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException(request.Address);

        public string GetScriptCookies(string address, NetworkInitiator page) => "";

        public void SetScriptCookie(string address, NetworkInitiator page, string cookie) { }
    }
}
