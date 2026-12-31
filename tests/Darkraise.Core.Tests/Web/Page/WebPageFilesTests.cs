using System.Globalization;
using System.Text;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Images;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// The files of a web page: how each is asked for, which of them count, and what the report says of the others.
[Trait("Category", "Webview")]
public sealed class WebPageFilesTests
{
    private const string Address = "https://site.test/dir/page.html";

    [Fact]
    public void Every_file_is_asked_for_once_with_what_it_is_for_and_who_asks()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/dir/s.css", "text/css", "@import '/t.css'; @import url(//cdn.test/a/u.css);")
            .Give("https://site.test/t.css", "text/css", "p { background-image: url(img/b.png) }")
            .Give(
                "https://cdn.test/a/u.css",
                _ => FakeNetwork.Answer("https://cdn2.test/b/u.css", "text/css", "i { background: url(c.png) }"u8.ToArray())
            )
            .Give("https://site.test/dir/s.js", "text/javascript", "console.log('ran')")
            .Give("https://site.test/dir/a.png", "image/png", WebImageStoreTests.Png(8, 4))
            .Give("https://site.test/img/b.png", "image/png", WebImageStoreTests.Png(8, 4))
            .Give("https://cdn2.test/b/c.png", "image/png", WebImageStoreTests.Png(8, 4));
        using NetworkPage page = network.OpenHtml(
            "<!doctype html><link rel=preload as=script href=s.js><link rel=preload as=image href=a.png>"
                + "<link rel=preload as=font href=f.woff2><link rel=stylesheet href=s.css><link rel=stylesheet href='./s.css'>"
                + "<p>x <i>y</i><img src=a.png><img src='/dir/a.png'><script src=s.js></script><script src='s.js#x'></script>"
        );
        page.Settle();
        page.Host.RunUntilIdle();

        Assert.Equal(["ran", "ran"], page.Log);
        Assert.Equal(network.Asked.Distinct(), network.Asked);
        Assert.Equal(
            [
                (Address, NetworkDestination.Document),
                ("https://cdn.test/a/u.css", NetworkDestination.Style),
                ("https://cdn2.test/b/c.png", NetworkDestination.Image),
                ("https://site.test/dir/a.png", NetworkDestination.Image),
                ("https://site.test/dir/s.css", NetworkDestination.Style),
                ("https://site.test/dir/s.js", NetworkDestination.Script),
                ("https://site.test/img/b.png", NetworkDestination.Image),
                ("https://site.test/t.css", NetworkDestination.Style),
            ],
            network
                .Requests.Take(1)
                .Concat(network.Requests.Skip(1).OrderBy(request => request.Address, StringComparer.Ordinal))
                .Select(request => (request.Address, request.Destination))
        );
        Assert.All(
            network.Requests.Skip(1),
            request =>
                Assert.Equal(
                    (NamerOf(request.Address), WebOrigin.Of(Address), false),
                    (request.Referrer, request.Initiator!.Origin, request.Initiator.IsLocalNetwork)
                )
        );
        Assert.All(
            page.View.Frame!.Items.OfType<ImageItem>(),
            image => Assert.Equal(WebImageState.Shown, page.View.Images!.StateOf(image))
        );
        Assert.Empty(page.Issues);

        // The style sheet that names a file, else the page.
        static string NamerOf(string file) =>
            file switch
            {
                "https://site.test/t.css" or "https://cdn.test/a/u.css" => "https://site.test/dir/s.css",
                "https://site.test/img/b.png" => "https://site.test/t.css",
                "https://cdn2.test/b/c.png" => "https://cdn2.test/b/u.css",
                _ => Address,
            };
    }

