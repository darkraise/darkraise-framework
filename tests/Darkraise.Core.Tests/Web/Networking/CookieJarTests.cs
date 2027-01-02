using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// The clock starts at 2026-10-16 00:00 UTC.
[Trait("Category", "Webview")]
public sealed class CookieJarTests
{
    private const string Page = "https://www.example.com/shop/cart?x=/y/";

    private readonly ManualClock _clock = new();
    private readonly CookieJar _jar;

    public CookieJarTests() => _jar = new CookieJar(_clock);

    [Theory]
    [InlineData("a=b", "a=b")]
    [InlineData("  a \t=  b c\t; Path=/", "a=b c")]
    [InlineData("a=b=c", "a=b=c")]
    [InlineData("a=\"b\"", "a=\"b\"")]
    [InlineData("a=", "a=")]
    [InlineData("=b", "b")]
    [InlineData("b", "b")]
    [InlineData("a=é", "a=é")]
    [InlineData("a=b\tc", "a=b\tc")]
    [InlineData("a=b;;; Unknown=1; =; Secure=no", "a=b")]
    public void A_cookie_comes_back_as_it_was_set(string set, string expected) => Assert.Equal(expected, After(set));

    [Theory]
    [InlineData("")]
    [InlineData("=")]
    [InlineData("; Path=/")]
    [InlineData("a=b\0c")]
    [InlineData("a=b\r\nX: y")]
    [InlineData("a=b; Path=/\u007f")]
    public void A_text_that_is_no_cookie_is_dropped(string set) => Assert.Null(After(set));

    [Fact]
    public void A_name_and_value_have_4096_bytes()
    {
        Assert.Null(After("ab=" + new string('x', 4095)));
        Assert.Null(After("ab=" + new string('é', 2048)));
        Assert.NotNull(After("ab=" + new string('x', 4094)));
    }

    [Theory]
    [InlineData("a=b", "https://www.example.com/shop/", true)]
    [InlineData("a=b", "https://example.com/shop/", false)]
    [InlineData("a=b", "https://x.www.example.com/shop/", false)]
    [InlineData("a=b; Domain=example.com", "https://example.com/shop/", true)]
    [InlineData("a=b; Domain=.Example.COM", "https://x.y.example.com:8443/shop/", true)]
    [InlineData("a=b; Domain=example.com", "https://badexample.com/shop/", false)]
    [InlineData("a=b; Domain=example.com; Domain=", "https://example.com/shop/", false)]
    [InlineData("a=b; Domain=x.www.example.com", "https://x.www.example.com/shop/", false)]
    [InlineData("a=b; Domain=example.org", "https://example.org/shop/", false)]
    [InlineData("a=b; Domain=com", "https://www.example.com/shop/", false)]
    [InlineData("a=b; Domain=m\u00fcnchen.de", "https://www.example.com/shop/", false)]
    [InlineData("a=b; Domain=example.com.", "https://www.example.com/shop/", false)]
    public void A_domain_says_which_hosts_get_a_cookie(string set, string address, bool expected)
    {
        _jar.Take(Page, set, CookieRelation.SameSite);

        Assert.Equal(expected ? "a=b" : null, _jar.HeaderFor(address, CookieRelation.SameSite));
    }

    [Theory]
    [InlineData("https://github.io/", "github.io", "https://a.github.io/")]
    [InlineData("http://localhost/", "localhost", "http://a.localhost/")]
    [InlineData("http://127.0.0.1/", "127.0.0.1", "http://1.127.0.0.1/")]
    public void A_public_suffix_and_a_number_keep_a_cookie_to_themselves(string address, string domain, string under)
    {
        _jar.Take(address, $"a=b; Domain={domain}", CookieRelation.SameSite);
        _jar.Take("https://x.github.io/", "evil=1; Domain=github.io", CookieRelation.SameSite);
        _jar.Take("http://127.0.0.1/", "evil=1; Domain=0.0.1", CookieRelation.SameSite);

        Assert.Equal("a=b", _jar.HeaderFor(address, CookieRelation.SameSite));
        Assert.Null(_jar.HeaderFor(under, CookieRelation.SameSite));
    }

