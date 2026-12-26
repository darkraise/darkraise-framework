using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// The bytes are those of RFC 1928 sections 3 and 6 and RFC 1929 section 2.
public sealed class Socks5RouteAnswerTests
{
    private static readonly RemoteEndpoint Proxy = new("proxy.example", 1080);
    private static readonly RemoteEndpoint Target = new("host.example", 22);

    // What a server that speaks first puts right behind the proxy's answer.
    private static readonly byte[] Tunnel = "SSH-2.0-x\r\n"u8.ToArray();

    public static TheoryData<string, string> CompleteAnswers =>
        new()
        {
            { "greeting", "0500" },
            { "greeting", "0502" },
            { "login", "0100" },
            { "connect", "05000001C00002070016" },
            { "connect", "0500000420010DB80000000000000000000000070016" },
            { "connect", "050000030B6578616D706C652E6F72670016" },
            { "connect", "05000003000000" },
            { "connect", "05000003FF" + string.Concat(Enumerable.Repeat("61", 255)) + "0016" },
        };

    [Theory]
    [MemberData(nameof(CompleteAnswers))]
    public void An_answer_is_taken_to_its_last_byte_and_no_further(string question, string hex)
    {
        byte[] bytes = Convert.FromHexString(hex);
        byte[] received = [.. bytes, .. Tunnel];

        using (Socks5RouteAnswer whole = AnswerTo(question))
        {
            Assert.Equal(bytes.Length, whole.Take(received));
            Assert.Equal(0, whole.Wanted);
            Assert.Equal(0, whole.Take(Tunnel));
        }

        using (Socks5RouteAnswer single = AnswerTo(question))
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.InRange(single.Wanted, 1, bytes.Length - i);
                Assert.Equal(1, single.Take(bytes.AsSpan(i, 1)));
            }