    [Theory]
    [InlineData("<!doctype html>", "text/css", false, "", true)]
    [InlineData("<!doctype html>", null, false, "", true)]
    [InlineData("<!doctype html>", null, true, "", false)]
    [InlineData("<!doctype html>", "text/plain", false, "", false)]
    [InlineData("", "text/plain", false, "", true)]
    [InlineData("", "text/plain", true, "", false)]
    [InlineData("", "text/plain", false, "https://cdn.test", false)]
    public void A_style_sheet_says_that_it_is_one_but_in_quirks_mode_at_home(
        string doctype,
        string? type,
        bool isStrict,
        string server,
        bool counts
    )
    {
        string address = (server.Length == 0 ? "https://site.test" : server) + "/s.css";
        FakeNetwork network = new FakeNetwork().Give(address, type, "p { color: red }", headers: Strict(isStrict));
        using NetworkPage page = network.OpenHtml($"{doctype}<link rel=stylesheet href='{address}'><p>x");

        Assert.Equal(counts ? "rgb(255, 0, 0)" : "rgb(0, 0, 0)", WebInteraction.Computed(page.View, "p", "color"));
        Assert.Equal(counts ? 0 : 1, page.Issues.Count());
    }

    [Theory]
    [InlineData("text/javascript", true, true)]
    [InlineData("text/plain", false, true)]
    [InlineData("text/html", false, true)]
    [InlineData(null, false, true)]
    [InlineData("text/plain", true, false)]
    [InlineData(null, true, false)]
    [InlineData("image/png", false, false)]
    [InlineData("text/csv", false, false)]
    public void A_script_runs_unless_its_server_says_that_it_is_none(string? type, bool isStrict, bool runs)
    {
        FakeNetwork network = new FakeNetwork().Give("https://site.test/s.js", type, "console.log(1)", headers: Strict(isStrict));
        using NetworkPage page = network.OpenHtml(
            "<script src='/s.js'></script><script>let s = document.createElement('script'); s.src = '/s.js';"
                + "s.onload = s.onerror = e => console.log(e.type); document.head.append(s)</script>"
        );
        page.Settle();

        Assert.Equal(runs ? ["1", "1", "load"] : ["error"], page.Log);
        Assert.Equal(runs ? 0 : 1, page.Issues.Count(issue => issue.Kind == PageIssueKind.Network));
    }

    [Theory]
    [InlineData("/s.js", "", "sha256-qwQmtFAWfhoZmFFtfI5A/ayUGESTJnPhDUYpggSf/dQ=", "ran,load")]
    [InlineData("/s.js", "", "sha256-AAAA", "error")]
    [InlineData("/s.js", "", "md5-AAAA", "ran,load")]
    [InlineData("https://cdn.test/s.js", "", "sha256-qwQmtFAWfhoZmFFtfI5A/ayUGESTJnPhDUYpggSf/dQ=", "error")]
    [InlineData("https://cdn.test/s.js", "", "", "ran,load")]
    [InlineData("https://cdn.test/s.js", "crossorigin", "sha256-qwQmtFAWfhoZmFFtfI5A/ayUGESTJnPhDUYpggSf/dQ=", "ran,load")]
    [InlineData(
        "https://cdn.test/s.js",
        "crossorigin",
        "sha512-AAAA sha256-qwQmtFAWfhoZmFFtfI5A/ayUGESTJnPhDUYpggSf/dQ=",
        "error"
    )]
    public void A_script_runs_when_it_is_the_file_that_its_element_expects(
        string address,
        string attributes,
        string integrity,
        string log
    )
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/s.js", "text/javascript", "console.log('ran')")
            .Give("https://cdn.test/s.js", "text/javascript", "console.log('ran')");
        const string Tell = "onload='console.log(\"load\")' onerror='console.log(\"error\")'";
        using NetworkPage page = network.OpenHtml(
            $"<script src='{address}' {attributes} integrity='{integrity}' {Tell}></script><script></script>"
        );
        page.Settle();
        Assert.Equal(log, string.Join(',', page.Log));