    [Fact]
    public void A_domain_is_not_that_of_another_owner_above_a_public_suffix()
    {
        // Anybody rents x under s3.amazonaws.com, a public suffix, and Amazon has amazonaws.com.
        _jar.Take("https://x.s3.amazonaws.com/", "a=evil; Domain=amazonaws.com", CookieRelation.SameSite);
        _jar.Take("https://x.s3.amazonaws.com/", "b=own; Domain=x.s3.amazonaws.com", CookieRelation.SameSite);

        Assert.Null(_jar.HeaderFor("https://signin.amazonaws.com/", CookieRelation.SameSite));
        Assert.Equal("b=own", _jar.HeaderFor("https://y.x.s3.amazonaws.com/", CookieRelation.SameSite));
    }

    [Fact]
    public void An_international_domain_is_named_in_its_own_letters()
    {
        _jar.Take("https://www.xn--mnchen-3ya.de/", "a=b; Domain=M\u00fcnchen.de", CookieRelation.SameSite);
        _jar.Take("https://www.xn--mnchen-3ya.de/", "c=d; Domain=m\u00fcnchen.de/x", CookieRelation.SameSite);

        Assert.Equal("a=b", _jar.HeaderFor("https://xn--mnchen-3ya.de/", CookieRelation.SameSite));
    }

