using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class DisplayTextTests
{
    [Theory]
    [InlineData("  A\r\n\tpage  ", "A page")]
    [InlineData("invoice\u202Efdp.exe", "invoicefdp.exe")]
    [InlineData("a\u200B\u2066b\u0000c\uFEFF", "abc")]
    [InlineData("\u200D \u202E", "")]
    [InlineData("\U0001F468\u200D\U0001F469", "\U0001F468\u200D\U0001F469")]
    public void A_text_is_one_line_without_marks_that_hide_or_turn_it(string text, string line) =>
        Assert.Equal(line, DisplayText.Line(text));

    [Fact]
    public void A_long_text_is_cut_between_characters()
    {
        string line = DisplayText.Line(string.Concat(Enumerable.Repeat("\U0001F468", 400)) + "x");

        Assert.Equal(DisplayText.MaxLength + 1, line.Length);
        Assert.EndsWith("\U0001F468…", line);
    }

    [Theory]
    [InlineData("https://example.com/a%20b?q=1#x", "https://example.com/a%20b?q=1#x", "example.com")]
    [InlineData("https://example.com:8080", "https://example.com:8080", "example.com")]
    [InlineData("https://bank.example:x@evil.example/", "https://evil.example/", "evil.example")]
    // One script, and those one language writes together.
    [InlineData("https://xn--mnchen-3ya.example/", "https://münchen.example/", "münchen.example")]
    [InlineData("https://xn--e1afmkfd.example/", "https://пример.example/", "пример.example")]
    [InlineData("https://xn--r8jz45g.example/", "https://例え.example/", "例え.example")]
    // A Cyrillic letter among Latin ones: "pаypal".
    [InlineData("https://xn--pypal-4ve.example/", "https://xn--pypal-4ve.example/", "xn--pypal-4ve.example")]
    [InlineData("http://[2001:db8::1]:81/", "http://[2001:db8::1]:81/", "[2001:db8::1]")]
    [InlineData("file:///home/me/a%20b.html", "/home/me/a b.html", "a b.html")]
    [InlineData("about:blank", "about:blank", "")]
    public void An_address_shows_whose_it_is(string address, string shown, string host) =>
        Assert.Equal((shown, host), (DisplayText.Address(address), DisplayText.Host(address)));
}
