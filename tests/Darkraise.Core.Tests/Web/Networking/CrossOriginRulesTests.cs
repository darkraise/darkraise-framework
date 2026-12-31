using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class CrossOriginRulesTests
{
    [Theory]
    [InlineData("Accept", "text/html, */*;q=0.1", true)]
    [InlineData("Accept", "text/\"html", false)]
    [InlineData("Accept-Language", "de, en;q=0.5", true)]
    [InlineData("Accept-Language", "de_DE", false)]
    [InlineData("Content-Type", "TEXT/plain;charset=utf-8", true)]
    [InlineData("content-type", "application/x-www-form-urlencoded", true)]
    [InlineData("Content-Type", "multipart/form-data; boundary=x", true)]
    [InlineData("Content-Type", "application/json", false)]
    [InlineData("Content-Type", "text/plain; charset=\"utf-8\"", false)]
    [InlineData("Content-Type", "application/json, text/plain", false)]
    [InlineData("Content-Type", "text/plain, application/json", false)]
    [InlineData("Content-Type", "text/plain;a=application/json,", false)]
    [InlineData("Range", "bytes=0-99", true)]
    [InlineData("Range", "bytes=5-", true)]
    [InlineData("Range", "bytes=-5", false)]
    [InlineData("Range", "bytes=9-5", false)]
    [InlineData("X-Requested-With", "a", false)]
    [InlineData("Authorization", "a", false)]
    public void A_form_could_send_some_headers(string name, string value, bool isSafe) =>
        Assert.Equal(isSafe, CrossOriginRules.IsSafe(name, value));

    [Fact]
    public void A_long_value_is_asked_about()
    {
        Assert.True(CrossOriginRules.IsSafe("Accept", new string('a', 128)));
        Assert.False(CrossOriginRules.IsSafe("Accept", new string('a', 129)));
        Assert.Equal(
            ["accept"],
            CrossOriginRules.UnsafeNames([.. Enumerable.Repeat(new NetworkHeader("Accept", new string('a', 128)), 9)])
        );
    }

    [Theory]
    [InlineData(false, true, "*", null)]
    [InlineData(true, false, "*", null)]
    [InlineData(false, true, "https://a.example", null)]
    [InlineData(true, false, "https://a.example", null)]
    [InlineData(true, true, "https://a.example", "true")]
    [InlineData(true, false, "https://a.example", "True")]
    [InlineData(true, false, "*", "true")]
    [InlineData(false, false, "https://A.example", null)]
    [InlineData(false, false, "https://a.example, https://a.example", null)]
    [InlineData(false, false, null, null)]
    public void An_answer_is_read_where_it_says_so(bool withCredentials, bool isRead, string? origin, string? credentials)
    {
        List<NetworkHeader> headers = [];
        if (origin is not null)
            headers.Add(new("access-control-allow-origin", origin));
        if (credentials is not null)
            headers.Add(new("Access-Control-Allow-Credentials", credentials));

        Assert.Equal(isRead, CrossOriginRules.Allows("https://a.example", withCredentials, headers));
    }

    [Theory]
    [InlineData("same-origin", "https://a.example", "https://b.a.example", true)]
    [InlineData("same-origin", "https://a.example", "https://a.example", false)]
    [InlineData("same-site", "https://a.example", "https://b.a.example", false)]
    [InlineData("same-site", "http://a.example", "https://b.a.example", true)]
    [InlineData("same-site", "https://a.example", "http://b.a.example", false)]
    [InlineData("same-site", "https://a.example", "https://c.example", true)]
    [InlineData("cross-origin", "https://a.example", "https://c.example", false)]
    [InlineData("same-site, same-site", "https://a.example", "https://c.example", false)]
    public void A_server_keeps_its_files_to_its_own_site(string policy, string page, string server, bool isKept) =>
        Assert.Equal(
            isKept,
            CrossOriginRules.IsKeptFrom(
                WebOrigin.Of(page),
                WebOrigin.Of(server),
                [new NetworkHeader("Cross-Origin-Resource-Policy", policy)]
            )
        );

    [Fact]
    public void A_list_of_names_counts_whole_or_not_at_all()
    {
        Assert.Equal(["a", "B"], CrossOriginRules.ListOf([new("X", " a ,, B,")], "x")!);
        Assert.Equal(["a", "b"], CrossOriginRules.ListOf([new("X", "a"), new("X", "b")], "X")!);
        Assert.Empty(CrossOriginRules.ListOf([], "X")!);
        Assert.Null(CrossOriginRules.ListOf([new("X", "a, b c")], "X"));
    }
}
