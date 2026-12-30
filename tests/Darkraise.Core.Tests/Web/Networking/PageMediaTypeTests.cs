using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class PageMediaTypeTests
{
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("", null, null)]
    [InlineData("text", null, null)]
    [InlineData("text/", null, null)]
    [InlineData("text/ht ml", null, null)]
    [InlineData(" Text/HTML ", "text/html", null)]
    [InlineData("text/html;charset=Utf-8", "text/html", "Utf-8")]
    [InlineData("text/html; a=b; CHARSET = x", "text/html", " x")]
    [InlineData("text/html; charset=one; charset=two", "text/html", "one")]
    [InlineData("text/html; charset; charset=; charset=two ;", "text/html", "two")]
    [InlineData("text/html; a=\";charset=no\"; charset=\"y\\es\" x; b", "text/html", "yes")]
    [InlineData("text/html; charset=\"open", "text/html", "open")]
    [InlineData("text/html; charset=\"open\\", "text/html", "open\\")]
    [InlineData("text/html, text/html; charset=utf-8", "text/html", "utf-8")]
    [InlineData("text/html; charset=utf-8, text/html", "text/html", "utf-8")]
    [InlineData("text/html; charset=utf-8, text/plain", "text/plain", null)]
    [InlineData("text/html; a=\"x, image/png\", */*, nothing,", "text/html", null)]
    [InlineData("a/b; c=\"\\\", d/e", "a/b", null)]
    public void A_content_type_gives_its_type_and_charset(string? header, string? type, string? charset) =>
        Assert.Equal((type, charset), PageMediaType.Parse(header ?? ""));
}
