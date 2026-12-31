using System.Net;
using System.Text;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public class RemoteEndpointTests
{
    [Fact]
    public void Constructor_RejectsAnEmptyHostAndAPortOutsideTheRange()
    {
        Assert.Throws<ArgumentException>(() => new RemoteEndpoint("", 22));
        Assert.Throws<ArgumentNullException>(() => new RemoteEndpoint(null!, 22));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RemoteEndpoint("example.org", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RemoteEndpoint("example.org", 65536));

        var lowest = new RemoteEndpoint("example.org", 1);
        Assert.Equal("example.org", lowest.Host);
        Assert.Equal(1, lowest.Port);

        var highest = new RemoteEndpoint("example.org", 65535);
        Assert.Equal("example.org", highest.Host);
        Assert.Equal(65535, highest.Port);
    }

    // A host with one of these would be a second host to a known_hosts file, a second header to a proxy, an option or a
    // command to a program, or a different host to the eye.
    [Theory]
    [InlineData("listed", "'`\"$\\;&<>|(){},*?!#@/")]
    [InlineData("white space", " \t\r\n\v\f\u0085\u00A0\u1680\u2003\u2028\u2029\u202F\u205F\u3000")]
    [InlineData("control characters", "\0\u0001\u0007\u0008\u001B\u007F\u0080\u009B\u009F")]
    [InlineData(
        "invisible characters",
        "\u061C\u200B\u200C\u200D\u200E\u200F\u202A\u202B\u202C\u202D\u202E\u2060\u2066\u2067\u2068\u2069\uFEFF"
    )]
    // A lookup drops these, and finds the host of the name without them, for which known_hosts may have another key.
    [InlineData(
        "what shows nothing",
        "\u00AD\u034F\u180B\u180C\u180D\u180E\u180F\u2061\u2062\u2063\u2064\uFE00\uFE07\uFE0E\uFE0F"
            + "\U0001BCA0\U0001BCA1\U0001BCA2\U0001BCA3\U000E0000\U000E0001\U000E0061\U000E007F\U000E0100\U000E01EF\U000E0FFF"
    )]
    [InlineData("only in an IPv6 literal", ":[]%")]
    public void Constructor_RefusesEachOfTheseCharactersInAName(string kind, string characters)
    {
        var accepted = new List<string>();
        foreach (Rune refused in characters.EnumerateRunes())
        {
            foreach (
                string host in new[] { $"{refused}", $"{refused}example.org", $"exam{refused}ple.org", $"example.org{refused}" }
            )
            {
                if (Record.Exception(() => new RemoteEndpoint(host, 22)) is not ArgumentException { ParamName: "Host" })
                {
                    accepted.Add($"{kind}: U+{refused.Value:X4} at {host.IndexOf($"{refused}", StringComparison.Ordinal)}");
                }
            }
        }

        Assert.True(accepted.Count == 0, string.Join("; ", accepted));
    }

    [Fact]
    public void Constructor_TakesTheNeighboursOfTheCharactersThatShowNothing()
    {
        const string Neighbours = "\u00AC\u00AE\u034E\u0350\u180A\u1810\uFDFF\uFE10\U0001BC9F\U0001BCA4\U000DFFFD\U000E1000";
        foreach (Rune taken in Neighbours.EnumerateRunes())
        {
            string host = $"exam{taken}ple.org";
            Assert.Equal(host, new RemoteEndpoint(host, 22).Host);
        }
    }

    // A SOCKS5 request carries a name of 255 bytes at most, and a character may take several of them.
    [Fact]
    public void Constructor_CountsTheBytesOfTheHost()
    {
        Assert.Equal(255, new RemoteEndpoint(new string('a', 255), 22).Host.Length);
        Assert.Equal(128, new RemoteEndpoint(new string('é', 127) + "a", 22).Host.Length);

        Assert.Throws<ArgumentException>(() => new RemoteEndpoint(new string('a', 256), 22));
        Assert.Throws<ArgumentException>(() => new RemoteEndpoint(new string('é', 128), 22));
    }

    // A program would read the first two as options. The others are taken for an IPv6 literal by a careless check, or, as a
    // literal with a port or with anything at all in its zone is, by IPAddress.TryParse.
    [Theory]
    [InlineData("-oProxyCommand=x")]
    [InlineData("-")]
    [InlineData("[::1]:22")]
    [InlineData("[::1]:")]
    [InlineData("[::1")]
    [InlineData("::1]")]
    [InlineData("[[::1]]")]
    [InlineData("[::1][::1]")]
    [InlineData("[]")]
    [InlineData("[192.0.2.1]")]
    [InlineData("[example.org]")]
    [InlineData("example.org:22")]
    [InlineData("192.0.2.1:22")]
    [InlineData("1::2::3")]
    [InlineData("12345::")]
    [InlineData("192.0.2.1%1")]
    [InlineData("example.org%eth0")]
    [InlineData("fe80::1%")]
    [InlineData("[fe80::1%]")]
    [InlineData("fe80::1%a%b")]
    [InlineData("fe80::1%a:b")]
    [InlineData("fe80::1%a]")]
    [InlineData("fe80::1%a b")]
    [InlineData("fe80::1%a,*")]
    public void Constructor_RefusesAHostThatIsNoNameAndNoLiteral(string host) =>
        Assert.Equal("Host", Assert.Throws<ArgumentException>(() => new RemoteEndpoint(host, 22)).ParamName);

    [Theory]
    [InlineData("example.org")]
    [InlineData("example.org.")]
    [InlineData("EXAMPLE.org")]
    [InlineData("a-b_c.example")]
    [InlineData("例え.テスト")]
    [InlineData("xn--r8jz45g.xn--zckzah")]
    public void Address_IsNullForAName(string host)
    {
        var endpoint = new RemoteEndpoint(host, 22);

        Assert.Equal(host, endpoint.Host);
        Assert.Null(endpoint.Address);
        Assert.Equal(host + ":22", endpoint.ToString());
    }

    [Theory]
    [InlineData("192.0.2.1", "192.0.2.1", "192.0.2.1:22")]
    [InlineData("127.1", "127.0.0.1", "127.1:22")]
    [InlineData("::1", "::1", "[::1]:22")]
    [InlineData("[::1]", "::1", "[::1]:22")]
    [InlineData("::", "::", "[::]:22")]
    [InlineData("2001:DB8:0:0::1", "2001:db8::1", "[2001:DB8:0:0::1]:22")]
    [InlineData("[2001:db8::1]", "2001:db8::1", "[2001:db8::1]:22")]
    [InlineData("::ffff:192.0.2.1", "::ffff:192.0.2.1", "[::ffff:192.0.2.1]:22")]
    [InlineData("fe80::1%7", "fe80::1%7", "[fe80::1%7]:22")]
    [InlineData("[fe80::1%7]", "fe80::1%7", "[fe80::1%7]:22")]
    public void Address_IsTheLiteralWithoutItsBrackets(string host, string address, string text)
    {
        var endpoint = new RemoteEndpoint(host, 22);

        Assert.Equal(IPAddress.Parse(address), endpoint.Address);
        Assert.Equal(text, endpoint.ToString());
    }

    // Uri.Host has the brackets and a person types none: whoever compares endpoints or keeps something by one has a host once.
    [Theory]
    [InlineData("[::1]", "::1")]
    [InlineData("[2001:DB8::1]", "2001:DB8::1")]
    [InlineData("[fe80::1%eth0]", "fe80::1%eth0")]
    public void An_address_with_and_without_brackets_is_one_endpoint(string inBrackets, string bare)
    {
        var first = new RemoteEndpoint(inBrackets, 22);
        var second = new RemoteEndpoint(bare, 22);

        Assert.Equal(bare, first.Host);
        Assert.Equal(second, first);
        Assert.Equal(second.GetHashCode(), first.GetHashCode());
        Assert.Equal(second.ToString(), first.ToString());
        Assert.Equal($"[{bare}]:22", first.ToString());
        Assert.True(new Dictionary<RemoteEndpoint, int> { [first] = 1 }.ContainsKey(second));
    }

    // The zone is the name of an interface, which this system need not have.
    [Fact]
    public void Address_IsThereForALiteralWithANamedZone()
    {
        var endpoint = new RemoteEndpoint("fe80::1%no-such-interface", 22);

        Assert.NotNull(endpoint.Address);
        Assert.Equal("[fe80::1%no-such-interface]:22", endpoint.ToString());
    }

    // An init accessor would let a with expression put in a host that the constructor refuses.
    [Fact]
    public void HostAndPort_CannotBeSetAfterTheyWereChecked()
    {
        Assert.False(typeof(RemoteEndpoint).GetProperty(nameof(RemoteEndpoint.Host))!.CanWrite);
        Assert.False(typeof(RemoteEndpoint).GetProperty(nameof(RemoteEndpoint.Port))!.CanWrite);
    }

    [Fact]
    public void ToString_PutsAnIpv6LiteralInBrackets()
    {
        Assert.Equal("example.org:22", new RemoteEndpoint("example.org", 22).ToString());
        Assert.Equal("192.0.2.1:22", new RemoteEndpoint("192.0.2.1", 22).ToString());
        Assert.Equal("[::1]:22", new RemoteEndpoint("::1", 22).ToString());
    }

    [Fact]
    public void ToString_PutsOnePairOfBracketsAroundAHostGivenInBrackets()
    {
        Assert.Equal("[::1]:22", new RemoteEndpoint("[::1]", 22).ToString());
    }

    [Fact]
    public void Endpoints_WithTheSameHostAndPortAreEqual()
    {
        var first = new RemoteEndpoint("example.org", 22);
        var second = new RemoteEndpoint("example.org", 22);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, new RemoteEndpoint("example.org", 23));
        Assert.NotEqual(first, new RemoteEndpoint("example.net", 22));
    }
}