    [Theory]
    [InlineData("http://localhost:3000/")]
    [InlineData("http://app.localhost/")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://[::1]/")]
    public void This_computer_is_as_safe_as_https(string address)
    {
        _jar.Take(address, "a=b; Secure", CookieRelation.SameSite);

        Assert.Equal("a=b", _jar.HeaderFor(address, CookieRelation.SameSite));
    }

    [Theory]
    [InlineData("a=b", "/shop", true)]
    [InlineData("a=b", "/shop/x", true)]
    [InlineData("a=b", "/shopping", false)]
    [InlineData("a=b", "/", false)]
    [InlineData("a=b; Path=/shop/", "/shop", false)]
    [InlineData("a=b; Path=/shop/", "/shop/x", true)]
    [InlineData("a=b; Path=/", "/x", true)]
    [InlineData("a=b; Path=x", "/shop/x", true)]
    [InlineData("a=b; Path=/other", "/other?q", true)]
    [InlineData("a=b; Path=/Shop", "/shop", false)]
    public void A_path_says_which_addresses_get_a_cookie(string set, string path, bool expected)
    {
        _jar.Take(Page, set, CookieRelation.SameSite);

        Assert.Equal(expected ? "a=b" : null, _jar.HeaderFor("https://www.example.com" + path, CookieRelation.SameSite));
    }

    [Theory]
    [InlineData(1024, true)]
    [InlineData(1025, false)]
    public void A_path_has_1024_characters(int length, bool expected)
    {
        string address = $"https://example.com/{new string('x', length - 1)}/";

        _jar.Take(address, "a=b", CookieRelation.SameSite);

        Assert.Equal(expected ? "a=b" : null, _jar.HeaderFor(address, CookieRelation.SameSite));
    }

    [Theory]
    [InlineData("Max-Age=10", 9, true)]
    [InlineData("Max-Age=10", 10, false)]
    [InlineData("Max-Age=0", 0, false)]
    [InlineData("Max-Age=-5", 0, false)]
    [InlineData("Max-Age=x", 1_000_000, true)]
    [InlineData("Max-Age=+10", 1_000_000, true)]
    [InlineData("Expires=Fri, 16 Oct 2026 00:01:00 GMT", 59, true)]
    [InlineData("Expires=Fri, 16 Oct 2026 00:01:00 GMT", 60, false)]
    [InlineData("Expires=Thu, 01 Jan 1970 00:00:00 GMT", 0, false)]
    [InlineData("Expires=never", 1_000_000, true)]
    [InlineData("Max-Age=10; Expires=Fri, 16 Oct 2026 00:01:00 GMT", 10, false)]
    [InlineData("Expires=Fri, 16 Oct 2026 00:00:01 GMT; Max-Age=10", 9, true)]
    [InlineData("Max-Age=99999999999999999999", 34_559_999, true)]
    [InlineData("Max-Age=99999999999999999999", 34_560_000, false)]
    [InlineData("Expires=Fri, 31 Dec 9999 23:59:59 GMT", 34_560_000, false)]
    public void A_lifetime_ends_a_cookie(string lifetime, int seconds, bool expected)
    {
        _jar.Take(Page, "a=b; " + lifetime, CookieRelation.SameSite);
        _clock.Advance(TimeSpan.FromSeconds(seconds));

        Assert.Equal(expected ? "a=b" : null, _jar.HeaderFor(Page, CookieRelation.SameSite));
    }

    [Fact]
    public void An_ended_cookie_takes_the_old_one_away()
    {
        After("a=1; Path=/");
        Assert.Equal("a=1", After("a=2; Path=/x; Max-Age=0"));
        Assert.Null(After("a=2; Path=/; Max-Age=0"));
    }

    [Fact]
    public void Longer_paths_come_first_and_then_older_cookies()
    {
        After("a=1; Path=/");
        _clock.Advance(TimeSpan.FromSeconds(1));
        After("b=1; Path=/");
        After("c=1; Path=/; Domain=example.com");
        After("d=1; Path=/shop");
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal("d=1; a=2; b=1; c=1", After("a=2; Path=/"));
    }

    [Fact]
    public void A_secure_cookie_is_set_and_sent_over_https_alone()
    {
        const string plain = "http://www.example.com/shop/";
        _jar.Take(plain, "a=b; Secure", CookieRelation.SameSite);
        Assert.Null(_jar.HeaderFor(Page, CookieRelation.SameSite));

        _jar.Take(Page, "a=b; Secure", CookieRelation.SameSite);
        Assert.Equal("a=b", _jar.HeaderFor(Page, CookieRelation.SameSite));
        Assert.Null(_jar.HeaderFor(plain, CookieRelation.SameSite));
    }

    [Theory]
    [InlineData("a=evil; Path=/shop", "a=good")]
    [InlineData("a=evil; Path=/shop/x; Domain=example.com", "a=good")]
    [InlineData("a=; Path=/shop; Max-Age=0", "a=good")]
    [InlineData("a=other; Path=/", "a=good; a=other")]
    [InlineData("b=other; Path=/shop", "a=good; b=other")]
    public void An_http_page_cannot_hide_or_replace_a_secure_cookie(string set, string expected)
    {
        _jar.Take(Page, "a=good; Secure; Path=/shop", CookieRelation.SameSite);
        _jar.Take("http://www.example.com/shop/x", set, CookieRelation.SameSite);

        Assert.Equal(expected, _jar.HeaderFor("https://www.example.com/shop/x", CookieRelation.SameSite));
    }

    [Theory]
    [InlineData("__Secure-a=b; Secure", true)]
    [InlineData("__Secure-a=b", false)]
    [InlineData("__Secure-a=b; Secure; Domain=example.com", true)]
    [InlineData("__Host-a=b; Secure; Path=/", true)]
    [InlineData("__Host-a=b; Secure", false)]
    [InlineData("__Host-a=b; Path=/", false)]
    [InlineData("__host-a=b; Path=/", false)]
    [InlineData("__Host-a=b; Secure; Path=/; Domain=www.example.com", false)]
    [InlineData("__Host-a=b; Secure; Path=/shop", false)]
    [InlineData("=__Host-a=b; Secure; Path=/", false)]
    [InlineData("__Http-a=b; Secure; HttpOnly", true)]
    [InlineData("__Http-a=b; Secure", false)]
    [InlineData("__http-a=b; HttpOnly", false)]
    [InlineData("__Host-Http-a=b; Secure; HttpOnly; Path=/", true)]
    [InlineData("__Host-Http-a=b; Secure; Path=/", false)]
    [InlineData("__Host-Http-a=b; Secure; HttpOnly; Path=/shop", false)]
    [InlineData("=__Http-a=b; Secure; HttpOnly", false)]
    [InlineData("=__host-http-a=b; Secure; HttpOnly; Path=/", false)]
    [InlineData("__Host-Http-a=b; HttpOnly; Path=/", false)]
    [InlineData("__Host-Http-a=b; Secure; HttpOnly; Path=/; Domain=www.example.com", false)]
    [InlineData("__Http-a=b; Secure; HttpOnly; Domain=example.com; Path=/shop", true)]
    [InlineData("__Host-a=b; Secure; Path=/; Domain=", true)]
    [InlineData("=id=1", true)]
    [InlineData("__secure-a; Secure", false)]
    public void A_prefix_holds_a_cookie_to_what_it_promises(string set, bool expected) =>
        Assert.Equal(expected, After(set) is not null);

    [Fact]
    public void A_cookie_without_a_name_is_its_value_and_over_http_stands_in_for_no_other()
    {
        _jar.Take("https://github.io/", "__Host-a=b; Secure; Path=/; Domain=github.io", CookieRelation.SameSite);
        _jar.Take("https://shop.example/", "==id=1", CookieRelation.SameSite);
        _jar.Take("http://bank.example/", "=id=1", CookieRelation.SameSite);
        _jar.Take("http://bank.example/", "=id", CookieRelation.SameSite);

        // Its own host may name a domain that nobody owns, and the cookie is that host's alone.
        Assert.Equal("__Host-a=b", _jar.HeaderFor("https://github.io/", CookieRelation.SameSite));
        Assert.Null(_jar.HeaderFor("https://a.github.io/", CookieRelation.SameSite));
        Assert.Equal("=id=1", _jar.HeaderFor("https://shop.example/", CookieRelation.SameSite));
        Assert.Equal("id", _jar.HeaderFor("http://bank.example/", CookieRelation.SameSite));
    }

    [Fact]
    public void A_script_neither_sees_nor_changes_an_http_only_cookie()
    {
        After("a=1; HttpOnly; Path=/");
        After("b=1; Path=/");

        _jar.SetScriptCookie(Page, PageSites.Page(Page), "a=2; Path=/");
        _jar.SetScriptCookie(Page, PageSites.Page(Page), "c=1; HttpOnly");
        _jar.SetScriptCookie(Page, PageSites.Page(Page), "b=2; Path=/");
        _jar.SetScriptCookie(Page, PageSites.Page(Page), "d=1; Max-Age=60");

        Assert.Equal("d=1; b=2", _jar.GetScriptCookies(Page, PageSites.Page(Page)));
        Assert.Equal("d=1; a=1; b=2", _jar.HeaderFor(Page, CookieRelation.SameSite));
        Assert.Equal("", _jar.GetScriptCookies("https://other.com/", PageSites.Page("https://other.com/")));
    }

    [Fact]
    public void A_script_sets_no_cookie_whose_name_says_that_a_server_did()
    {
        _jar.SetScriptCookie(Page, PageSites.Page(Page), "__Http-a=b; Secure; Path=/");
        _jar.SetScriptCookie(Page, PageSites.Page(Page), "__Host-Http-a=b; Secure; Path=/");

        Assert.Empty(_jar.Export());
        Assert.Equal("", _jar.GetScriptCookies(Page, PageSites.Page(Page)));
    }

    [Theory]
    [InlineData("file:///C:/page.html")]
    [InlineData("data:text/html,x")]
    [InlineData("no address")]
    public void Another_address_has_no_cookies(string address)
    {
        _jar.SetScriptCookie(address, PageSites.Page(address), "a=b");

        Assert.Equal("", _jar.GetScriptCookies(address, PageSites.Page(address)));
        Assert.Null(_jar.HeaderFor(address, CookieRelation.SameSite));
        Assert.Empty(_jar.Export());
    }

    [Fact]
    public void SameSite_decides_what_other_sites_send()
    {
        foreach (
            string set in new[]
            {
                "n=1; SameSite=none; Secure",
                "l=1; SameSite=Lax",
                "s=1; SameSite=Strict",
                "d=1",
                "u=1; SameSite=x",
            }
        )
            After(set);

        Assert.Equal("n=1; l=1; s=1; d=1; u=1", _jar.HeaderFor(Page, CookieRelation.SameSite));
        Assert.Equal("n=1; l=1; d=1; u=1", _jar.HeaderFor(Page, CookieRelation.CrossSiteNavigation));
        // A sign-in that comes back by a form finds the cookie that its site has just set.
        Assert.Equal("n=1; d=1; u=1", _jar.HeaderFor(Page, CookieRelation.CrossSiteSubmission));
        Assert.Equal("n=1", _jar.HeaderFor(Page, CookieRelation.CrossSite));

        _clock.Advance(TimeSpan.FromMinutes(1));
        After("d=2");
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("n=1; d=2", _jar.HeaderFor(Page, CookieRelation.CrossSiteSubmission));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("n=1", _jar.HeaderFor(Page, CookieRelation.CrossSiteSubmission));
    }

    [Fact]
    public void A_cookie_set_again_with_the_same_value_does_not_wait_longer_for_a_form_of_another_site()
    {
        After("d=1");
        _clock.Advance(TimeSpan.FromMinutes(1));
        After("d=1");
        Assert.Equal("d=1", _jar.HeaderFor(Page, CookieRelation.CrossSiteSubmission));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(_jar.HeaderFor(Page, CookieRelation.CrossSiteSubmission));

        After("d=1");
        Assert.Null(_jar.HeaderFor(Page, CookieRelation.CrossSiteSubmission));
        After("d=2");
        Assert.Equal("d=2", _jar.HeaderFor(Page, CookieRelation.CrossSiteSubmission));
    }

    [Fact]
    public void SameSite_decides_what_an_answer_to_another_site_sets()
    {
        _jar.Take(Page, "l=1", CookieRelation.CrossSite);
        _jar.Take(Page, "s=1; SameSite=Strict", CookieRelation.CrossSite);
        _jar.Take(Page, "n=1; SameSite=None; Secure", CookieRelation.CrossSite);
        _jar.Take(Page, "x=1; SameSite=None", CookieRelation.SameSite);
        _jar.Take(Page, "p=1", CookieRelation.CrossSiteSubmission);
        _jar.Take(Page, "g=1; SameSite=Strict", CookieRelation.CrossSiteNavigation);

        Assert.Equal("n=1; p=1; g=1", _jar.HeaderFor(Page, CookieRelation.SameSite));
    }

    [Theory]
    [InlineData(null, null, NetworkDestination.Document, "GET", (int)CookieRelation.SameSite)]
    [InlineData("https://a.example.com/", null, NetworkDestination.Image, "GET", (int)CookieRelation.SameSite)]
    [InlineData("http://www.example.com/", null, NetworkDestination.Image, "GET", (int)CookieRelation.CrossSite)]
    [InlineData("https://other.com/", null, NetworkDestination.Image, "GET", (int)CookieRelation.CrossSite)]
    [InlineData("https://other.com/", null, NetworkDestination.Frame, "GET", (int)CookieRelation.CrossSite)]
    [InlineData("https://other.com/", null, NetworkDestination.Document, "GET", (int)CookieRelation.CrossSiteNavigation)]
    [InlineData("https://other.com/", null, NetworkDestination.Document, "POST", (int)CookieRelation.CrossSiteSubmission)]
    [InlineData("https://a.example.com/", null, NetworkDestination.Document, "POST", (int)CookieRelation.SameSite)]
    [InlineData("https://a.example.com/", "https://other.com/", NetworkDestination.Fetch, "GET", (int)CookieRelation.CrossSite)]
    [InlineData("https://a.example.com/", "https://other.com/", NetworkDestination.Document, "GET", (int)CookieRelation.SameSite)]
    [InlineData("file:///x.html", null, NetworkDestination.Style, "GET", (int)CookieRelation.CrossSite)]
    public void A_request_stands_to_its_site_by_who_asks(
        string? page,
        string? topLevel,
        NetworkDestination destination,
        string method,
        int expected
    )
    {
        var request = new NetworkRequest
        {
            Address = Page,
            Destination = destination,
            Initiator = page is null ? null : new(WebOrigin.Of(page), WebOrigin.Of(topLevel ?? page), false),
        };

        Assert.Equal((CookieRelation)expected, CookieJar.RelationOf(request, WebOrigin.Of(Page), method));
    }

    [Fact]
    public void A_full_site_loses_its_ended_cookies_and_then_the_least_used()
    {
        var jar = new CookieJar(_clock, maxPerSite: 3);
        foreach (string set in new[] { "a=1; Path=/a", "b=1; Path=/b", "c=1; Path=/c; Max-Age=5" })
        {
            jar.Take("https://example.com/", set, CookieRelation.SameSite);
            _clock.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Equal("a=1", jar.HeaderFor("https://example.com/a", CookieRelation.SameSite));
        _clock.Advance(TimeSpan.FromSeconds(9));

        jar.Take("https://x.example.com/", "d=1; Path=/d; Domain=example.com", CookieRelation.SameSite);
        Assert.Equal("b=1", Peek("b"));
        jar.Take("https://example.com/", "e=1; Path=/e", CookieRelation.SameSite);

        Assert.Null(Peek("a"));
        Assert.Equal(("b=1", "d=1", "e=1"), (Peek("b"), Peek("d"), Peek("e")));

        string? Peek(string name) => jar.HeaderFor($"https://example.com/{name}", CookieRelation.SameSite);
    }

    [Fact]
    public void An_http_page_cannot_push_secure_cookies_out()
    {
        var jar = new CookieJar(_clock, maxPerSite: 2);
        jar.Take("https://example.com/", "a=1; Secure", CookieRelation.SameSite);
        jar.Take("https://example.com/", "b=1; Secure", CookieRelation.SameSite);
        _clock.Advance(TimeSpan.FromSeconds(1));

        jar.Take("http://example.com/", "c=1", CookieRelation.SameSite);

        Assert.Equal("a=1; b=1", jar.HeaderFor("https://example.com/", CookieRelation.SameSite));
    }

    [Fact]
    public void A_full_jar_loses_the_least_used_of_all_sites()
    {
        var jar = new CookieJar(_clock, maxCount: 3);
        foreach (string site in new[] { "a", "b", "c", "d" })
        {
            jar.Take($"https://{site}.com/", "x=1; Max-Age=60", CookieRelation.SameSite);
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(["b.com", "c.com", "d.com"], jar.Export().Select(cookie => cookie.Domain));
    }

    [Theory]
    [InlineData(17, 180)]
    [InlineData(3000, 1)]
    public void Many_sites_in_one_page_do_not_push_out_what_signs_the_user_in(int sites, int cookies)
    {
        _jar.Take("https://bank.com/", "a=1; Secure; HttpOnly", CookieRelation.SameSite);
        _jar.Take("https://bank.com/", "b=1; Secure; HttpOnly", CookieRelation.CrossSiteNavigation);
        Assert.Equal("a=1; b=1", _jar.HeaderFor("https://bank.com/", CookieRelation.SameSite));

        for (int site = 0; site < sites; site++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            for (int i = 0; i < cookies; i++)
                _jar.Take($"https://evil{site}.github.io/", $"c{i}=1; Secure; SameSite=None", CookieRelation.CrossSite);
        }

        Assert.Equal("a=1; b=1", _jar.HeaderFor("https://bank.com/", CookieRelation.SameSite));
    }

    [Fact]
    public void One_site_with_many_cookies_loses_its_own()
    {
        var jar = new CookieJar(_clock, maxCount: 4);
        jar.Take("https://bank.com/", "a=1", CookieRelation.SameSite);
        _clock.Advance(TimeSpan.FromSeconds(1));
        foreach (string name in new[] { "b", "c", "d", "e" })
            jar.Take("https://shop.com/", $"{name}=1", CookieRelation.SameSite);

        Assert.Equal("a=1", jar.HeaderFor("https://bank.com/", CookieRelation.SameSite));
        Assert.Equal("c=1; d=1; e=1", jar.HeaderFor("https://shop.com/", CookieRelation.SameSite));
    }

    [Fact]
    public void Only_cookies_with_an_expiry_are_saved_and_come_back()
    {
        After("session=1");
        After("a=1; Path=/; Domain=example.com; Max-Age=60; Secure; HttpOnly; SameSite=Strict");
        After("short=1; Max-Age=5");
        _clock.Advance(TimeSpan.FromSeconds(10));

        WebCookie saved = Assert.Single(_jar.Export());
        Assert.Equal(
            new WebCookie("a", "1", "example.com", false, "/", At(60), At(0), At(0), true, true, CookieSameSite.Strict),
            saved
        );

        var other = new CookieJar(_clock);
        other.Import([saved]);
        Assert.Equal("a=1", other.HeaderFor("https://sub.example.com/", CookieRelation.SameSite));
        Assert.Null(other.HeaderFor("https://sub.example.com/", CookieRelation.CrossSite));
        _clock.Advance(TimeSpan.FromSeconds(50));
        Assert.Null(other.HeaderFor("https://sub.example.com/", CookieRelation.SameSite));
    }

    [Fact]
    public void A_cookie_of_an_address_with_a_semicolon_is_saved_too()
    {
        _jar.Take("https://example.com/app;v=1/page", "a=1; Max-Age=60", CookieRelation.SameSite);
        var other = new CookieJar(_clock);
        other.Import(_jar.Export());
        Assert.Equal("/app;v=1", Assert.Single(other.Export()).Path);
        Assert.Equal("a=1", other.HeaderFor("https://example.com/app;v=1/next", CookieRelation.SameSite));
    }

    [Fact]
    public void A_damaged_saved_cookie_is_left_out()
    {
        var good = new WebCookie("a", "1", "example.com", false, "/", At(60), At(0), At(0), true, false, CookieSameSite.Lax);

        _jar.Import([
            null!,
            good with
            {
                Name = null!,
            },
            good with
            {
                SameSite = (CookieSameSite)7,
            },
            good with
            {
                Domain = "com",
            },
            good with
            {
                Domain = "Example.com",
            },
            good with
            {
                Domain = "example.com/x",
            },
            good with
            {
                Domain = "",
            },
            good with
            {
                Path = "x",
            },
            good with
            {
                Path = "",
            },
            good with
            {
                Expires = null,
            },
            good with
            {
                Expires = At(-1),
            },
            good with
            {
                Name = "a=b",
            },
            good with
            {
                Name = "",
                Value = "",
            },
            good with
            {
                Value = "1; b=2",
            },
            good with
            {
                Value = "1\r\nX: y",
            },
            good with
            {
                Value = new string('x', 4096),
            },
            good with
            {
                SameSite = CookieSameSite.None,
                IsSecure = false,
            },
            good with
            {
                Name = "__Host-a",
            },
        ]);
        Assert.Empty(_jar.Export());

        _jar.Import([good with { Expires = DateTimeOffset.MaxValue, Created = At(5), LastUsed = At(5) }]);
        Assert.Equal(good with { Expires = At(34_560_000) }, Assert.Single(_jar.Export()));
    }

    [Fact]
    public async Task Threads_share_a_jar()
    {
        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(worker =>
                    Task.Run(() =>
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            _jar.Take($"https://site{i % 5}.com/", $"w{worker}=1; Max-Age=60", CookieRelation.SameSite);
                            _jar.HeaderFor($"https://site{i % 5}.com/", CookieRelation.SameSite);
                            _jar.Export();
                        }
                    })
                )
        );

        Assert.Equal(40, _jar.Export().Count);
    }