            Assert.Equal(0, single.Wanted);
        }

        for (int cut = 1; cut < bytes.Length; cut++)
        {
            using Socks5RouteAnswer halves = AnswerTo(question);
            Assert.Equal(cut, halves.Take(received.AsSpan(0, cut)));
            Assert.InRange(halves.Wanted, 1, bytes.Length - cut);
            Assert.Equal(bytes.Length - cut, halves.Take(received.AsSpan(cut)));
            Assert.Equal(0, halves.Wanted);
        }
    }

    [Theory]
    [InlineData("0500", 0x00)]
    [InlineData("0502", 0x02)]
    public void The_greeting_is_answered_with_the_login_the_proxy_wants(string hex, byte method)
    {
        using Socks5RouteAnswer answer = AnswerTo("greeting");

        answer.Take(Convert.FromHexString(hex));

        Assert.Equal(method, answer.Method);
    }

    // Transient is what may pass: that the proxy could not reach the host, and not that it will not.
    [Theory]
    [InlineData("greeting", "0501", "0x01", false)]
    [InlineData("greeting", "0580", "0x80", false)]
    [InlineData("connect", "0501", "general SOCKS server failure", true)]
    [InlineData("connect", "0502", "connection not allowed by ruleset", false)]
    [InlineData("connect", "0503", "network unreachable", true)]
    [InlineData("connect", "0504", "host unreachable", true)]
    [InlineData("connect", "0505", "connection refused", true)]
    [InlineData("connect", "0506", "TTL expired", true)]
    [InlineData("connect", "0507", "command not supported", false)]
    [InlineData("connect", "0508", "address type not supported", false)]
    public void A_refusal_says_why_and_is_known_at_its_code(string question, string hex, string words, bool isTransient)
    {
        byte[] bytes = Convert.FromHexString(hex);
        foreach (int chunk in new[] { 1, bytes.Length })
        {
            using Socks5RouteAnswer answer = AnswerTo(question);

            var refusal = Assert.Throws<RemoteConnectionException>(() => Feed(answer, bytes, chunk));

            Assert.Equal(RemotePhase.ProxyHandshake, refusal.Phase);
            Assert.Equal(isTransient, refusal.IsTransient);
            AssertNames(refusal, isTransient ? Target : Proxy, words);
        }
    }

    // An application asks for another password after one of these, and after no other refusal.
    [Theory]
    [InlineData("greeting", "05FF", "neither")]
    [InlineData("greeting without a login", "05FF", "no credentials")]
    [InlineData("greeting without a login", "0502", "user name and a password")]
    [InlineData("login", "0101", "user name and the password")]
    [InlineData("login", "01FF", "user name and the password")]
    public void A_login_that_the_proxy_does_not_take_is_told_from_other_refusals(string question, string hex, string words)
    {
        byte[] bytes = Convert.FromHexString(hex);
        foreach (int chunk in new[] { 1, bytes.Length })
        {
            using Socks5RouteAnswer answer = AnswerTo(question);

            AssertNames(Assert.Throws<RemoteAuthenticationException>(() => Feed(answer, bytes, chunk)), Proxy, words);
        }
    }

    // A row ends where the fault shows: what would come behind it is not waited for.
    [Theory]
    [InlineData("greeting", "04", "0x04")]
    [InlineData("greeting", "48", "0x48")]
    [InlineData("login", "05", "0x05")]
    [InlineData("connect", "04", "0x04")]
    [InlineData("connect", "0509", "0x09")]
    [InlineData("connect", "05FF", "0xFF")]
    [InlineData("connect", "050001", "reserved")]
    [InlineData("connect", "0500000000", "0x00")]
    [InlineData("connect", "0500000200", "0x02")]
    [InlineData("connect", "0500000500", "0x05")]
    public void An_answer_that_is_not_SOCKS5_breaks_the_protocol(string question, string hex, string words)
    {
        byte[] bytes = Convert.FromHexString(hex);
        foreach (int chunk in new[] { 1, bytes.Length })
        {
            using Socks5RouteAnswer answer = AnswerTo(question);

            var breach = Assert.Throws<RemoteProtocolException>(() => Feed(answer, bytes, chunk));

            Assert.Equal(Proxy, breach.Endpoint);
            Assert.Null(breach.Limit);
            Assert.Contains(words, breach.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_answer_longer_than_the_limit_is_refused_before_it_is_read()
    {
        byte[] reply = Convert.FromHexString("05000001C00002070016");
        using (Socks5RouteAnswer fits = AnswerTo("connect", reply.Length))
        {
            Assert.Equal(reply.Length, fits.Take(reply));
        }

        // The fifth byte is the length of the name, 255: the whole reply would have 262 bytes.
        byte[] head = Convert.FromHexString("05000003FF");
        using Socks5RouteAnswer tooLong = AnswerTo("connect", 261);
        var requested = new List<long>();
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            var breach = Assert.Throws<RemoteProtocolException>(() => tooLong.Take(head));
            Assert.Equal(nameof(RemoteLimits.MaxProxyResponseLength), breach.Limit);
            Assert.Contains("261", breach.Message, StringComparison.Ordinal);
            Assert.Equal(Proxy, breach.Endpoint);
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.Empty(requested);
    }

    private static Socks5RouteAnswer AnswerTo(string question, int limit = 16 * 1024)
    {
        var limits = new RemoteLimits { MaxProxyResponseLength = limit };
        return question switch
        {
            "greeting" => Socks5RouteAnswer.ToGreeting(Proxy, Target, limits, offersPassword: true),
            "greeting without a login" => Socks5RouteAnswer.ToGreeting(Proxy, Target, limits, offersPassword: false),
            "login" => Socks5RouteAnswer.ToLogin(Proxy, Target, limits),
            "connect" => Socks5RouteAnswer.ToConnect(Proxy, Target, limits),
            _ => throw new ArgumentOutOfRangeException(nameof(question), question, "Unknown question."),
        };
    }

    private static void AssertNames(RemoteException refusal, RemoteEndpoint about, string words)
    {
        Assert.Equal(about, refusal.Endpoint);
        Assert.Contains(words, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("proxy.example:1080", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("host.example:22", refusal.Message, StringComparison.Ordinal);
    }

    private static void Feed(ProxyAnswer answer, byte[] bytes, int chunk)
    {
        for (int i = 0; i < bytes.Length; i += chunk)
        {
            answer.Take(bytes.AsSpan(i, Math.Min(chunk, bytes.Length - i)));
        }
    }
}
