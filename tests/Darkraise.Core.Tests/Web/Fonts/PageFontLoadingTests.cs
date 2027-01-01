using Darkraise.Layout.Painting;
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
}
