using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class FramingRulesTests
{
    [Theory]
    [InlineData("", true, true)]
    [InlineData("X-Frame-Options: deny", false, false)]
    [InlineData("X-Frame-Options: SameOrigin", true, false)]
    [InlineData("X-Frame-Options: sameorigin, sameorigin", true, false)]
    [InlineData("X-Frame-Options: sameorigin, allowall", false, false)]
    [InlineData("X-Frame-Options: ALLOW-FROM https://a.com", true, true)]
    [InlineData("X-Frame-Options: deny|Content-Security-Policy: frame-ancestors *", true, true)]
    [InlineData("X-Frame-Options: deny|Content-Security-Policy: default-src 'none'", false, false)]
    [InlineData("Content-Security-Policy: frame-ancestors", false, false)]
    [InlineData("Content-Security-Policy: frame-ancestors 'self'", true, false)]
    [InlineData("Content-Security-Policy: frame-ancestors 'self' https://*.other.com", true, true)]
    [InlineData("Content-Security-Policy: frame-ancestors *.other.com", false, true)]
    [InlineData("Content-Security-Policy: frame-ancestors other.com", false, false)]
    [InlineData("Content-Security-Policy: frame-ancestors http://www.other.com", false, true)]
    [InlineData("Content-Security-Policy: frame-ancestors https://www.other.com:8443", false, false)]
    [InlineData("Content-Security-Policy: frame-ancestors https://www.other.com:*/path", false, true)]
    [InlineData("Content-Security-Policy: frame-ancestors https:", true, true)]
    [InlineData("Content-Security-Policy: frame-ancestors data:", false, false)]
    [InlineData("Content-Security-Policy: frame-ancestors *, frame-ancestors 'self'", true, false)]
    [InlineData("Content-Security-Policy: frame-ancestors 'self'; frame-ancestors *", true, false)]
    public void Servers_say_who_frames_a_page(string headers, bool byItself, bool byAnother)
    {
        NetworkHeader[] given =
        [
            .. headers
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split(": ", 2))
                .Select(parts => new NetworkHeader(parts[0], parts[1])),
        ];
        WebOrigin own = WebOrigin.Of("https://own.com/");
        WebOrigin other = WebOrigin.Of("https://www.other.com/");

        Assert.Equal(byAnother, FramingRules.Allow(given, own, [other]));
        if (!headers.Contains("other.com", StringComparison.Ordinal))
        {
            Assert.Equal(byItself, FramingRules.Allow(given, own, [own]));
            Assert.Equal(byItself && byAnother, FramingRules.Allow(given, own, [own, other]));
        }
    }

    [Fact]
    public void A_page_without_an_origin_is_none_that_a_policy_names()
    {
        Assert.False(
            FramingRules.Allow(
                [new NetworkHeader("Content-Security-Policy", "frame-ancestors *")],
                WebOrigin.Of("https://own.com/"),
                [WebOrigin.CreateOpaque()]
            )
        );
    }

    [Theory]
    [InlineData(null, 1023)]
    [InlineData("", 0)]
    [InlineData("ALLOW-SCRIPTS\tallow-forms unknown", 5)]
    public void A_sandbox_names_what_it_allows(string? attribute, int expected) =>
        Assert.Equal((SandboxAllows)expected, Sandbox.Of(attribute));
}
