using Darkraise.Layout.Painting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// A host may click and hover what is far from the window: automation does, and a view that has no size yet.
[Trait("Category", "Webview")]
public sealed class WebPageFarPointerTests
{
    private const string Address = "https://site.test/p";

    private static NetworkPage Load(List<string> asked)
    {
        var net = new FakeNetwork();
        net.Html(
            Address,
            """
            <style>#far { display: block; width: 50px; height: 40px } #far:hover { width: 77px }</style><div style='height: 9000px'></div>
            <a id=far href=/b>b</a>
            """
        );
        NetworkPage page = net.Page();
        page.View.NavigationRequested += (_, e) => asked.Add(e.Location);
        page.Load(new WebNavigation { Address = Address });
        page.Settle();
        return page;
    }

    private static void Point(NetworkPage page, WebPointerAction action, WebPointerButton button)
    {
        DisplayRect box = page.View.BoxOf("#far")!.Value;
        page.View.DispatchPointer(new WebPointerEvent(action, box.X + 20, box.Y + 20, button));
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(1, 1)]
    public void A_link_far_from_the_window_is_clicked(float width, float height)
    {
        var asked = new List<string>();
        using NetworkPage page = Load(asked);
        page.View.SetViewport(width, height);
        page.Settle();

        Point(page, WebPointerAction.Down, WebPointerButton.Primary);
        page.View.Update();
        Point(page, WebPointerAction.Up, WebPointerButton.Primary);

        Assert.Equal(["https://site.test/b"], asked);
    }

    [Fact]
    public void An_element_far_from_the_window_stays_hovered_as_the_page_is_painted()
    {
        using NetworkPage page = Load([]);

        Point(page, WebPointerAction.Move, WebPointerButton.None);
        page.Settle();
        DisplayRect box = page.View.BoxOf("#far")!.Value;

        Assert.Equal(77, box.Width);
        Assert.Equal("far", page.View.HitTest(box.X + 20, box.Y + 20)?.Id);
    }
}
