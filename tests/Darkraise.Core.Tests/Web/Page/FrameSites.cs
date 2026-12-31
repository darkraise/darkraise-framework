using System.Net;
using Darkraise.Layout.Painting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Pages with frames: the page of the window is of site.test, and its first frame lies at (100, 50) with 300 by 200 pixels.
internal static class FrameSites
{
    internal const string Top = "https://site.test/page.html";
    internal const string Other = "https://other.test/frame.html";
    internal const string Own = "https://site.test/frame.html";

    internal const string Placed = "border:0;position:absolute;left:100px;top:50px;width:300px;height:200px";

    internal static NetworkPage OpenTop(this FakeNetwork network, string body)
    {
        NetworkPage page = network.OpenHtml($"<!doctype html><body style='margin:0'><script></script>{body}", Top);
        page.Rest();
        return page;
    }

    // Runs what there is to do now; a page that never comes to rest fails.
    internal static void Rest(this NetworkPage page)
    {
        for (int i = 0; i < 100; i++)
        {
            page.Host.RunUntilIdle();
            page.View.Update();
            if (page.Host.PendingCount == 0 && !(page.View.NextWake <= page.Host.Now))
                return;
        }
        Assert.Fail("The page does not come to rest.");
    }

    // A page whose one frame shows markup from an address.
    internal static NetworkPage OpenFrame(
        this FakeNetwork network,
        string html,
        string address = Other,
        string attributes = ""
    ) =>
        network
            .Html(address, "<!doctype html><body style='margin:0'><script></script>" + html)
            .OpenTop($"<iframe id=f name=inner style='{Placed}' src='{address}' {attributes}></iframe>");

    internal static string Srcdoc(string html, string attributes = "") =>
        $"<iframe style='{Placed}' srcdoc=\"{WebUtility.HtmlEncode(html)}\" {attributes}></iframe>";

    internal static WebPage Frame(this NetworkPage page, int index = 0) => page.View.FramePages[index];

    internal static string Eval(this WebPage frame, string source)
    {
        var result = frame.Dom!.Engine.Evaluate($"String({source})");
        Assert.Null(result.Error);
        return result.Value.ToString();
    }

    internal static string Throws(this WebPage frame, string source) => frame.Dom!.Engine.Evaluate(source).Error?.Name ?? "";

    // A click of the user at a place of the frame.
    internal static void ClickIn(this NetworkPage page, float x = 10, float y = 10, WebModifiers modifiers = WebModifiers.None)
    {
        WebInteraction.Click(page.View, (100 + x, 50 + y), modifiers: modifiers);
        page.Rest();
    }

    // All that is painted, once more.
    internal static DisplayList Repaint(this NetworkPage page)
    {
        page.Run("document.body.style.opacity = document.body.style.opacity == 0.9 ? 0.8 : 0.9");
        return page.View.Update()!;
    }

    internal static string Text(this WebPage frame) =>
        string.Concat(frame.Frame!.Items.OfType<TextRunItem>().Select(run => run.Text));
}
