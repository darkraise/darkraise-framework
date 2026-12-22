using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// The progress and meter elements. Each row's answer is Chrome 150's for the same markup, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed class GaugeTests
{
    private const string Make =
        "(() => { const d = document.createElement('div'); d.innerHTML = `<{0}>`; const e = d.firstChild; {1} })()";

    private static string Answer(string tag, string body)
    {
        using Scripted.Page page = ElementPages.Open();
        return ElementPages.Answer(page, Make.Replace("{0}", tag).Replace("{1}", body));
    }

    [Theory]
    [InlineData("progress", "0,1,-1")]
    [InlineData("progress value=.5", "0.5,1,0.5")]
    [InlineData("progress value=5 max=10", "5,10,0.5")]
    [InlineData("progress value=20 max=10", "10,10,1")]
    [InlineData("progress value=-1", "0,1,0")]
    [InlineData("progress value=x", "0,1,0")]
    [InlineData("progress max=0 value=.2", "0.2,1,0.2")]
    [InlineData("progress max=-2 value=.5", "0.5,1,0.5")]
    [InlineData("progress value=' 0.5'", "0.5,1,0.5")]
    [InlineData("progress value=0.5abc", "0.5,1,0.5")]
    [InlineData("progress value=+0.5", "0.5,1,0.5")]
    [InlineData("progress value=.5e1 max=10", "5,10,0.5")]
    [InlineData("progress value=Infinity", "0,1,0")]
    public void A_progress_reads_its_numbers(string tag, string expected) =>
        Assert.Equal(expected, Answer(tag, "return [e.value, e.max, e.position].join()"));

    [Theory]
    [InlineData("meter", "0,0,1,0,1,0.5")]
    [InlineData("meter value=.5", "0.5,0,1,0,1,0.5")]
    [InlineData("meter min=10 max=5 value=7", "10,10,10,10,10,10")]
    [InlineData("meter min=0 max=100 low=30 high=70 optimum=90 value=20", "20,0,100,30,70,90")]
    [InlineData("meter low=80 high=20 max=100 value=5", "5,0,100,80,80,50")]
    [InlineData("meter max=100 value=500", "100,0,100,0,100,50")]
    [InlineData("meter min=-5 max=-1", "-1,-5,-1,-5,-1,-3")]
    [InlineData("meter value=x min=2 max=4", "2,2,4,2,4,3")]
    [InlineData("meter optimum=9", "0,0,1,0,1,1")]
    public void A_meter_reads_its_numbers(string tag, string expected) =>
        Assert.Equal(expected, Answer(tag, "return [e.value, e.min, e.max, e.low, e.high, e.optimum].join()"));

    [Theory]
    [InlineData("progress", "e.value = .3; e.max = 2; return e.outerHTML", "<progress value=\"0.3\" max=\"2\"></progress>")]
    [InlineData("progress", "e.max = -1; e.value = -3; return e.outerHTML", "<progress value=\"0\"></progress>")]
    [InlineData(
        "progress",
        "e.value = 'abc'",
        "!TypeError: Failed to set the 'value' property on 'HTMLProgressElement': The provided double value is non-finite."
    )]
    [InlineData(
        "meter",
        "for (const k of ['value', 'min', 'max', 'low', 'high', 'optimum']) e[k] = 3; return e.outerHTML",
        "<meter value=\"3\" min=\"3\" max=\"3\" low=\"3\" high=\"3\" optimum=\"3\"></meter>"
    )]
    [InlineData(
        "meter",
        "e.low = 'q'",
        "!TypeError: Failed to set the 'low' property on 'HTMLMeterElement': The provided double value is non-finite."
    )]
    [InlineData("meter", "return Object.prototype.toString.call(e)", "[object HTMLMeterElement]")]
    public void Setting_a_number_writes_its_attribute(string tag, string body, string expected) =>
        Assert.Equal(expected, Answer(tag, body));

    [Fact]
    public void A_value_a_script_sets_is_painted()
    {
        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<progress id=p max=10></progress><meter id=m low=.4 high=.8 optimum=1 value=.9></meter>"
                + "<script>setTimeout(() => { p.value = 4; m.value = .2 }, 50)</script>"
        );
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, path);
        using (page)
        {
            (float, float, GaugeLevel) Shown()
            {
                FormFieldItem[] items = [.. page.Frame!.Items.OfType<FormFieldItem>()];
                return (items[0].Value, items[1].Value, items[1].Level);
            }
            page.Update();
            Assert.Equal((0f, 0.9f, GaugeLevel.Optimum), Shown());

            host.Advance(TimeSpan.FromMilliseconds(60));
            page.Update();
            Assert.Equal((0.4f, 0.2f, GaugeLevel.Poor), Shown());
        }
    }
}
