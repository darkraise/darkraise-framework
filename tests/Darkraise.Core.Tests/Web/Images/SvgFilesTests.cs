using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// What a use element shows of another file.
[Trait("Category", "Webview")]
public sealed class SvgFilesTests
{
    private const string Icons = """
        <?xml version="1.0"?>
        <svg xmlns="http://www.w3.org/2000/svg">
          <style>.own { stroke: rgb(0, 0, 255) }</style>
          <linearGradient id="fade"><stop stop-color="red"/></linearGradient>
          <symbol id="star" viewBox="0 0 10 10"><path d="M1 2h3v4z"/><g class="own"><path d="M5 6h1v1z"/></g></symbol>
          <symbol id="faded" viewBox="0 0 10 10"><use href="#dot" xlink:href="#dot"/></symbol>
          <path id="dot" d="M7 7h2v2z" fill="url(#fade)"/>
        </svg>
        """;

    private static string Draw(FakeNetwork network, string body, out NetworkPage page)
    {
        var rasterizer = new InlineSvgTests.RecordingRasterizer();
        page = network
            .Html("https://site.test/", "<!doctype html><style>path { fill: lime }</style><body style='color:rgb(1,2,3)'>" + body)
            .Page(rasterizer: rasterizer);
        page.Load(new WebNavigation { Address = "https://site.test/" });
        page.Settle();
        return rasterizer.Calls.LastOrDefault().Document ?? "";
    }

    private static FakeNetwork WithIcons(string address = "https://site.test/icons.svg", string type = "image/svg+xml") =>
        new FakeNetwork().Give(address, type, Icons);

    // The copy has the colours of the place it is put, and the style sheets of its own file, not of the page.
    [Fact]
    public void A_symbol_of_another_file_is_drawn_with_the_colours_around_it()
    {
        FakeNetwork network = WithIcons();

        string drawn = Draw(
            network,
            "<svg width=20 height=20 fill=currentColor><use href='icons.svg#star'></use></svg><svg width=9 height=9><use href='/icons.svg#star'/></svg>",
            out NetworkPage page
        );
        using (page)
        {
            Assert.Contains("M1 2h3v4z", drawn, StringComparison.Ordinal);
            Assert.DoesNotContain("#00ff00", drawn, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("M5 6h1v1z", drawn, StringComparison.Ordinal);
            Assert.Matches("stroke=\"(#0000ff|rgb\\(0, ?0, ?255\\))\"", drawn);
            Assert.Single(network.Asked, address => address == "https://site.test/icons.svg");
            Assert.DoesNotContain(page.View.Report.Items, item => item.Message.Contains("SVG", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_file_finds_its_own_elements_and_gradients()
    {
        string drawn = Draw(
            WithIcons(),
            "<p id=dot></p><svg width=20 height=20><use xlink:href='icons.svg#faded'></use></svg>",
            out NetworkPage page
        );
        using (page)
        {
            Assert.Contains("M7 7h2v2z", drawn, StringComparison.Ordinal);
            Assert.Contains("<linearGradient", drawn, StringComparison.Ordinal);
        }
    }

    // What a page copies it can measure, so a file of another origin is not even asked for.
    [Theory]
    [InlineData("https://other.test/icons.svg#star")]
    [InlineData("data:image/svg+xml,<svg id=star/>#star")]
    [InlineData("file:///icons.svg#star")]
    public void No_file_of_another_origin_is_read(string address)
    {
        FakeNetwork network = WithIcons("https://other.test/icons.svg");

        string drawn = Draw(network, $"<svg width=20 height=20><use href='{address}'></use></svg>", out NetworkPage page);
        using (page)
        {
            Assert.DoesNotContain("M1 2h3v4z", drawn, StringComparison.Ordinal);
            Assert.Equal(["https://site.test/"], network.Asked);
            Assert.Contains(page.View.Report.Items, item => item.Message.Contains("another origin", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("text/plain")]
    public void A_file_that_is_no_svg_is_not_shown(string type)
    {
        string drawn = Draw(
            WithIcons(type: type),
            "<svg width=20 height=20><use href='icons.svg#star'></use></svg>",
            out NetworkPage page
        );
        using (page)
        {
            Assert.DoesNotContain("M1 2h3v4z", drawn, StringComparison.Ordinal);
            Assert.Contains(page.View.Report.Items, item => item.Message.Contains("it is no SVG", StringComparison.Ordinal));
        }
    }
}