    private static DateTimeOffset At(int seconds) => new DateTimeOffset(2026, 10, 16, 0, 0, 0, TimeSpan.Zero).AddSeconds(seconds);

    private string? After(string set)
    {
        _jar.Take(Page, set, CookieRelation.SameSite);
        return _jar.HeaderFor(Page, CookieRelation.SameSite);
    }

    [Theory]
    [InlineData("https://www.shop.com/", "https://shop.com/", false, "lax=1; none=1")]
    [InlineData("https://www.shop.com/", "https://news.com/", false, "none=1")]
    [InlineData("https://www.shop.com/", "https://shop.com/", true, "none=1")]
    public void A_script_in_a_frame_of_another_site_has_only_cookies_for_all_sites(
        string address,
        string top,
        bool isBelowOther,
        string expected
    )
    {
        NetworkInitiator own = PageSites.Page(address);
        _jar.SetScriptCookie(address, own, "lax=1");
        _jar.SetScriptCookie(address, own, "none=1; SameSite=None; Secure");
        var frame = new NetworkInitiator(WebOrigin.Of(address), WebOrigin.Of(top), false) { IsBelowOtherSite = isBelowOther };

        Assert.Equal(expected, _jar.GetScriptCookies(address, frame));

        _jar.SetScriptCookie(address, frame, "new=1");
        bool isOwn = expected.StartsWith("lax", StringComparison.Ordinal);
        Assert.Equal(isOwn ? "lax=1; none=1; new=1" : "lax=1; none=1", _jar.GetScriptCookies(address, own));
    }
}
