using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class AddressTextTests
{
    private static readonly SettingsValues Defaults = new();

    [Theory]
    [InlineData("https://example.com/a?b=1#c", "https://example.com/a?b=1#c", null)]
    [InlineData("  HTTP://Example.com ", "HTTP://Example.com", null)]
    [InlineData("example.com", "https://example.com", "http://example.com")]
    [InlineData("example.com:8080/x?y", "https://example.com:8080/x?y", "http://example.com:8080/x?y")]
    [InlineData("wiki:8080", "https://wiki:8080", "http://wiki:8080")]
    [InlineData("192.168.1.1/setup", "https://192.168.1.1/setup", "http://192.168.1.1/setup")]
    [InlineData("münchen.example", "https://münchen.example", "http://münchen.example")]
    [InlineData("例え.jp", "https://例え.jp", "http://例え.jp")]
    [InlineData("example.com.", "https://example.com.", "http://example.com.")]
    // A mark that a copied text has at its start, and an address that a letter has wrapped.
    [InlineData("\u200E\uFEFFhttps://example.com/", "https://example.com/", null)]
    [InlineData("https://example.com/a\r\nb/\n\tc", "https://example.com/ab/c", null)]
    // This computer has no certificate and nobody listens on the way to it.
    [InlineData("localhost", "http://localhost", null)]
    [InlineData("localhost:3000/x", "http://localhost:3000/x", null)]
    [InlineData("app.localhost", "http://app.localhost", null)]
    [InlineData("127.0.0.1:81", "http://127.0.0.1:81", null)]
    [InlineData("[::1]:81/", "http://[::1]:81/", null)]
    [InlineData("[2001:db8::1]", "https://[2001:db8::1]", "http://[2001:db8::1]")]
    public void An_address_leads_to_a_page(string text, string address, string? fallback) =>
        Assert.Equal(new AddressTarget(AddressKind.Web, address, fallback), AddressText.Read(text, Defaults));

    [Theory]
    [InlineData("cats", "cats")]
    [InlineData("what is example.com", "what%20is%20example.com")]
    [InlineData("two\r\nlines", "two%20lines")]
    [InlineData("a&b=c#d", "a%26b%3Dc%23d")]
    [InlineData("https://", "https%3A%2F%2F")]
    [InlineData("https://a.example/b c", "https%3A%2F%2Fa.example%2Fb%20c")]
    [InlineData("javascript:alert(1)", "javascript%3Aalert%281%29")]
    [InlineData("data:text/html,x", "data%3Atext%2Fhtml%2Cx")]
    [InlineData("about:blank", "about%3Ablank")]
    [InlineData("mailto:me@example.com", "mailto%3Ame%40example.com")]
    [InlineData("me@example.com", "me%40example.com")]
    [InlineData("tel:112", "tel%3A112")]
    [InlineData("3.14", "3.14")]
    [InlineData("10:30", "10%3A30")]
    [InlineData("wiki:99999", "wiki%3A99999")]
    [InlineData("so...", "so...")]
    [InlineData(".net", ".net")]
    [InlineData("1.2.3.999", "1.2.3.999")]
    [InlineData("C:", "C%3A")]
    [InlineData("// a remark", "%2F%2F%20a%20remark")]
    [InlineData("file: how to open one", "file%3A%20how%20to%20open%20one")]
    public void All_else_is_searched_for(string text, string words) =>
        Assert.Equal(
            new AddressTarget(AddressKind.Search, "https://duckduckgo.com/?q=" + words),
            AddressText.Read(text, Defaults)
        );

    [Theory]
    [InlineData(@"C:\My pages\a b.html", @"C:\My pages\a b.html")]
    [InlineData("\"C:\\My pages\\a b.html\"", @"C:\My pages\a b.html")]
    [InlineData("c:/a.html", "c:/a.html")]
    [InlineData("file:///C:/My%20pages/a.html?x#top", @"C:\My pages\a.html")]
    [InlineData("file://C:/a.html", @"C:\a.html")]
    [InlineData("FILE://localhost/C:/a.html", @"C:\a.html")]
    public void A_path_of_this_computer_is_a_file(string text, string path) =>
        Assert.Equal(new AddressTarget(AddressKind.File, path), AddressText.Read(text, Defaults));

    // It would get the user's name with the question, and a server of searches the names of folders and people.
    [Theory]
    [InlineData(@"\\server\share\Salaries 2026\ada.html")]
    [InlineData("//server/a.html")]
    [InlineData("file://server/a.html")]
    [InlineData("file:///%5C%5Cserver/a")]
    [InlineData(@"\\?\C:\a.html")]
    public void A_file_of_another_computer_is_neither_opened_nor_searched_for(string text)
    {
        Assert.Equal(new AddressTarget(AddressKind.OtherComputer, text), AddressText.Read(text, Defaults));
        Assert.Equal(new AddressTarget(AddressKind.OtherComputer, text), AddressText.ReadPlace(text, Defaults));
    }

    [Fact]
    public void What_is_dropped_or_picked_is_never_searched_for()
    {
        Assert.Null(AddressText.ReadPlace("Salaries 2026", Defaults));
        Assert.Null(AddressText.ReadPlace("javascript:alert(1)", Defaults));
        Assert.Equal(@"C:\a b.html", AddressText.ReadPlace(@"C:\a b.html", Defaults)!.Address);
        Assert.Equal("https://a.example/", AddressText.ReadPlace("https://a.example/", Defaults)!.Address);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t ")]
    [InlineData("\u200E\u202E\0")]
    public void Nothing_leads_nowhere(string text) => Assert.Null(AddressText.Read(text, Defaults));

    [Theory]
    [InlineData(SearchEngine.DuckDuckGo, "", "https://duckduckgo.com/?q=a%20b")]
    [InlineData(SearchEngine.Google, "", "https://www.google.com/search?q=a%20b")]
    [InlineData(SearchEngine.Bing, "", "https://www.bing.com/search?q=a%20b")]
    [InlineData(SearchEngine.Custom, "https://find.example/?q=%s&l=en", "https://find.example/?q=a%20b&l=en")]
    [InlineData(SearchEngine.Custom, "javascript:%s", "https://duckduckgo.com/?q=a%20b")]
    public void The_user_picks_the_search(SearchEngine engine, string own, string address) =>
        Assert.Equal(address, AddressText.Read("a b", new SettingsValues { Search = engine, SearchAddress = own })!.Address);

    [Fact]
    public void A_long_text_is_searched_for_by_its_start_and_a_long_address_is_one()
    {
        string address = "https://example.com/" + new string('a', 60_000);

        Assert.Equal(address, AddressText.Read(address, Defaults)!.Address);
        Assert.Equal(
            "https://duckduckgo.com/?q=" + new string('x', 1500),
            AddressText.Read(new string('x', 1_000_000), Defaults)!.Address
        );
        // Not half of a character.
        Assert.EndsWith("x", AddressText.Read(new string('x', 1499) + "😀😀", Defaults)!.Address);
        Assert.Equal(AddressKind.Search, AddressText.Read(address + new string('a', 10_000), Defaults)!.Kind);
    }
}
