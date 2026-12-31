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
    // Cyrillic letters alone that read as "apple", below a Latin domain and below their own.
    [InlineData("https://www.xn--80ak6aa92e.com/", "https://www.xn--80ak6aa92e.com/", "www.xn--80ak6aa92e.com")]
    [InlineData("https://xn--80ak6aa92e.xn--p1ai/", "https://аррӏе.рф/", "аррӏе.рф")]
    // Signs that read as the end of a host: a slash, a division, an arrow, a click of Khoisan, a stroke, a digit that is a dot.
    [InlineData(
        "https://bank.xn--comlogin-g03d.evil.test/",
        "https://bank.xn--comlogin-g03d.evil.test/",
        "bank.xn--comlogin-g03d.evil.test"
    )]
    [InlineData("https://bank.xn--comx-id9a.evil.test/", "https://bank.xn--comx-id9a.evil.test/", "bank.xn--comx-id9a.evil.test")]
    [InlineData(
        "https://xn--bankcom-login-9q9i.evil.test/",
        "https://xn--bankcom-login-9q9i.evil.test/",
        "xn--bankcom-login-9q9i.evil.test"
    )]
    // A host that only the engine reads.
    [InlineData("https://bank.example:x@a..b/x", "https://a..b/…", "a..b")]
    [InlineData("http://[2001:db8::1]:81/", "http://[2001:db8::1]:81/", "[2001:db8::1]")]
    [InlineData("file:///home/me/a%20b.html", "/home/me/a b.html", "a b.html")]
    [InlineData("about:blank", "about:blank", "")]
    public void An_address_shows_whose_it_is(string address, string shown, string host) =>
        Assert.Equal((shown, host), (DisplayText.Address(address), DisplayText.Host(address)));

    [Theory]
    [InlineData("com\u2044login")]
    [InlineData("com\u01C3login")]
    [InlineData("com\u4E3Flogin")]
    [InlineData("com\u30CElogin")]
    [InlineData("com\u0660login")]
    [InlineData("com\u3164login")]
    [InlineData("com\u0338login")]
    [InlineData("com\uFE0Flogin")]
    [InlineData("com\u200Dlogin")]
    // Latin in another dress: wide, mathematical, of phonetics.
    [InlineData("\uFF42ank")]
    [InlineData("\U0001D41Bank")]
    [InlineData("b\u0251nk")]
    public void A_name_that_holds_more_than_letters_stays_as_it_is_sent(string label)
    {
        string sent = Punycode(label);

        Assert.StartsWith("xn--", sent, StringComparison.Ordinal);
        Assert.Equal($"{sent}.evil.test", DisplayText.Host($"https://{sent}.evil.test/"));
    }

    [Theory]
    [InlineData("بنك")]
    [InlineData("प्रयोग-१")]
    [InlineData("中文网")]
    [InlineData("サーバー")]
    [InlineData("sony日本")]
    [InlineData("český-dům")]
    public void A_word_of_a_language_is_shown_as_it_is_written(string label) =>
        Assert.Equal($"{label}.evil.test", DisplayText.Host($"https://{Punycode(label)}.evil.test/"));

    // RFC 3492 without the rules of IDNA, by which IdnMapping refuses what a server may well send.
    private static string Punycode(string label)
    {
        int[] input = [.. label.EnumerateRunes().Select(rune => rune.Value)];
        var output = new System.Text.StringBuilder("xn--");
        foreach (int c in input.Where(c => c < 0x80))
            output.Append((char)c);
        int basic = output.Length - 4,
            done = basic,
            n = 0x80,
            delta = 0,
            bias = 72;
        if (basic > 0)
            output.Append('-');
        while (done < input.Length)
        {
            int next = input.Where(c => c >= n).Min();
            delta += (next - n) * (done + 1);
            n = next;
            foreach (int c in input)
            {
                if (c < n)
                    delta++;
                if (c != n)
                    continue;
                int q = delta;
                for (int k = 36; ; k += 36)
                {
                    int t = Math.Clamp(k - bias, 1, 26);
                    if (q < t)
                        break;
                    output.Append(Digit(t + (q - t) % (36 - t)));
                    q = (q - t) / (36 - t);
                }
                output.Append(Digit(q));
                int step = delta / (done == basic ? 700 : 2);
                step += step / (done + 1);
                int turns = 0;
                for (; step > 455; turns += 36)
                    step /= 35;
                bias = turns + 36 * step / (step + 38);
                (delta, done) = (0, done + 1);
            }
            (delta, n) = (delta + 1, n + 1);
        }
        return output.ToString();

        static char Digit(int value) => (char)(value < 26 ? 'a' + value : '0' + value - 26);
    }

    [Fact]
    public void A_text_of_which_nothing_is_seen_costs_little_however_long_it_is()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        string hidden = new('\u200B', 40_000_000);
        for (int i = 0; i < 1000; i++)
            Assert.Equal("", DisplayText.Line(hidden));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
    }

    [Theory]
    [InlineData("https://xn--mnchen-3ya.example/a%20b?q=1", "https://münchen.example/a%20b?q=1")]
    [InlineData("https://me:pw@a.example/a\u202Eb c", "https://a.example/a%E2%80%AEb%20c")]
    [InlineData("file:///home/me/a%20%20b.html", "/home/me/a  b.html")]
    [InlineData("file:///home/me/a%E2%80%AEb.html", "file:///home/me/a%E2%80%AEb.html")]
    public void An_address_to_edit_leads_to_the_same_place(string address, string text) =>
        Assert.Equal(text, DisplayText.Editable(address));

    [Fact]
    public void A_long_address_to_edit_is_whole()
    {
        string address = "https://site.test/long?q=" + new string('a', 60_000) + "&end=1";

        Assert.Equal(address, DisplayText.Editable(address));
        Assert.EndsWith("a…", DisplayText.Editable("https://a.example/" + new string('a', 70_000)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_host_loses_its_front()
    {
        string labels = string.Join('.', Enumerable.Repeat(new string('a', 30), 4));

        Assert.Equal(
            $"…{new string('a', 30)}.{new string('a', 30)}.evil.test",
            DisplayText.Site($"https://bank.example.{labels}.evil.test/")
        );
        Assert.Equal("evil.test", DisplayText.Site("https://evil.test/"));
        Assert.EndsWith("a.html", DisplayText.Site("file:///x/" + new string('b', 200) + "a.html"), StringComparison.Ordinal);
    }

    [Fact]
    public void An_address_of_any_length_shows_whose_it_is()
    {
        string address = "https://bank.example:x@evil.example/" + new string('a', 70_000);

        Assert.Equal("https://evil.example/" + new string('a', 491) + "…", DisplayText.Address(address));
        Assert.Equal("evil.example", DisplayText.Host(address));
    }
}
