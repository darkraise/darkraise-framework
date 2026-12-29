namespace Darkraise.Tests.Web.Bindings;

// URL and URLSearchParams. Each answer is Chrome 150's.
[Trait("Category", "Webview")]
public sealed class UrlTests
{
    [Theory]
    [InlineData("https://user:pa@ex.com:8080/a/b?x=1#h", null, "https://user:pa@ex.com:8080/a/b?x=1#h")]
    [InlineData("../c?y", "https://ex.com/a/b/c?x#z", "https://ex.com/a/c?y")]
    [InlineData("//o.com/x", "https://u:p@ex.com:99/a?q#f", "https://o.com/x")]
    [InlineData("?q=2", "https://ex.com:99/a/b?x#z", "https://ex.com:99/a/b?q=2")]
    [InlineData("#n", "https://ex.com/a?x#z", "https://ex.com/a?x#n")]
    [InlineData("", "https://ex.com/a?x#z", "https://ex.com/a?x")]
    [InlineData("/r", "http://ex.com:81/a", "http://ex.com:81/r")]
    [InlineData("/c:/x", "https://ex.com/a/", "https://ex.com/c:/x")]
    [InlineData("#x", "mailto:a@b", "mailto:a@b#x")]
    [InlineData("a", "file:///c:/d/e", "file:///c:/d/a")]
    [InlineData("https:foo", "https://ex.com/a/b", "https://ex.com/a/foo")]
    [InlineData("https:/x", "https://ex.com/a/b", "https://ex.com/x")]
    [InlineData("https:?q", "https://ex.com/a/b", "https://ex.com/a/b?q")]
    [InlineData("https:foo", "http://ex.com/a/b", "https://foo/")]
    [InlineData("c|/x", "https://ex.com/a/", "https://ex.com/a/c%7C/x")]
    [InlineData("\\\\\\\\x\\\\y", "https://ex.com/a", "https://x/y")]
    [InlineData("a b", "https://ex.com/é/", "https://ex.com/%C3%A9/a%20b")]
    [InlineData("x", "foo://h/p/q", "foo://h/p/x")]
    [InlineData("/x", "foo://h/p/q", "foo://h/x")]
    [InlineData("//z/w", "foo://h/p/q", "foo://z/w")]
    [InlineData("x?a\\\\b", "foo://h/p/q", "foo://h/p/x?a\\b")]
    public void An_address_is_read_from_its_base(string text, string? basis, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, page.Eval($"new URL('{text}'{(basis is null ? "" : $", '{basis}'")})"));
    }

    [Theory]
    [InlineData("protocol", "http", "http://ex.com/p")]
    [InlineData("port", "99", "https://ex.com:99/p")]
    [InlineData("hostname", "q.r", "https://q.r/p")]
    [InlineData("pathname", "é/x", "https://ex.com/%C3%A9/x")]
    [InlineData("username", "me", "https://me@ex.com/p")]
    [InlineData("password", "s:c", "https://:s%3Ac@ex.com/p")]
    [InlineData("hash", "a b", "https://ex.com/p#a%20b")]
    [InlineData("port", "443", "https://ex.com/p")]
    [InlineData("host", "h:5", "https://h:5/p")]
    [InlineData("protocol", "foo", "https://ex.com/p")]
    [InlineData("search", "a b\\'", "https://ex.com/p?a%20b%27")]
    public void A_part_is_set(string part, string value, string expected)
    {
        using Scripted.Page page = Scripted.Open("", "const u = new URL('https://ex.com/p');");
        Assert.Equal(expected, page.Eval($"(u.{part} = '{value}', u.href)"));
    }

    [Fact]
    public void What_is_no_address_is_refused()
    {
        using Scripted.Page page = Scripted.Open("", "const u = new URL('https://u:p@ex.com:8080/a/b?x=1&y=2#h');");
        Assert.Equal("TypeError: Failed to construct 'URL': 1 argument required, but only 0 present.", page.Throws("new URL()"));
        Assert.Equal("TypeError: Failed to construct 'URL': Invalid URL", page.Throws("new URL('x')"));
        Assert.Equal("TypeError: Failed to construct 'URL': Invalid URL", page.Throws("new URL('x', 'mailto:a@b')"));
        Assert.Equal("TypeError: Failed to construct 'URL': Invalid base URL", page.Throws("new URL('x', null)"));
        Assert.Equal("TypeError: Failed to set the 'href' property on 'URL': Invalid URL", page.Throws("u.href = 'zz'"));
        Assert.Equal(
            "false true true null http://a/x",
            page.Eval(
                "[URL.canParse('x'), URL.canParse('x', 'http://a'), URL.canParse('http://a'), URL.parse('x') === null ? 'null' : 1, URL.parse('x', 'http://a').href].join(' ')"
            )
        );
        Assert.Equal(
            "{\"u\":\"https://u:p@ex.com:8080/a/b?x=1&y=2#h\"} [object URL] https://ex.com:8080",
            page.Eval("[JSON.stringify({ u }), Object.prototype.toString.call(u), u.origin].join(' ')")
        );
    }

    [Fact]
    public void The_list_of_names_follows_its_address_and_changes_it()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "const u = new URL('https://e.x/a?x=1&y=2#h'), s = u.searchParams, set = (k, v) => { u[k] = v; return u.href; };"
        );
        Assert.Equal("true 1 2", page.Eval("[s === u.searchParams, s.get('x'), s.size].join(' ')"));
        Assert.Equal("null 1", page.Eval("(u.search = '?q=1', s.get('x') + ' ' + s.get('q'))"));
        Assert.Equal("https://e.x/a?q=1&%C3%A9=a+b%26#h", page.Eval("(s.append('é', 'a b&'), u)"));
        Assert.Equal("https://e.x/a#h", page.Eval("(s.delete('q'), s.delete('é'), u)"));
        Assert.Equal("v true", page.Eval("(u.href = 'http://z/?k=v', s.get('k') + ' ' + (s === u.searchParams))"));
        Assert.Equal("?k=w", page.Eval("(s.set('k', 'w'), u.search)"));
        Assert.Equal("0", page.Eval("(u.search = '', s.size)"));
        Assert.Equal("http://z/?a=%zz+b&c %zz b", page.Eval("(set('search', '?a=%zz+b&c') + ' ' + s.get('a'))"));
        Assert.Equal("http://z/?a=%25zz+b&c=&d=", page.Eval("(s.append('d', ''), u)"));
    }

    [Theory]
    [InlineData("'?a=1&b=2&&=x&c&d==e'", "a=1&b=2&=x&c=&d=%3De")]
    [InlineData("'??a'", "%3Fa=")]
    [InlineData("'a+b=c%20d%2B'", "a+b=c+d%2B")]
    [InlineData("[['a', 1], ['b', null]]", "a=1&b=null")]
    [InlineData("{ a: 1, b: [1, 2] }", "a=1&b=1%2C2")]
    [InlineData("1", "1=")]
    [InlineData("null", "null=")]
    [InlineData("undefined", "")]
    [InlineData("new Map([['k', 'v']])", "k=v")]
    [InlineData("new URLSearchParams('z=1')", "z=1")]
    [InlineData("\"*-._~!'()\"", "*-._%7E%21%27%28%29=")]
    [InlineData("'a=\\ud800'", "a=%EF%BF%BD")]
    [InlineData("'a=%ff%E4%B8'", "a=%EF%BF%BD%EF%BF%BD")]
    [InlineData("'%EF%BB%BFtest=%EF%BB%BF'", "%EF%BB%BFtest=%EF%BB%BF")]
    public void A_list_is_made_from_text_pairs_or_members(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, page.Eval($"new URLSearchParams({source})"));
    }

    [Fact]
    public void A_list_is_read_sorted_and_walked()
    {
        using Scripted.Page page = Scripted.Open("", "const q = new URLSearchParams('b=2&a=1&b=3&é=z&a=0');");
        Assert.Equal(
            "b,2|a,1|b,3|é,z|a,0 b,a,b,é,a 2,1,3,z,0",
            page.Eval("[[...q].join('|'), [...q.keys()], [...q.values()]].join(' ')")
        );
        Assert.Equal(
            "true [object URLSearchParams Iterator] 2+3 true false true",
            page.Eval(
                "[q[Symbol.iterator] === q.entries, q.entries(), q.getAll('b').join('+'), q.has('b'), q.has('b', '9'), q.has('b', undefined)].join(' ')"
            )
        );
        Assert.Equal("a=1&a=0&b=2&b=3&%C3%A9=z", page.Eval("(q.sort(), q)"));
        Assert.Equal("a=1&a=0&b=X&%C3%A9=z&n=N", page.Eval("(q.set('b', 'X'), q.set('n', 'N'), q)"));
        Assert.Equal("a=1&b=X&%C3%A9=z&n=N", page.Eval("(q.delete('a', '0'), q)"));
        Assert.Equal(
            "1a5,Xb5,zé5,Nn5",
            page.Eval(
                "(() => { const seen = []; q.forEach(function (v, k, o) { seen.push(v + k + (o === q ? this : '')); }, 5); return seen; })()"
            )
        );
        Assert.Equal(
            "a,c b=2",
            page.Eval(
                "(() => { const l = new URLSearchParams('a=1&b=2&c=3'), seen = []; for (const [k] of l) { seen.push(k); l.delete(k); } return seen + ' ' + l; })()"
            )
        );
    }

    [Fact]
    public void Refused_calls_of_a_list_throw_as_in_Chrome()
    {
        using Scripted.Page page = Scripted.Open("", "const q = new URLSearchParams();");
        const string Pairs =
            "TypeError: Failed to construct 'URLSearchParams': Failed to construct 'URLSearchParams': Sequence initializer must only contain pair elements";
        Assert.Equal(Pairs, page.Throws("new URLSearchParams([['a']])"));
        Assert.Equal(Pairs, page.Throws("new URLSearchParams([[1, 2, 3]])"));
        Assert.Equal(
            "TypeError: Failed to construct 'URLSearchParams': The provided value cannot be converted to a sequence.",
            page.Throws("new URLSearchParams([1])")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'append' on 'URLSearchParams': 2 arguments required, but only 1 present.",
            page.Throws("q.append('a')")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'forEach' on 'URLSearchParams': parameter 1 is not of type 'Function'.",
            page.Throws("q.forEach(1)")
        );
        Assert.Equal("TypeError: Illegal invocation", page.Throws("URLSearchParams.prototype.get.call({}, 'a')"));
    }

    [Theory]
    [InlineData("foo://h/a", "host", ":80", "foo://h/a")]
    [InlineData("foo:/a", "host", ":80", "foo:/a")]
    [InlineData("file://h/a", "host", ":80", "file://h/a")]
    [InlineData("file:///C:/a", "host", "localhost", "file:///C:/a")]
    [InlineData("file://h/a", "hostname", "localhost", "file:///a")]
    [InlineData("foo:/a", "pathname", "", "foo:/")]
    [InlineData("foo://h/a", "pathname", "", "foo://h")]
    public void A_part_that_would_leave_no_address_is_not_set(string url, string part, string value, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, page.Eval($"(u => (u.{part} = '{value}', u.href))(new URL('{url}'))"));
    }
}
