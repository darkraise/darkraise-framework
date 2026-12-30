using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class PublicSuffixesTests
{
    // Of the list's own test cases (https://publicsuffix.org/list/), and a private rule of each kind.
    [Theory]
    [InlineData("com", null)]
    [InlineData("example.com", "example.com")]
    [InlineData("a.b.example.com", "example.com")]
    [InlineData("uk", null)]
    [InlineData("co.uk", null)]
    [InlineData("www.example.co.uk", "example.co.uk")]
    [InlineData("example.uk", "example.uk")]
    [InlineData("jp", null)]
    [InlineData("kyoto.jp", null)]
    [InlineData("ide.kyoto.jp", null)]
    [InlineData("a.b.ide.kyoto.jp", "b.ide.kyoto.jp")]
    [InlineData("c.kobe.jp", null)]
    [InlineData("a.b.c.kobe.jp", "b.c.kobe.jp")]
    [InlineData("city.kobe.jp", "city.kobe.jp")]
    [InlineData("www.city.kobe.jp", "city.kobe.jp")]
    [InlineData("ck", null)]
    [InlineData("test.ck", null)]
    [InlineData("a.b.test.ck", "b.test.ck")]
    [InlineData("www.www.ck", "www.ck")]
    [InlineData("k12.ak.us", null)]
    [InlineData("www.test.k12.ak.us", "test.k12.ak.us")]
    [InlineData("github.io", null)]
    [InlineData("a.somebody.github.io", "somebody.github.io")]
    [InlineData("eu-west-1.compute.amazonaws.com", null)]
    [InlineData("compute.amazonaws.com", "amazonaws.com")]
    public void A_name_is_registered_under_the_longest_rule(string host, string? expected) =>
        Assert.Equal(expected, PublicSuffixes.RegistrableDomain(host));

    [Theory]
    [InlineData("www.xn--85x722f.xn--55qx5d.cn", "xn--85x722f.xn--55qx5d.cn")]
    [InlineData("xn--55qx5d.cn", null)]
    [InlineData("shishi.xn--fiqs8s", "shishi.xn--fiqs8s")]
    [InlineData("xn--fiqs8s", null)]
    public void An_international_rule_is_in_ascii(string host, string? expected) =>
        Assert.Equal(expected, PublicSuffixes.RegistrableDomain(host));

    [Theory]
    [InlineData("localhost", null)]
    [InlineData("a.b.unlisted", "b.unlisted")]
    [InlineData("www.example.com.", "example.com.")]
    [InlineData("com.", null)]
    [InlineData("127.0.0.1", null)]
    [InlineData("[::1]", null)]
    [InlineData("", null)]
    [InlineData(".", null)]
    [InlineData(".com", null)]
    [InlineData("a..com", null)]
    [InlineData("..", null)]
    public void A_name_that_no_rule_has_is_under_its_last_label(string host, string? expected) =>
        Assert.Equal(expected, PublicSuffixes.RegistrableDomain(host));

    [Theory]
    [InlineData("https://a.example.co.uk/", "https://b.example.co.uk:8443/", true)]
    [InlineData("https://example.com/", "http://example.com/", false)]
    [InlineData("https://a.co.uk/", "https://b.co.uk/", false)]
    [InlineData("https://a.github.io/", "https://b.github.io/", false)]
    [InlineData("http://127.0.0.1/", "http://127.0.0.1:81/", true)]
    [InlineData("http://127.0.0.1/", "http://1.0.0.1/", false)]
    [InlineData("http://localhost/", "http://localhost:81/", true)]
    public void A_site_is_the_scheme_and_the_registrable_domain(string one, string other, bool expected)
    {
        Assert.Equal(expected, WebSite.AreSame(WebOrigin.Of(one), WebOrigin.Of(other)));
        Assert.Equal(expected, WebSite.Of(WebOrigin.Of(one)) == WebSite.Of(WebOrigin.Of(other)));
    }

    [Fact]
    public void An_opaque_origin_is_of_the_same_site_as_itself_alone()
    {
        var opaque = WebOrigin.CreateOpaque();

        Assert.True(WebSite.AreSame(opaque, opaque));
        Assert.False(WebSite.AreSame(opaque, WebOrigin.CreateOpaque()));
        Assert.False(WebSite.AreSame(opaque, WebOrigin.Of("https://example.com/")));
    }
}
