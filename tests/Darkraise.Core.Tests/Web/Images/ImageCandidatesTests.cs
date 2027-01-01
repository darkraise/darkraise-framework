using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// srcset, sizes and picture, in a window 800 pixels wide, as Chrome chooses.
[Trait("Category", "Webview")]
public sealed class ImageCandidatesTests
{
    private const string Files = "srcset='/a 100w, /b 200w, /c 400w, /d 800w'";

    // The widths that Chrome chooses by, and the boxes it gives.
    [Theory]
    [InlineData(
        "<img loading=lazy sizes='auto, 700px' @ style='width:220px;padding:0 60px;box-sizing:border-box'>",
        "a",
        220,
        150
    )]
    [InlineData("<img loading=lazy sizes=auto @>", "c", 300, 150)]
    [InlineData("<img loading=eager sizes='auto, 700px' @ style='width:100%'>", "d", 190, 150)]
    [InlineData("<img loading=lazy sizes='AUTO,700px' @ style='width:100%'>", "b", 190, 150)]
    [InlineData("<img loading=lazy sizes='700px, auto' @ style='width:100%;height:9px'>", "d", 190, 9)]
    [InlineData("<picture><source sizes=auto @><img loading=lazy style='width:100%;height:9px'></picture>", "b", 190, 9)]
    [InlineData("<picture><source @><img loading=lazy sizes=auto style='width:100%'></picture>", "b", 190, 150)]
    [InlineData("<img loading=lazy sizes=auto width=400 height=100 @ style='max-width:100%;height:auto'>", "b", 190, 47.5)]
    public void A_lazy_image_can_take_the_width_it_is_laid_out_in(string markup, string file, double width, double height)
    {
        FakeNetwork network = new FakeNetwork();
        using NetworkPage page = network.OpenHtml(
            $"<div style='width:190px'>{markup.Replace("@", Files)}</div><script>0</script>"
        );
        page.Settle();

        Assert.Equal(["https://site.test/" + file], network.Asked.Skip(1));
        Assert.Equal(
            FormattableString.Invariant($"{width} {height}"),
            page.Eval("(r => r.width + ' ' + r.height)(document.images[0].getBoundingClientRect())")
        );
    }

    [Theory]
    [InlineData("<img src=a srcset='b 2x'>", 1, "a")]
    [InlineData("<img src=a srcset='b 2x'>", 1.25, "a")]
    [InlineData("<img src=a srcset='b 2x'>", 1.5, "b")]
    [InlineData("<img src=a srcset='b 1x, c 2x, d 3x'>", 2, "c")]
    [InlineData("<img src=a srcset='b, c 2x,'>", 1, "b")]
    [InlineData("<img src=a srcset='b 400w, c 800w, d 1600w'>", 1, "c")]
    [InlineData("<img src=a srcset='b 400w, c 800w, d 1600w'>", 2, "d")]
    [InlineData("<img src=a srcset='b 400w, c 800w, d 1600w' sizes='50vw'>", 1, "b")]
    [InlineData("<img src=a srcset='b 400w, c 800w' sizes='(max-width: 600px) 800px, calc(200px + 25vw)'>", 1, "b")]
    [InlineData("<img src=a srcset='b 400w, c 800w' sizes='(min-width: 600px) 800px, 100px'>", 1, "c")]
    [InlineData("<img src=a srcset='b 2q, c 1w 2x, d -1x'>", 2, "a")]
    [InlineData("<img src=a srcset=''>", 2, "a")]
    [InlineData(
        "<picture><source srcset=b media='(max-width: 600px)'><source srcset=c type=image/avif2><source srcset=d type=image/webp><img src=a></picture>",
        1,
        "d"
    )]
    [InlineData("<picture><source srcset=b media='(max-width: 600px)'><img src=a></picture>", 1, "a")]
    [InlineData("<picture><source srcset='b 1x, c 2x'><img></picture>", 2, "c")]
    public void The_file_for_the_screen_is_asked_for(string markup, double pixelRatio, string file)
    {
        FakeNetwork network = new FakeNetwork().Html("https://site.test/", "<!doctype html>" + markup);
        using NetworkPage page = network.Page(pixelRatio: pixelRatio);

        page.Load(new WebNavigation { Address = "https://site.test/" });

        Assert.Equal(["https://site.test/", "https://site.test/" + file], network.Asked);
    }

    [Fact]
    public void A_dense_file_is_shown_at_its_size_in_css_pixels_and_changes_with_its_attributes()
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/a.png", "image/png", WebImageStoreTests.Png(80, 40))
            .Give("https://site.test/b.png", "image/png", WebImageStoreTests.Png(30, 30))
            .Html("https://site.test/", "<!doctype html><picture><img srcset='a.png 2x'></picture><script>0</script>");
        using NetworkPage page = network.Page(pixelRatio: 2);
        page.Load(new WebNavigation { Address = "https://site.test/" });
        page.Settle();

        Assert.Equal((40f, 20f), (WebInteraction.Box(page.View, "img").Width, WebInteraction.Box(page.View, "img").Height));
        Assert.Equal("https://site.test/a.png", page.Eval("document.querySelector('img').currentSrc"));
        ImageItem drawn = Assert.Single(page.View.Frame!.Items.OfType<ImageItem>());
        Assert.Equal(80, page.View.Images!.FrameOf(drawn)!.Width);

        page.Run("document.querySelector('img').srcset = 'b.png 3x'");
        page.Settle();
        Assert.Equal(10f, WebInteraction.Box(page.View, "img").Width);
    }

    // HTML §4.8.2: the sides of the source that is chosen count in place of the image's, both or none.
    [Theory]
    [InlineData("<source srcset=a.png width=30 height=20>", 30, 20)]
    [InlineData("<source srcset=a.png width=30>", 30, 15)]
    [InlineData("<source srcset=a.png>", 99, 98)]
    [InlineData("<source srcset=a.png media='(max-width:1px)' width=30 height=20>", 99, 98)]
    public void An_image_has_the_sides_of_the_source_it_shows(string source, float width, float height)
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/a.png", "image/png", WebImageStoreTests.Png(80, 40))
            .Html("https://site.test/", $"<!doctype html><picture>{source}<img src=a.png width=99 height=98></picture>");
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = "https://site.test/" });
        page.Settle();

        Assert.Equal((width, height), (WebInteraction.Box(page.View, "img").Width, WebInteraction.Box(page.View, "img").Height));
    }

    [Fact]
    public void An_image_a_script_makes_chooses_when_its_attributes_are_set()
    {
        FakeNetwork network = new FakeNetwork().Give("https://site.test/dir/b.png", "image/png", WebImageStoreTests.Png(30, 30));
        using NetworkPage page = network.OpenHtml(
            "<script>let i = new Image(); console.log(i.currentSrc + i.complete); i.onload = () => console.log(i.currentSrc);"
                + "i.src = 'a.png'; i.srcset = 'b.png'</script>"
        );
        page.Settle();

        Assert.Equal(["true", "https://site.test/dir/b.png"], page.Log);
    }

    [Fact]
    public void A_page_without_a_network_shows_the_src()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<img src='a.png' srcset='https://site.test/b.png 1x'>");
        var loader = new SpyLoader(LocalResourceLoader.Instance);

        (WebPage page, _) = WebPages.Load(new ManualWebHost(), path, loader);
        using (page)
            Assert.EndsWith("a.png", loader.Calls.Last().Location);
    }
}
