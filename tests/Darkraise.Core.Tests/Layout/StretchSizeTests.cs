using Darkraise.Tests.Web.Bindings;

namespace Darkraise.Tests.Layout;

/// <summary>Sizes that fill the containing block, and the names of values that Chrome also takes with its prefix.</summary>
[Trait("Category", "Webview")]
public class StretchSizeTests
{
    [Theory]
    [InlineData(
        "<!doctype html><div style=\"float:left;width:-webkit-fill-available;margin:5px;padding:3px\">x</div>",
        "8 8 784 0, 13 13 774 22"
    )]
    [InlineData(
        "<!doctype html><div style=\"width:200px\"><span style=\"display:inline-block;width:stretch;margin:5px;border:2px solid;box-sizing:border-box\">x</span></div>",
        "8 8 784 30, 8 8 200 30, 13 13 190 20"
    )]
    [InlineData(
        "<!doctype html><html style=\"height:-webkit-fill-available\"><body style=\"min-height:-webkit-fill-available\">x",
        "8 8 784 584"
    )]
    [InlineData("<!doctype html><body style=\"min-height:100vh;min-height:-webkit-fill-available\">x", "8 8 784 16")]
    [InlineData(
        "<!doctype html><div style=\"width:200px\"><img style=\"width:-webkit-fill-available;height:20px\"><input style=\"width:-webkit-fill-available\"><button style=\"width:stretch\">x</button></div>",
        "8 8 784 63, 8 8 200 63, 8 8 200 20, 8 31 200 20, 8 51 200 20"
    )]
    [InlineData(
        "<!doctype html><div style=\"display:flex;width:200px\"><div style=\"width:stretch\">x</div><div style=\"width:50px\">y</div></div><div style=\"display:flex;width:200px;height:60px\"><div style=\"height:stretch;margin:3px\">x</div><div style=\"width:50px;align-self:center;height:stretch\">y</div></div>",
        "8 8 784 76, 8 8 200 16, 8 8 160 16, 168 8 40 16, 8 24 200 60, 11 27 16.02 54, 30.02 24 50 60"
    )]
    [InlineData(
        "<!doctype html><div style=\"width:200px\"><div style=\"width:500px;max-width:-webkit-fill-available;margin:0 10px\">x</div><div style=\"float:left;min-width:-webkit-fill-available\">x</div></div>",
        "8 8 784 16, 8 8 200 16, 18 8 180 16, 8 24 200 16"
    )]
    [InlineData(
        "<!doctype html><div style=\"width:-webkit-fit-content\">xxx</div><div style=\"width:-webkit-max-content\">xxx x</div><div style=\"width:-webkit-min-content\">xxx x</div><div style=\"float:left\"><p style=\"width:-webkit-fill-available;margin:4px\">xx</p></div>",
        "8 8 784 64, 8 8 48.02 16, 8 24 80.02 16, 8 40 48.02 32, 8 72 40.02 24, 12 76 32.02 16"
    )]
    [InlineData(
        "<!doctype html><table style=\"width:300px\"><tr><td><div style=\"width:-webkit-fill-available\">x</div><td><textarea style=\"width:-webkit-fill-available;height:30px\"></textarea></table><table style=\"width:-webkit-fill-available\"><tr><td>x</table>",
        "8 8 784 67, 8 8 314.02 45, 10 10 310.02 41, 10 10 310.02 41, 10 10 18.02 41, 11 22.5 16.02 16, 30.02 10 290 41, 31.02 11 288 36, 8 53 784 22, 10 55 780 18, 10 55 780 18, 10 55 780 18"
    )]
    [InlineData(
        "<!doctype html><div style=\"display:-webkit-flex;width:100px\"><i style=\"flex:1\">x</i><i>y</i></div><div style=\"display:-webkit-inline-flex\"><i>x</i><i>y</i></div><div style=\"display:grid;width:100px;height:80px\"><b style=\"width:stretch;height:stretch;margin:5px;justify-self:start\">x</b></div>",
        "8 8 784 112, 8 8 100 16, 8 8 83.98 16, 91.98 8 16.02 16, 8 24 32.03 16, 8 24 16.02 16, 24.02 24 16.02 16, 8 40 100 80, 13 45 90 70"
    )]
    [InlineData(
        "<!doctype html><div style=\"width:stretch;margin:0 auto;height:stretch\">x</div><div style=\"width:200px\"><div style=\"width:stretch;max-width:100px;margin:auto\">x</div></div>",
        "8 8 784 32, 8 8 784 16, 8 24 200 16, 58 24 100 16"
    )]
    [InlineData(
        "<!doctype html><div style=\"position:relative;width:200px;height:90px\"><div style=\"position:absolute;left:20px;right:10px;width:stretch;margin:3px;padding:2px\">x</div><div style=\"position:absolute;top:20px;height:stretch;margin:3px;padding:2px\">x</div><div style=\"position:absolute;right:10px;bottom:20px;height:stretch;width:-webkit-fill-available;box-sizing:border-box;border:1px solid\">x</div><div style=\"position:absolute;top:auto;height:stretch\">x</div></div>",
        "8 8 784 90, 8 8 200 90, 31 11 164 20, 11 31 20.02 64, 8 8 190 70, 8 8 16.02 90"
    )]
    public void Boxes_fill_what_is_around_them(string html, string boxes) => FuzzedLayoutTests.MatchDocument(html, boxes);

    [Theory]
    [InlineData("width", "-webkit-calc(10px + 5px)", "15px")]
    [InlineData("min-height", "-webkit-fill-available", "stretch")]
    [InlineData("min-width", "-webkit-min-content", "min-content")]
    [InlineData("display", "-webkit-flex", "flex")]
    [InlineData("display", "-webkit-grid", "block")]
    [InlineData("position", "-webkit-sticky", "static")]
    [InlineData("flex-basis", "-webkit-fit-content", "auto")]
    [InlineData("unicode-bidi", "-webkit-isolate", "isolate")]
    [InlineData("cursor", "-webkit-zoom-in", "zoom-in")]
    [InlineData("background-color", "-webkit-link", "rgb(0, 0, 238)")]
    [InlineData("background-color", "-webkit-focus-ring-color", "rgba(0, 0, 0, 0)")]
    [InlineData("outline", "5px auto -webkit-focus-ring-color", "rgb(16, 16, 16) auto 5px")]
    public void Prefixed_values_are_those_that_Chrome_takes(string property, string value, string computed)
    {
        using Scripted.Page page = Scripted.OpenHtml("<!doctype html><div id=a></div><script></script>");
        Assert.Equal(
            computed,
            page.Eval($"(a.style.setProperty('{property}', '{value}'), getComputedStyle(a).getPropertyValue('{property}'))")
        );
    }
}
