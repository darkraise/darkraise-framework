using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Images;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Fonts;

/// <summary>Which font files a page asks for, when, and what its text does until they are there.</summary>
[Trait("Category", "Webview")]
public sealed class PageFontLoadingTests
{
    private const string Site = "https://site.test/dir/";

    private static readonly byte[] Narrow = TestFont.Of("abc ", 300).Bytes();
    private static readonly byte[] Wide = TestFont.Of("abc ", 900).Bytes();

    private static string Page(string rules, string body) =>
        $"<!doctype html><style>{rules} body{{font:100px/1 X;margin:0}}</style>{body}<script></script>";

    private static string Face(string source, string more = "", string family = "X") =>
        $"@font-face{{font-family:{family};src:{source};{more}}}";

    private static IEnumerable<string> FontsOf(FakeNetwork network) =>
        network.Requests.Where(request => request.Destination == NetworkDestination.Font).Select(request => request.Address);

    private static double WidthOf(NetworkPage page, string id = "s") =>
        double.Parse(page.Eval($"{id}.getBoundingClientRect().width"), System.Globalization.CultureInfo.InvariantCulture);

    private static List<TextRunItem> Painted(DisplayList? frame) => [.. frame!.Items.OfType<TextRunItem>()];

    [Fact]
    public void Only_the_faces_that_text_needs_are_asked_for()
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Narrow).Give(Site + "hidden", "font/ttf", Narrow);
        using NetworkPage page = network.OpenHtml(
            Page(
                Face("url(a)")
                    + Face("url(other-letters)", "unicode-range:U+7A")
                    + Face("url(bold)", "font-weight:700")
                    + Face("url(none)", family: "None")
                    + Face("url(empty)", family: "Empty")
                    + Face("url(hidden)", family: "Hidden")
                    + Face("url(next)", family: "Next"),
                "<span id=s style='font-family:X,Next'>a</span><p style='display:none;font-family:None'>a</p>"
                    + "<p style='font-family:Empty'></p><p style='visibility:hidden;font-family:Hidden'>a</p>"
            )
        );
        page.Settle();
        Assert.Equal([Site + "a", Site + "hidden"], FontsOf(network));
        Assert.Equal(30, WidthOf(page));
    }

    // An inline box is as high as its own font, so the font is asked for though another one sets all of its text.
    [Theory]
    [InlineData("<i><b>x</b></i>", "", true)]
    [InlineData("<i></i>", "", true)]
    [InlineData("<i style='line-height:1;visibility:hidden'><b>x</b></i>", "", true)]
    [InlineData("<i><b>x</b></i>", "unicode-range:U+20", true)]
    [InlineData("<i><b>x</b></i>", "unicode-range:U+61", false)]
    [InlineData("<i style='display:none'>a</i>", "", false)]
    [InlineData("<i style='display:block'></i>", "", false)]
    [InlineData("<i style='display:flex'><b>x</b></i>", "", false)]
    public void A_box_asks_for_the_font_of_its_lines(string body, string more, bool isAsked)
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Narrow);
        using NetworkPage page = network.OpenHtml(
            $"<!doctype html><style>{Face("url(a)", more)} i{{font-family:X}} b{{font-family:Y}}</style><p>{body}</p><script></script>"
        );
        page.Settle();
        Assert.Equal(isAsked ? [Site + "a"] : [], FontsOf(network));
    }

    [Fact]
    public void The_fragment_of_an_address_is_none_of_the_fonts_bytes()
    {
        string source = $"url('data:font/ttf;base64,{Convert.ToBase64String(Narrow)}#iefix')";
        using NetworkPage page = new FakeNetwork().OpenHtml(Page(Face(source), "<span id=s>a</span>"));
        page.Settle();
        Assert.Equal(30, WidthOf(page));
    }

    [Fact]
    public void A_font_is_asked_for_with_its_servers_leave()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://fonts.test/a", "font/ttf", Narrow, headers: ("Access-Control-Allow-Origin", "*"))
            .Html(Site + "page.html", Page(Face("url(https://fonts.test/a)"), "<span id=s>a</span>"));
        using NetworkPage page = network.Open(Site + "page.html");
        page.Settle();
        NetworkRequest asked = Assert.Single(network.Requests.Where(r => r.Destination == NetworkDestination.Font));
        Assert.Equal((NetworkMode.Cors, NetworkCredentials.SameOrigin), (asked.Mode, asked.Credentials));
        Assert.Equal(Site + "page.html", asked.Referrer);
    }

    [Fact]
    public void A_file_that_fails_gives_way_to_the_next_source_and_is_reported()
    {
        FakeNetwork network = new FakeNetwork()
            .Give(Site + "text", "font/ttf", "no font at all")
            .Give(Site + "b", "font/ttf", Wide);
        using NetworkPage page = network.OpenHtml(Page(Face("url(gone),url(text),url(b)"), "<span id=s>a</span><i>a</i>"));
        page.Settle();
        Assert.Equal([Site + "gone", Site + "text", Site + "b"], FontsOf(network));
        Assert.Equal(90, WidthOf(page));
        Assert.Equal(
            [
                (PageIssueKind.Network, $"Font {Site}gone not loaded: The server answered 404."),
                (PageIssueKind.Network, $"Font {Site}text not loaded: It is no TrueType, OpenType, WOFF or WOFF2 font."),
            ],
            page.Issues
        );
    }

    [Fact]
    public void A_font_that_cannot_be_read_gives_way_to_the_next_family()
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "b", "font/ttf", Wide);
        using NetworkPage page = network.OpenHtml(
            Page(Face("url(gone)") + Face("url(b)", family: "Y"), "<span id=s style='font-family:X,Y'>a</span>")
        );
        page.Settle();
        Assert.Equal([Site + "gone", Site + "b"], FontsOf(network));
        Assert.Equal(90, WidthOf(page));
    }

    // The steps of Chrome: whether the text is painted, and how wide it is, while the font is on its way and once it came.
    [Theory]
    [InlineData("auto", 2900, false, 3100, true, 30)]
    [InlineData("block", 2900, false, 3100, true, 30)]
    [InlineData("swap", 0, true, 3100, true, 30)]
    [InlineData("fallback", 50, false, 150, true, 30)]
    [InlineData("fallback", 50, false, 3100, true, 50)]
    [InlineData("optional", 50, false, 150, true, 50)]
    public void Text_waits_as_its_face_says(
        string display,
        int first,
        bool isShownFirst,
        int second,
        bool isShownThen,
        double widthAtLast
    )
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Narrow).Hold(Site + "a");
        network.Html(Site + "page.html", Page(Face("url(a)", $"font-display:{display}"), "<span id=s>a</span>"));
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Site + "page.html" });
        double host = WidthOf(page);
        page.Advance(0);
        page.Advance(first);
        Assert.Equal(isShownFirst, Painted(page.View.Frame).Count > 0);
        page.Advance(second - first);
        Assert.Equal(isShownThen, Painted(page.View.Frame).Count > 0);
        Assert.Equal(host, WidthOf(page));
        network.LetGo(Site + "a");
        page.Settle();
        Assert.Equal(widthAtLast == 50 ? host : widthAtLast, WidthOf(page));
        Assert.Single(Painted(page.View.Frame));
    }

    [Fact]
    public void What_uses_a_font_that_came_is_laid_out_as_in_a_page_that_had_it()
    {
        string body =
            "<div id=w style='width:200px'><p id=a>ab cab <b>abc</b></p><p id=b style='font-family:Other'>ab abc</p>"
            + "<ul><li>ab</ul><table><tr><td id=t>abc<td>a</table><input id=i value=abc size=4><button id=u>ab</button></div>";
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Wide).Hold(Site + "a");
        string rules = Face("url(a)", "font-display:swap");
        network.Html(Site + "page.html", Page(rules, body));
        using NetworkPage late = network.Page();
        late.Load(new WebNavigation { Address = Site + "page.html" });
        late.Settle();
        string before = Boxes(late);
        network.LetGo(Site + "a");
        late.Settle();
        string after = Boxes(late);
        Assert.NotEqual(before, after);
        late.Run("document.body.style.zoom = ''; document.body.append(document.createElement('i'))");
        using NetworkPage fresh = new FakeNetwork().OpenHtml(
            Page(Face($"url(data:font/ttf;base64,{Convert.ToBase64String(Wide)})"), body)
        );
        fresh.Settle();
        fresh.Run("w.style.display = 'none'");
        fresh.View.Update();
        fresh.Run("w.style.display = ''");
        fresh.View.Update();
        Assert.Equal(Boxes(fresh), after);
    }

    private static string Boxes(NetworkPage page) =>
        page.Eval(
            "[...document.querySelectorAll('#w, #w *')].map(e => { const r = e.getBoundingClientRect(); return [e.tagName, r.x, r.y, r.width, r.height].join(' '); }).join('\\n')"
        );

    // An inline svg writes its text as outlines, which are kept by the handle of the font.
    [Fact]
    public void The_text_of_an_inline_svg_goes_over_to_a_font_that_comes()
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Narrow).Hold(Site + "a");
        network.Html(
            Site + "page.html",
            Page(Face("url(a)", "font-display:swap"), "<svg width=300 height=100><text y=90>aa</text></svg>")
        );
        var drawn = new InlineSvgTests.RecordingRasterizer();
        using NetworkPage page = network.Page(rasterizer: drawn);
        page.View.LoadAsync(new WebNavigation { Address = Site + "page.html" });
        page.Host.RunUntilIdle();
        page.View.Update();
        page.Host.RunUntilIdle();
        Assert.DoesNotContain("M5 90", Assert.Single(drawn.Calls).Document);

        network.LetGo(Site + "a");
        page.Settle();

        Assert.Contains("M5 90", drawn.Calls.Last().Document);
        Assert.Contains("M35 90", drawn.Calls.Last().Document);
    }

    [Fact]
    public void A_rule_that_comes_or_goes_moves_its_text()
    {
        using NetworkPage page = new FakeNetwork()
            .Give(Site + "a", "font/ttf", Narrow)
            .Give(Site + "b", "font/ttf", Wide)
            .OpenHtml(Page("", "<span id=s>a</span>"));
        page.Settle();
        double host = WidthOf(page);
        page.Run(
            $"var sheet = document.createElement('style'); sheet.textContent = '{Face("url(a)")}'; document.head.append(sheet)"
        );
        page.Settle();
        Assert.Equal(30, WidthOf(page));
        page.Run($"sheet.sheet.insertRule('{Face("url(b)")}', 1)");
        page.Settle();
        Assert.Equal(90, WidthOf(page));
        page.Run("sheet.remove()");
        page.Settle();
        Assert.Equal(host, WidthOf(page));
    }

    [Fact]
    public void A_file_is_asked_for_once_whatever_becomes_of_the_rules()
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Narrow);
        using NetworkPage page = network.OpenHtml(
            Page(
                Face("url(a)") + Face("url(a)", family: "Y"),
                "<span id=s style='font-family:X'>a</span><span style='font-family:Y'>b</span>"
            )
        );
        page.Settle();
        page.Run("document.styleSheets[0].insertRule('i{color:red}', 0); document.body.append(document.createElement('i'))");
        page.Settle();
        Assert.Equal(30, WidthOf(page));
        Assert.Equal([Site + "a"], FontsOf(network));
    }

    [Fact]
    public void A_frame_and_its_page_have_their_own_fonts()
    {
        FakeNetwork network = new FakeNetwork()
            .Give(Site + "a", "font/ttf", Narrow)
            .Give(Site + "b", "font/ttf", Wide)
            .Html(
                Site + "frame.html",
                Page(Face("url(b)", family: "Y"), "<span id=x>a</span><span id=y style='font-family:Y'>a</span>")
            );
        using NetworkPage page = network.OpenHtml(
            Page(
                Face("url(a)"),
                "<span id=s>a</span><span id=t style='font-family:Y'>a</span><iframe id=f src=frame.html></iframe>"
            )
        );
        page.Settle();
        Assert.Equal(30, WidthOf(page));
        Assert.Equal("90", page.Frame().Eval("y.getBoundingClientRect().width"));
        Assert.Equal(page.Eval("t.getBoundingClientRect().width"), page.Frame().Eval("x.getBoundingClientRect().width"));
    }

    // As in Chrome: a font face in a shadow tree's sheet is none, and its text takes those of the document.
    [Fact]
    public void A_shadow_tree_uses_the_faces_of_its_document()
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Narrow).Give(Site + "b", "font/ttf", Wide);
        using NetworkPage page = network.OpenHtml(Page(Face("url(a)"), "<div id=h></div>"));
        page.Run(
            $"var r = h.attachShadow({{ mode: 'open' }}); r.innerHTML = `<style>{Face("url(b)", family: "Y")}</style><span>a</span><b style='font:100px Y'>a</b>`"
        );
        page.Settle();
        Assert.Equal("30", page.Eval("r.querySelector('span').getBoundingClientRect().width"));
        Assert.Equal([Site + "a"], FontsOf(network));
    }

    [Theory]
    [InlineData(100, 1 << 20, "The answer is larger than 100 bytes.")]
    [InlineData(1 << 20, 100, "The page's fonts hold all the memory they may.")]
    public void A_font_past_the_limits_is_not_shown(int fileBytes, int pageBytes, string reason)
    {
        FakeNetwork network = new FakeNetwork()
            .Give(Site + "a", "font/ttf", Narrow)
            .Html(Site + "page.html", Page(Face("url(a)"), "<span id=s>a</span>"));
        using NetworkPage page = network.Page(limits: new WebLimits { MaxFontBytes = fileBytes, FontMemoryBudget = pageBytes });
        page.Load(new WebNavigation { Address = Site + "page.html" });
        page.Settle();
        (PageIssueKind Kind, string Message) issue = Assert.Single(page.Issues);
        Assert.StartsWith($"Font {Site}a not loaded: {reason}", issue.Message);
    }

    [Fact]
    public void A_font_that_the_page_has_no_memory_for_is_not_shown()
    {
        FakeNetwork network = new FakeNetwork()
            .Give(Site + "a", "font/ttf", [.. Narrow, .. new byte[50_000]])
            .Html(Site + "page.html", Page(Face("url(a)"), "<span id=s>a</span>"));
        using NetworkPage page = network.Page(limits: new WebLimits { MemoryBudget = 100_000 });
        page.Load(new WebNavigation { Address = Site + "page.html" });
        page.Settle();
        (PageIssueKind Kind, string Message) issue = Assert.Single(page.Issues);
        Assert.StartsWith($"Font {Site}a not loaded: The page holds all the memory it may.", issue.Message);
    }

    [Theory]
    [InlineData(1 << 20, 150_000)]
    [InlineData(70_000, 1 << 30)]
    public void A_font_that_no_text_uses_any_more_gives_its_room_to_the_next(int fonts, int memory)
    {
        FakeNetwork network = new FakeNetwork();
        for (int i = 0; i < 4; i++)
            network.Give($"{Site}{i}", "font/ttf", [.. TestFont.Of("abc ", 300 + i * 100).Bytes(), .. new byte[30_000]]);
        network.Html(Site + "page.html", Page(Face("url(0)"), "<span id=s>a</span>"));
        using NetworkPage page = network.Page(limits: new WebLimits { FontMemoryBudget = fonts, MemoryBudget = memory });
        page.Load(new WebNavigation { Address = Site + "page.html" });
        page.Settle();
        for (int i = 1; i < 4; i++)
        {
            page.Run($"{{ const s = document.styleSheets[0]; s.deleteRule(0); s.insertRule('{Face($"url({i})")}', 0) }}");
            page.Settle();
            Assert.Equal(30 + 10 * i, WidthOf(page));
        }
        Assert.Empty(page.Issues);
    }

    [Fact]
    public void A_page_without_a_network_asks_for_none()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(Path.Combine(folder.Path, "a.ttf"), Narrow);
        string path = folder.Write("page.html", Page(Face("url(https://fonts.test/a), url(a.ttf)"), "<span id=s>a</span>"));
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, path, loader);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            TextRunItem run = Assert.Single(Painted(page.Update()));
            Assert.Equal(30, run.Width);
            Assert.NotNull(run.PageFont);
            Assert.Equal([path, Path.Combine(folder.Path, "a.ttf")], loader.Calls.Select(call => call.Location));
            Assert.Equal(
                ["Blocked font https://fonts.test/a (network access is off)"],
                page.Report.Items.Select(item => item.Message)
            );
        }
    }

    [Fact]
    public void A_page_that_goes_ends_the_requests_of_its_fonts()
    {
        FakeNetwork network = new FakeNetwork().Hold(Site + "a");
        network.Html(Site + "page.html", Page(Face("url(a)"), "<span id=s>a</span>"));
        NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Site + "page.html" });
        page.Host.RunUntilIdle();
        Assert.Equal([Site + "a"], FontsOf(network));
        page.Dispose();
        Assert.True(network.Tokens[^1].IsCancellationRequested);
    }
}