        page.Run(
            $"s = document.createElement('script'); s.src = '{address}'; s.integrity = '{integrity}';"
                + $"{(attributes.Length > 0 ? "s.crossOrigin = 'anonymous';" : "")}"
                + "s.onload = s.onerror = e => console.log(e.type); document.head.append(s)"
        );
        page.Settle();
        Assert.Equal($"{log},{log}", string.Join(',', page.Log));
        Assert.Equal(log == "error", page.Issues.Any());
    }

    [Theory]
    [InlineData("href='/s.css' integrity='sha256-ngewhhP73WDIbgwseeu52VAAJgKdGUsu1IUQQsAm8m4='", true)]
    [InlineData("href='/s.css' integrity='sha256-AAAA'", false)]
    [InlineData("href='https://cdn.test/s.css'", true)]
    [InlineData("href='https://cdn.test/s.css' integrity='sha256-ngewhhP73WDIbgwseeu52VAAJgKdGUsu1IUQQsAm8m4='", false)]
    [InlineData(
        "href='https://cdn.test/s.css' integrity='sha256-ngewhhP73WDIbgwseeu52VAAJgKdGUsu1IUQQsAm8m4=' crossorigin",
        true
    )]
    public void A_style_sheet_counts_when_it_is_the_file_that_its_link_expects(string attributes, bool counts)
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/s.css", "text/css", "p { color: red }")
            .Give("https://cdn.test/s.css", "text/css", "p { color: red }");
        using NetworkPage page = network.OpenHtml($"<!doctype html><link rel=stylesheet {attributes}><p>x");

        Assert.Equal(counts ? "rgb(255, 0, 0)" : "rgb(0, 0, 0)", WebInteraction.Computed(page.View, "p", "color"));
        Assert.Equal(!counts, page.Issues.Any());
    }

    [Fact]
    public void An_element_with_crossorigin_asks_for_the_leave_of_its_file_s_server()
    {
        FakeNetwork network = new FakeNetwork();
        foreach (string name in new[] { "a", "b", "c" })
            network
                .Give($"https://cdn.test/{name}.js", "text/javascript", "")
                .Give($"https://cdn.test/{name}.css", "text/css", "")
                .Give($"https://cdn.test/{name}.png", "image/png", WebImageStoreTests.Png(8, 4));
        string[] kinds = ["", "crossorigin", "crossorigin=use-credentials"];
        using NetworkPage page = network.OpenHtml(
            string.Concat(
                kinds.Zip(
                    "abc",
                    (kind, name) =>
                        $"<link rel=stylesheet href='https://cdn.test/{name}.css' {kind}><img src='https://cdn.test/{name}.png' {kind}>"
                        + $"<script src='https://cdn.test/{name}.js' {kind}></script>"
                )
            ) + "<img id=again src='https://cdn.test/a.png' crossorigin>"
        );
        page.Settle();

        Assert.All(
            network.Requests.Skip(1),
            request =>
                Assert.Contains(
                    (request.Address[17], request.Mode, request.Credentials),
                    new[]
                    {
                        ('a', NetworkMode.NoCors, NetworkCredentials.Include),
                        ('b', NetworkMode.Cors, NetworkCredentials.SameOrigin),
                        ('c', NetworkMode.Cors, NetworkCredentials.Include),
                    }.Concat(
                        request.Address.EndsWith("a.png", StringComparison.Ordinal)
                            ? [('a', NetworkMode.Cors, NetworkCredentials.SameOrigin)]
                            : []
                    )
                )
        );
        Assert.Equal(2, network.Asked.Count(address => address == "https://cdn.test/a.png"));
        Assert.Equal(8f, WebInteraction.Box(page.View, "#again").Width);
    }

    [Fact]
    public void A_page_learns_of_an_error_in_another_server_s_script_that_lets_it_read_it()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://cdn.test/a.js", "text/javascript", "throw new Error('a')")
            .Give("https://cdn.test/b.js", "text/javascript", "throw new Error('b')")
            .Give("https://site.test/c.js", "text/javascript", "let = = 1");
        using NetworkPage page = network.OpenHtml(
            "<script>onerror = (message, file, line, column, error) => { console.log(message, file, error?.name) }</script>"
                + "<script src='https://cdn.test/a.js'></script><script src='https://cdn.test/b.js' crossorigin></script><script src='/c.js'></script>"
        );
        page.Settle();

        Assert.Equal("Script error.  undefined", page.Log[0]);
        Assert.Equal("Uncaught Error: b https://cdn.test/b.js Error", page.Log[1]);
        Assert.StartsWith("Uncaught SyntaxError: ", page.Log[2]);
        Assert.EndsWith(" https://site.test/c.js SyntaxError", page.Log[2]);
    }

    [Fact]
    public void A_picture_of_an_error_page_is_shown_and_a_sheet_and_a_script_of_one_are_not()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/a.png", "image/png", WebImageStoreTests.Png(8, 4), 404)
            .Give("https://site.test/s.css", "text/css", "img { width: 50px }", 404)
            .Give("https://site.test/s.js", "text/javascript", "console.log(1)", 500);
        using NetworkPage page = network.OpenHtml(
            "<link rel=stylesheet href='/s.css'><img id=a src='/a.png'><img src='/none.png'><script src='/s.js'></script>"
        );

        Assert.Equal(8f, WebInteraction.Box(page.View, "#a").Width);
        Assert.Empty(page.Log);
        Assert.Equal(
            [
                (PageIssueKind.Network, "Stylesheet https://site.test/s.css not loaded: The server answered 404."),
                (PageIssueKind.Network, "Image https://site.test/none.png not loaded: The server answered 404."),
                (PageIssueKind.Network, "Script https://site.test/s.js not loaded: The server answered 500."),
            ],
            page.Issues
        );
    }

    [Fact]
    public void The_report_tells_why_a_file_failed_and_what_the_user_could_allow()
    {
        FakeNetwork network = new FakeNetwork()
            .Fail("http://site.test/a.png", NetworkFailure.RefusedInsecure, "A page read over https takes no part over http.")
            .Fail("http://192.168.1.1/b.png", NetworkFailure.RefusedLocalNetwork, "The page may not ask the local network.")
            .Fail("https://gone.test/s.js", NetworkFailure.HostNotFound, "The server gone.test was not found.");
        using NetworkPage page = network.OpenHtml(
            "<img src='http://site.test/a.png'>\n<img src='http://192.168.1.1/b.png'>\n<img src='file:///etc/c.png'>\n"
                + "<script src='//gone.test/s.js'></script>\n<img src='ftp://site.test/d.png'><script>\nnone()</script>"
        );

        Assert.Equal(
            [
                (
                    PageIssueKind.Network,
                    "Image http://site.test/a.png not loaded: A page read over https takes no part over http.",
                    "page.html:1:1"
                ),
                (
                    PageIssueKind.LocalNetwork,
                    "Image http://192.168.1.1/b.png not loaded: The page may not ask the local network.",
                    "page.html:2:1"
                ),
                (
                    PageIssueKind.File,
                    "Image file:///etc/c.png not loaded: A page of a web server reads no file of this computer.",
                    "page.html:3:1"
                ),
                (
                    PageIssueKind.Network,
                    "Script https://gone.test/s.js not loaded: The server gone.test was not found.",
                    "page.html:4:1"
                ),
                (
                    PageIssueKind.File,
                    "Image ftp://site.test/d.png not loaded: The ftp: scheme is not supported.",
                    "page.html:5:1"
                ),
                (PageIssueKind.Script, "ReferenceError: none is not defined", "page.html:6:1"),
            ],
            page.View.Report.Items.Select(item => (item.Kind, item.Message, item.Location))
        );
    }

    [Theory]
    [InlineData("s.css", "s.css:1:")]
    [InlineData("a/s.css?v=2", "a/s.css:1:")]
    [InlineData("/s.css", "https://site.test/s.css:1:")]
    [InlineData("//cdn.test/s.css?v=2", "https://cdn.test/s.css:1:")]
    public void A_sheet_is_named_by_its_address_or_from_the_pages_folder(string href, string place)
    {
        string address = new Uri(new Uri(Address), href).ToString();
        using NetworkPage page = new FakeNetwork()
            .Give(address, "text/css", "p { colour: red }")
            .OpenHtml($"<link rel=stylesheet href='{href}'><p>x");

        Assert.StartsWith(place, Assert.Single(page.View.Report.Items).Location!);
    }

    [Fact]
    public void A_web_page_never_asks_the_loader_but_for_data()
    {
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        FakeNetwork network = new FakeNetwork().Html(
            Address,
            "<base href='file:///srv/'><link rel=stylesheet href='file:///srv/s.css'><link rel=stylesheet href='C:/s.css'>"
                + "<img src='\\\\server\\share\\a.png'><img src='/etc/passwd'><style>p { background: url(file:///x.png) }</style>"
                + "<img src='data:image/png;base64,AAAA'><p>x<script src='file:///srv/s.js'></script>"
        );
        using NetworkPage page = network.Page(loader);

        page.Load(new WebNavigation { Address = Address });
        page.Host.RunUntilIdle();

        Assert.Equal(["data:image/png;base64,AAAA"], loader.Calls.Select(call => call.Location));
    }

    [Fact]
    public void Style_sheets_and_scripts_go_before_images_and_all_end_with_the_page()
    {
        var network = new FakeNetwork();
        var markup = new StringBuilder("<!doctype html>");
        for (int i = 0; i < 40; i++)
        {
            network.Hold($"https://site.test/{i}.png").Hold($"https://site.test/{i}.css");
            markup.Append(CultureInfo.InvariantCulture, $"<img src='/{i}.png'><link rel=stylesheet href='/{i}.css'>");
        }
        using NetworkPage page = network.Html(Address, markup.ToString()).Page();
        _ = page.View.LoadAsync(new WebNavigation { Address = Address });
        page.Host.RunUntilIdle();

        Assert.Equal(1 + PageFiles.MaxRequests, network.Requests.Count);
        network.LetGo("https://site.test/0.png");
        network.LetGo("https://site.test/1.png");
        page.Host.RunUntilIdle();
        Assert.True(network.Asked.Last().EndsWith(".css", StringComparison.Ordinal));
        page.View.Unload();
        Assert.All(network.Tokens, token => Assert.True(token.IsCancellationRequested));
    }

    [Fact]
    public void Scripts_that_a_script_puts_in_run_as_they_come_unless_they_must_not()
    {
        FakeNetwork network = new FakeNetwork().Hold("https://site.test/1.js");
        for (int i = 1; i <= 4; i++)
            network.Give($"https://site.test/{i}.js", "text/javascript", $"console.log({i})");
        using NetworkPage page = network.OpenHtml(
            "<script>for (let i = 1; i <= 4; i++) { let s = document.createElement('script'); s.src = `/${i}.js`;"
                + "s.async = i == 2 || i == 3; document.head.append(s) }</script>"
        );
        page.Settle();
        Assert.Equal(["2", "3"], page.Log);
        Assert.Equal("interactive", page.Eval("document.readyState"));

        network.LetGo("https://site.test/1.js");
        page.Settle();

        Assert.Equal(["2", "3", "1", "4"], page.Log);
        Assert.Equal("complete", page.Eval("document.readyState"));
    }

    [Fact]
    public void A_file_that_failed_is_asked_for_again_once_the_page_has_loaded()
    {
        FakeNetwork network = new FakeNetwork().Fail("https://site.test/s.js", NetworkFailure.TimedOut, "It took too long.");
        using NetworkPage page = network.OpenHtml("<script src='/s.js'></script><script>0</script>");
        page.Settle();
        network.Give("https://site.test/s.js", "text/javascript", "console.log(1)");

        page.Run("let s = document.createElement('script'); s.src = '/s.js'; document.head.append(s)");
        page.Settle();

        Assert.Equal(["1"], page.Log);
    }

    [Fact]
    public void Whatever_a_hosts_loader_throws_is_the_reason_a_file_is_missing()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<img src=a.png><link rel=stylesheet href=s.css>");
        (WebPage page, _) = WebPages.Load(new ManualWebHost(), path, new BrokenLoader());

        using (page)
            Assert.Equal(2, page.Report.Items.Count(item => item.Message.EndsWith("It broke.", StringComparison.Ordinal)));
    }

    private sealed class BrokenLoader : IResourceLoader
    {
        public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken = default) =>
            location.EndsWith(".html", StringComparison.Ordinal)
                ? LocalResourceLoader.Instance.Load(location, maxBytes, cancellationToken)
                : throw new InvalidOperationException("It broke.");
    }

    private static (string, string)[] Strict(bool isStrict) => isStrict ? [("x-content-type-options", "NoSniff")] : [];

    [Fact]
    public void The_errors_of_another_origins_script_are_not_told_to_the_page()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://b.test/x.js", "text/javascript", "throw new Error('secret')")
            .Give("https://site.test/y.js", "text/javascript", "throw new Error('own')");
        using NetworkPage page = network.OpenHtml(
            "<script>const log = []; onerror = (...all) => { log.push(all.join('|')); }</script>"
                + "<script src=https://b.test/x.js></script><script src=/y.js></script>"
        );
        Assert.StartsWith("Script error.||0|0|,Uncaught Error: own|", page.Eval("log.join()"), StringComparison.Ordinal);
        Assert.Contains(page.Issues, issue => issue.Message == "Error: secret");
    }

    [Fact]
    public void Another_origins_unhandled_rejection_is_not_told_to_the_page()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://b.test/x.js", "text/javascript", "Promise.reject(new Error('secret'))")
            .Give("https://b.test/y.js", "text/javascript", "let secretWord secretWord");
        using NetworkPage page = network.OpenHtml(
            "<script>const log = []; onerror = (...all) => { log.push(all.join('|')); };"
                + "onunhandledrejection = e => log.push(String(e.reason));"
                + "addEventListener('unhandledrejection', e => log.push(String(e.reason)));"
                + "addEventListener('error', e => log.push(e.message + '|' + e.filename + '|' + e.lineno + '|' + e.error));</script>"
                + "<script src=https://b.test/x.js></script><script src=https://b.test/y.js></script>"
        );
        page.Settle();

        Assert.Equal("Script error.||0|0|,Script error.||0|null", page.Eval("log.join()"));
        Assert.Contains(page.Issues, issue => issue.Message.Contains("secret", StringComparison.Ordinal));
        Assert.Contains(page.Issues, issue => issue.Message.StartsWith("SyntaxError", StringComparison.Ordinal));
    }

    [Fact]
    public void Lazy_images_wait_until_they_are_near_the_viewport()
    {
        FakeNetwork network = new FakeNetwork();
        using NetworkPage page = network.OpenHtml(
            "<img loading=lazy src=/near.png><div style='height:9000px'></div>"
                + "<img id=far loading=lazy src=/far.png><img id=eager loading=lazy src=/eager.png><script>0</script>"
        );
        page.Settle();
        Assert.Equal(["https://site.test/near.png"], network.Asked.Skip(1));
        page.Run("eager.loading = 'eager'");
        page.Settle();
        Assert.Equal("https://site.test/eager.png", network.Asked.Last());
        page.Run("scrollTo(0, 8000)");
        page.Settle();
        Assert.Equal("https://site.test/far.png", network.Asked.Last());
        Assert.Equal(4, network.Requests.Count);
    }

    private const string AddsScript =
        "const add = src => { const s = document.createElement('script'); s.src = src; document.head.append(s); };";

    [Fact]
    public void A_script_that_its_own_site_sends_to_another_is_not_told_either()
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/r.js",
            _ => FakeNetwork.Answer("https://other.test/secret.js", "text/javascript", "secretWord"u8.ToArray())
        );
        using NetworkPage page = network.OpenHtml(
            "<script>const log = []; onerror = (...all) => { log.push(all.join('|')); };"
                + AddsScript
                + "</script><script src=/r.js></script>"
        );
        page.Run("add('/r.js')");
        page.Settle();

        Assert.Equal("Script error.||0|0|,Script error.||0|0|", page.Eval("log.join()"));
    }

    [Fact]
    public void A_script_named_again_is_asked_for_again_once_the_page_has_loaded()
    {
        int calls = 0;
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/poll.js",
            asked => FakeNetwork.Answer(asked, "text/javascript", Encoding.UTF8.GetBytes($"console.log('v{++calls}')"))
        );
        using NetworkPage page = network.OpenHtml($"<script src=/poll.js></script><script>{AddsScript}</script>");
        page.Run("add('/poll.js')");
        page.Settle();
        page.Run("add('/poll.js')");
        page.Settle();

        Assert.Equal(["v1", "v2", "v3"], page.Log);
    }

    [Fact]
    public void Files_named_after_the_page_has_moved_are_those_of_the_new_place()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/dir/a.css", "text/css", "p { color: red }")
            .Give("https://site.test/other/a.css", "text/css", "p { background-color: lime }")
            .Give("https://site.test/dir/x.png", "image/png", WebImageStoreTests.Png(8, 4))
            .Give("https://site.test/other/x.png", "image/png", WebImageStoreTests.Png(6, 2))
            .Give("https://cdn.test/x.png", "image/png", WebImageStoreTests.Png(5, 5));
        using NetworkPage page = network.OpenHtml(
            "<!doctype html><link rel=stylesheet href=a.css><p>x</p><img id=one src=x.png><script>0</script>"
        );
        page.Settle();
        int before = network.Requests.Count;

        page.Run(
            """
            history.pushState(0, '', '/other/place');
            document.body.append(one);
            const two = new Image(); two.src = 'x.png'; document.body.append(two);
            const link = document.createElement('link'); link.rel = 'stylesheet'; link.href = 'a.css'; document.head.append(link);
            """
        );
        page.Settle();
        page.View.Update();

        Assert.Equal(
            ["https://site.test/other/a.css", "https://site.test/other/x.png"],
            network.Asked.Skip(before).Order(StringComparer.Ordinal)
        );
        Assert.Equal("8 6", page.Eval("one.naturalWidth + ' ' + two.naturalWidth"));
        Assert.Equal(
            "https://site.test/dir/x.png https://site.test/other/x.png",
            page.Eval("one.currentSrc + ' ' + two.currentSrc")
        );
        Assert.Equal(
            ("rgb(255, 0, 0)", "rgb(0, 255, 0)"),
            (WebInteraction.Computed(page.View, "p", "color"), WebInteraction.Computed(page.View, "p", "background-color"))
        );

        page.Run(
            "const base = document.createElement('base'); base.href = '//cdn.test/'; document.head.prepend(base); one.src = 'x.png'"
        );
        page.Settle();
        Assert.Equal("5 6", page.Eval("one.naturalWidth + ' ' + two.naturalWidth"));
    }

    [Fact]
    public void Images_past_a_quarter_of_the_budget_are_asked_for_once()
    {
        // Pixels that no filter makes smaller.
        byte[] noise = new byte[60_000];
        new Random(7).NextBytes(noise);
        byte[] png = WebImageStoreTests.Png(40, 40);
        var network = new FakeNetwork();
        for (int i = 0; i < 4; i++)
            network.Give($"https://site.test/{i}.png", "image/png", [.. png, .. noise]);
        network.Html(Address, "<img src=/0.png><img src=/1.png><img src=/2.png><img src=/3.png>");
        using NetworkPage page = network.Page(limits: new WebLimits { ImageMemoryBudget = 400_000 });
        page.Load(new WebNavigation { Address = Address });
        for (int i = 0; i < 5; i++)
        {
            page.Settle();
            page.View.Update();
        }

        Assert.Equal(5, network.Requests.Count);
        Assert.All(
            page.View.Frame!.Items.OfType<ImageItem>(),
            item => Assert.Equal(WebImageState.Shown, page.View.Images!.StateOf(item))
        );
    }

    [Fact]
    public void The_parts_of_a_style_sheet_are_asked_for_in_its_name()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://cdn.test/x/a.css", "text/css", "@import 'b.css'; p { background: url(u.png) }")
            .Give(
                "https://cdn.test/x/b.css",
                "text/css",
                "b { background: url(v.png) }",
                headers: ("Referrer-Policy", "no-referrer")
            );
        using NetworkPage page = network.OpenHtml(
            "<!doctype html><meta name=referrer content=no-referrer><link rel=stylesheet href=https://cdn.test/x/a.css>"
                + "<link rel=stylesheet href=own.css referrerpolicy=origin><style>i { background: url(w.png) }</style>"
                + "<p>x</p><b>y</b><i>z</i>"
        );
        page.Settle();
        page.View.Update();

        Dictionary<string, string?> referrers = network.Requests.ToDictionary(asked => asked.Address, asked => asked.Referrer);
        Assert.Equal("https://cdn.test/x/a.css", referrers["https://cdn.test/x/b.css"]);
        Assert.Equal("https://cdn.test/x/a.css", referrers["https://cdn.test/x/u.png"]);
        Assert.Null(referrers["https://cdn.test/x/v.png"]);
        Assert.Null(referrers["https://cdn.test/x/a.css"]);
        Assert.Null(referrers["https://site.test/dir/w.png"]);
        Assert.Equal("https://site.test/", referrers["https://site.test/dir/own.css"]);
    }

    [Fact]
    public void Another_size_of_the_window_chooses_the_file_again_and_shows_the_old_one_until_then()
    {
        const string Large = "https://site.test/large.png";
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/small.png", "image/png", WebImageStoreTests.Png(80, 40))
            .Give(Large, "image/png", WebImageStoreTests.Png(160, 80))
            .Hold(Large);
        using NetworkPage page = network.OpenHtml(
            "<img id=i srcset='/small.png 800w, /large.png 1600w'><img src=/small.png><script>const log = []; i.onload = () => log.push(i.currentSrc)</script>"
        );
        page.Settle();
        page.View.SetViewport(1600, 600);
        page.Settle();
        page.View.Update();
        Assert.Equal((80, 40), (WebInteraction.Box(page.View, "#i").Width, WebInteraction.Box(page.View, "#i").Height));
        Assert.Equal("https://site.test/small.png", page.Eval("i.currentSrc"));

        network.LetGo(Large);
        page.Settle();
        page.View.Update();
        Assert.Equal((160, 80), (WebInteraction.Box(page.View, "#i").Width, WebInteraction.Box(page.View, "#i").Height));
        Assert.Equal((Large, Large), (page.Eval("i.currentSrc"), page.Eval("log.at(-1)")));

        page.View.SetViewport(800, 600);
        page.Settle();
        Assert.Equal("https://site.test/small.png", page.Eval("i.currentSrc"));
        Assert.Equal(3, network.Requests.Count);
    }

    [Theory]
    [InlineData("a.png 1e-40x")]
    [InlineData("a.png 1e-300w")]
    [InlineData("a.png 0x")]
    [InlineData("a.png 1e300x")]
    public void A_density_out_of_all_proportion_leaves_numbers(string set)
    {
        FakeNetwork network = new FakeNetwork().Give("https://site.test/dir/a.png", "image/png", WebImageStoreTests.Png(8, 4));
        using NetworkPage page = network.OpenHtml($"<img id=i srcset='{set}'><p>x</p><script>0</script>");
        page.Settle();
        page.View.Update();

        Assert.True(
            float.IsFinite(WebInteraction.Box(page.View, "img").Width) && float.IsFinite(WebInteraction.Box(page.View, "p").Y)
        );
        Assert.Equal("true", page.Eval("isFinite(i.naturalWidth)"));
    }
}
