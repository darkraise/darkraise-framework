using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// Pictures that no img element shows.
[Trait("Category", "Webview")]
public sealed class ObjectImageTests
{
    private static NetworkPage Open(FakeNetwork network, string body)
    {
        NetworkPage page = network
            .Give("https://site.test/a.png", "image/png", WebImageStoreTests.Png(40, 20))
            .Html("https://site.test/", "<!doctype html><body style='margin:0'>" + body)
            .Page();
        page.Load(new WebNavigation { Address = "https://site.test/" });
        page.Settle();
        return page;
    }

    [Theory]
    [InlineData("<object data=a.png></object>", 40, 20)]
    [InlineData("<object data=a.png width=20 height=30>x</object>", 20, 30)]
    [InlineData("<object data=a.png type=image/png style='border:2px solid'></object>", 44, 24)]
    public void An_object_shows_a_picture(string markup, float width, float height)
    {
        using NetworkPage page = Open(new FakeNetwork(), markup);

        Assert.Equal(
            (width, height),
            (WebInteraction.Box(page.View, "object").Width, WebInteraction.Box(page.View, "object").Height)
        );
        Assert.Equal("a.png", Assert.Single(page.View.Frame!.Items.OfType<ImageItem>()).Source);
        Assert.DoesNotContain(page.View.Report.Items, item => item.Message.Contains("object", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<object data=none.png>fall</object>")]
    [InlineData("<object>fall</object>")]
    [InlineData("<object data=none.png><object data=none.png>fall</object></object>")]
    public void An_object_without_a_picture_shows_what_is_in_it(string markup)
    {
        using NetworkPage page = Open(new FakeNetwork(), markup);

        Assert.Equal("fall", Assert.Single(page.View.Frame!.Items.OfType<TextRunItem>()).Text);
        Assert.Empty(page.View.Frame!.Items.OfType<ImageItem>());
    }

    // CSS Content 3 §2.1.
    [Fact]
    public void Generated_content_shows_pictures()
    {
        using NetworkPage page = Open(
            new FakeNetwork(),
            "<style>b::before{content:url(a.png)} b::after{content:'x' url(a.png)}</style><b></b>"
        );

        ImageItem[] shown = [.. page.View.Frame!.Items.OfType<ImageItem>()];

        Assert.Equal(2, shown.Length);
        Assert.Equal(new DisplayRect(0, 0, 40, 20), shown[0].Destination);
        Assert.Equal("x", Assert.Single(page.View.Frame!.Items.OfType<TextRunItem>()).Text);
    }
}
