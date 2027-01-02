using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Page;

// What the sources of a policy let through, as CSP 3 §6.7 says.
[Trait("Category", "Webview")]
public sealed class SourceListTests
{
    private static bool Matches(string sources, string address, string self, bool isRedirected = false) =>
        new SourceList(ContentPolicies.WordsOf(sources)).Matches(
            WebAddress.Parse(address, null)!,
            WebAddress.Parse(self, null)!,
            isRedirected
        );

    [Theory]
    [InlineData("", "https://site.test/", false)]
    [InlineData("'none'", "https://site.test/", false)]
    [InlineData("'none' https://cdn.test", "https://cdn.test/", true)]
    [InlineData("*", "https://any.test:8443/a", true)]
    [InlineData("*", "http://any.test/", true)]
    [InlineData("*", "data:,a", false)]
    [InlineData("*", "blob:https://site.test/1", false)]
    [InlineData("* data: BLOB:", "data:,a", true)]
    [InlineData("* data: BLOB:", "blob:https://site.test/1", true)]
    [InlineData("'self'", "https://site.test/a", true)]
    [InlineData("'SELF'", "https://site.test:443/a", true)]
    [InlineData("'self'", "http://site.test/a", false)]
    [InlineData("'self'", "https://site.test:8443/a", false)]
    [InlineData("'self'", "https://www.site.test/a", false)]
    [InlineData("'self'", "blob:https://site.test/1", false)]
    [InlineData("self", "https://site.test/a", false)]
    [InlineData("https:", "https://any.test/", true)]
    [InlineData("http:", "https://any.test/", true)]
    [InlineData("https:", "http://any.test/", false)]
    [InlineData("cdn.test", "https://cdn.test/a", true)]
    [InlineData("CDN.Test", "https://cdn.test/a", true)]
    [InlineData("cdn.test", "http://cdn.test/a", false)]
    [InlineData("http://cdn.test", "https://cdn.test/a", true)]
    [InlineData("cdn.test", "https://cdn.test:8443/a", false)]
    [InlineData("cdn.test:443", "https://cdn.test/a", true)]
    [InlineData("http://cdn.test:80", "https://cdn.test/a", true)]
    [InlineData("cdn.test:*", "https://cdn.test:8443/a", true)]
    [InlineData("cdn.test:8443", "https://cdn.test:8443/a", true)]
    [InlineData("cdn.test:x", "https://cdn.test/a", false)]
    [InlineData("*.cdn.test", "https://a.b.cdn.test/", true)]
    [InlineData("*.cdn.test", "https://cdn.test/", false)]
    [InlineData("*.cdn.test", "https://evilcdn.test/", false)]
    [InlineData("a.*.test", "https://a.cdn.test/", false)]
    [InlineData("cdn.test/a", "https://cdn.test/a", true)]
    [InlineData("cdn.test/a", "https://cdn.test/a/b", false)]
    [InlineData("cdn.test/a", "https://cdn.test/A", false)]
    [InlineData("cdn.test/a/", "https://cdn.test/a/b/c", true)]
    [InlineData("cdn.test/a/", "https://cdn.test/a", false)]
    [InlineData("cdn.test/a/", "https://cdn.test/ab", false)]
    [InlineData("cdn.test/", "https://cdn.test/a", true)]
    [InlineData("cdn.test/a%20b", "https://cdn.test/a%20b?q", true)]
    [InlineData("cdn.test/%61", "https://cdn.test/a", true)]
    [InlineData("cdn.test/a%2Fb", "https://cdn.test/a/b", false)]
    [InlineData("cdn.test/a?q", "https://cdn.test/a?q", false)]
    [InlineData("https://", "https://cdn.test/", false)]
    public void A_source_names_addresses(string sources, string address, bool isNamed) =>
        Assert.Equal(isNamed, Matches(sources, address, "https://site.test/page"));

    [Fact]
    public void The_page_of_an_insecure_address_names_secure_ones_too()
    {
        Assert.True(Matches("'self'", "https://site.test/a", "http://site.test/"));
        Assert.True(Matches("cdn.test", "https://cdn.test/a", "http://site.test/"));
        Assert.True(Matches("cdn.test", "http://cdn.test/a", "http://site.test/"));
    }

    [Fact]
    public void The_path_does_not_count_behind_a_redirect()
    {
        Assert.True(Matches("cdn.test/a", "https://cdn.test/b", "https://site.test/", isRedirected: true));
        Assert.False(Matches("cdn.test/a", "https://other.test/a", "https://site.test/", isRedirected: true));
    }

    // The hashes are of "a()".
    [Theory]
    [InlineData("'unsafe-inline'", true, true)]
    [InlineData("'self' *", false, false)]
    [InlineData("'unsafe-inline' 'nonce-abc'", false, false)]
    [InlineData("'unsafe-inline' 'sha256-AAAA'", false, false)]
    [InlineData("'unsafe-inline' 'strict-dynamic'", false, false)]
    [InlineData("'unsafe-inline' 'nonce-!'", true, true)]
    [InlineData("'sha256-SHA256'", true, false)]
    [InlineData("'SHA256-SHA256'", true, false)]
    [InlineData("'sha256-SHA256' 'unsafe-hashes'", true, true)]
    [InlineData("'sha384-SHA256'", false, false)]
    public void A_text_of_the_markup_has_to_be_allowed(string sources, bool isElement, bool isHandler)
    {
        string hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData("a()"u8));
        string[] words = ContentPolicies.WordsOf(sources.Replace("-SHA256", "-" + hash, StringComparison.Ordinal));
        var list = new SourceList(words);

        Assert.Equal(isElement, list.AllowsInline("a()", isElement: true, isScript: true, "", isByParser: true));
        Assert.Equal(isHandler, list.AllowsInline("a()", isElement: false, isScript: true, "", isByParser: false));
    }

    [Fact]
    public void A_nonce_is_the_same_to_the_letter_and_never_empty()
    {
        var list = new SourceList(["'nonce-aBc='"]);

        Assert.True(list.HasNonce("aBc="));
        Assert.False(list.HasNonce("abc="));
        Assert.False(new SourceList(["'nonce-'"]).HasNonce(""));
    }

    [Fact]
    public void A_list_that_is_too_long_names_nothing()
    {
        string[] words = [.. Enumerable.Repeat("*", SourceList.MostSources)];

        Assert.True(Matches(string.Join(' ', words), "https://a.test/", "https://site.test/"));
        Assert.False(Matches(string.Join(' ', [.. words, "*"]), "https://a.test/", "https://site.test/"));
    }
}
