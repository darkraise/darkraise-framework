using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class CookieDateTests
{
    [Theory]
    [InlineData("Sun, 06 Nov 1994 08:49:37 GMT")]
    [InlineData("Sunday, 06-Nov-94 08:49:37 GMT")]
    [InlineData("Sun Nov  6 08:49:37 1994")]
    [InlineData("Sun, 06-Nov-1994 08:49:37 GMT")]
    [InlineData("1994 November 6th 8:49:37")]
    [InlineData("08:49:37 6 nov 94")]
    [InlineData("Sun, 6 NOV 1994 08:49:37 +0200")]
    [InlineData("foo:bar 06/Nov/1994/08:49:37x")]
    public void A_date_is_found_in_any_order(string text) =>
        Assert.Equal(new DateTimeOffset(1994, 11, 6, 8, 49, 37, TimeSpan.Zero), CookieDate.Parse(text));

    [Theory]
    [InlineData("1 Jan 69 00:00:00", 2069)]
    [InlineData("1 Jan 70 00:00:00", 1970)]
    [InlineData("1 Jan 1601 00:00:00", 1601)]
    [InlineData("1 Jan 9999 00:00:00", 9999)]
    public void A_year_of_two_digits_is_near(string text, int year) => Assert.Equal(year, CookieDate.Parse(text)!.Value.Year);

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("06 Nov 1994")]
    [InlineData("06 Nov 08:49:37")]
    [InlineData("06 1994 08:49:37")]
    [InlineData("Nov 1994 08:49:37")]
    [InlineData("06 Nov 1994 08:49")]
    [InlineData("06 Nov 1994 24:00:00")]
    [InlineData("06 Nov 1994 08:60:00")]
    [InlineData("06 Nov 1994 08:49:60")]
    [InlineData("06 Nov 1994 008:49:37")]
    [InlineData("06 Nov 1994 08:49x:37")]
    [InlineData("31 Feb 1994 08:49:37")]
    [InlineData("0 Nov 1994 08:49:37")]
    [InlineData("32 Nov 1994 08:49:37")]
    [InlineData("06 Nov 1600 08:49:37")]
    [InlineData("06 Nov 19941 08:49:37")]
    public void Anything_else_is_no_date(string text) => Assert.Null(CookieDate.Parse(text));
}
