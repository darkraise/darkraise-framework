using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

public sealed class HttpConnectRouteAnswerTests
{
    private static readonly RemoteEndpoint Proxy = new("proxy.example", 3128);
    private static readonly RemoteEndpoint Target = new("host.example", 22);

    // What a server that speaks first puts right behind the proxy's answer.
    private static readonly byte[] Tunnel = "SSH-2.0-x\r\n"u8.ToArray();

    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\n\r\n")]
    [InlineData("HTTP/1.0 200 Connection established\r\n\r\n")]
    [InlineData("HTTP/1.1 200\r\n\r\n")]
    [InlineData("HTTP/1.1 200 \r\n\r\n")]
    [InlineData("HTTP/1.1 299 Fine\r\nProxy-Agent: x\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 11\r\nTransfer-Encoding: chunked\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\n\n")]
    [InlineData("HTTP/1.1 200 OK\nProxy-Agent: x\n\r\n")]
    [InlineData("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 200 OK\r\n\r\n")]
    [InlineData(
        "HTTP/1.1 102 Processing\r\nA: b\r\n\r\nHTTP/1.1 103 Early Hints\r\nLink: x\r\n\r\nHTTP/1.1 201 Created\r\nA: b\r\n\r\n"
    )]
    public void An_answer_of_2xx_is_taken_to_its_empty_line_and_no_further(string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        byte[] received = [.. bytes, .. Tunnel];

        using (HttpConnectRouteAnswer whole = Answer())
        {
            Assert.Equal(bytes.Length, whole.Take(received));
            Assert.Equal(0, whole.Wanted);
            Assert.Equal(0, whole.Take(Tunnel));
        }

        using (HttpConnectRouteAnswer single = Answer())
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
            using HttpConnectRouteAnswer halves = Answer();
            Assert.Equal(cut, halves.Take(received.AsSpan(0, cut)));
            Assert.InRange(halves.Wanted, 1, bytes.Length - cut);
            Assert.Equal(bytes.Length - cut, halves.Take(received.AsSpan(cut)));
            Assert.Equal(0, halves.Wanted);
        }
    }

    // The fields behind the status line are not waited for: the refusal is known without them. It may pass when the proxy says
    // with 5xx that it could not do what it was asked for.
    [Theory]
    [InlineData("HTTP/1.1 403 Forbidden\n", "HTTP/1.1 403 Forbidden", false)]
    [InlineData("HTTP/1.1 499 x\r\n", "HTTP/1.1 499 x", false)]
    [InlineData("HTTP/1.1 500 Internal Server Error\r\n", "HTTP/1.1 500 Internal Server Error", true)]
    [InlineData("HTTP/1.0 502\r\n", "HTTP/1.0 502", true)]
    [InlineData("HTTP/1.1 599 x\r\n", "HTTP/1.1 599 x", true)]
    [InlineData("HTTP/1.1 600 x\r\n", "HTTP/1.1 600 x", false)]
    [InlineData("HTTP/1.1 301 Moved Permanently\r\n", "HTTP/1.1 301 Moved Permanently", false)]
    [InlineData("HTTP/1.1 300 Multiple Choices\r\n", "HTTP/1.1 300 Multiple Choices", false)]
    [InlineData("HTTP/1.1 099 Early\r\n", "HTTP/1.1 099 Early", false)]
    [InlineData("HTTP/1.1 999 Busy\r\n", "HTTP/1.1 999 Busy", false)]
    [InlineData("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 503 Service Unavailable\r\n", "HTTP/1.1 503 Service Unavailable", true)]
    public void Any_other_status_is_a_refusal_that_quotes_the_status_line(string text, string statusLine, bool isTransient)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        foreach (int chunk in new[] { 1, bytes.Length })
        {
            using HttpConnectRouteAnswer answer = Answer();

            var refusal = Assert.Throws<RemoteConnectionException>(() => Feed(answer, bytes, chunk));

            Assert.Equal(RemotePhase.ProxyHandshake, refusal.Phase);
            Assert.Equal(isTransient, refusal.IsTransient);
            AssertQuotes(refusal, isTransient ? Target : Proxy, statusLine);
        }
    }

    // An application asks for another password after this one, and after no other refusal.
    [Fact]
    public void A_login_that_the_proxy_does_not_take_is_told_from_other_refusals()
    {
        const string StatusLine = "HTTP/1.1 407 Proxy Authentication Required";
        byte[] bytes = Encoding.ASCII.GetBytes(StatusLine + "\r\n");
        foreach (int chunk in new[] { 1, bytes.Length })
        {
            using HttpConnectRouteAnswer answer = Answer();

            AssertQuotes(Assert.Throws<RemoteAuthenticationException>(() => Feed(answer, bytes, chunk)), Proxy, StatusLine);
        }
    }

    [Fact]
    public void The_proxys_words_are_escaped_and_cut_in_a_refusal()
    {
        byte[] drawn = [.. "HTTP/1.1 403 "u8, 0x1B, .. "[2Jno\rway"u8, .. "\r\n"u8];
        using HttpConnectRouteAnswer first = Answer();
        var refusal = Assert.Throws<RemoteConnectionException>(() => first.Take(drawn));
        Assert.Contains(@"HTTP/1.1 403 \u001B[2Jno\rway.", refusal.Message, StringComparison.Ordinal);

        byte[] endless = Encoding.ASCII.GetBytes("HTTP/1.1 403 " + new string('n', 5_000) + "\r\n");
        using HttpConnectRouteAnswer second = Answer();
        refusal = Assert.Throws<RemoteConnectionException>(() => second.Take(endless));
        Assert.InRange(refusal.Message.Length, 256, 500);
    }

    // Each row ends at the byte that no HTTP/1.x answer has at its place: a peer that does not speak HTTP may never end the
    // line.
    [Fact]
    public void An_answer_that_is_not_HTTP_breaks_the_protocol_at_its_first_wrong_byte()
    {
        string[] answers =
        [
            "S",
            "\u0005",
            "\u0015",
            "h",
            "\r",
            "\n",
            "HTTP/2",
            "HTTP/1.x",
            "HTTP/1.1\r",
            "HTTP/1.1\t",
            "HTTP/1.1  ",
            "HTTP/1.1 2 ",
            "HTTP/1.1 20\r",
            "HTTP/1.1 20\n",
            "HTTP/1.1 2000",
            "HTTP/1.1 200\t",
            "HTTP/1.1 100 Continue\r\n\r\n\r",
            "HTTP/1.1 100 Continue\r\n\r\nS",
        ];
        var wrong = new List<string>();
        foreach (string text in answers)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            using HttpConnectRouteAnswer answer = Answer();
            int taken = 0;
            Exception? failure = Record.Exception(() =>
            {
                for (; taken < bytes.Length; taken++)
                {
                    answer.Take(bytes.AsSpan(taken, 1));
                }
            });
            if (failure is not RemoteProtocolException { Limit: null } || taken != bytes.Length - 1)
            {
                wrong.Add($"{Convert.ToHexString(bytes)}: {failure?.GetType().Name ?? "accepted"} at byte {taken}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void An_answer_of_the_longest_length_is_taken_and_one_byte_more_is_not()
    {
        byte[] bytes = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 200 OK\r\nA: b\r\n\r\n");
        using (HttpConnectRouteAnswer fits = Answer(bytes.Length))
        {
            Assert.Equal(bytes.Length, fits.Take(bytes));
            Assert.Equal(0, fits.Wanted);
        }

        using HttpConnectRouteAnswer tooLong = Answer(bytes.Length - 1);
        var breach = Assert.Throws<RemoteProtocolException>(() => tooLong.Take(bytes));
        Assert.Equal(nameof(RemoteLimits.MaxProxyResponseLength), breach.Limit);
        Assert.Equal(Proxy, breach.Endpoint);
    }

    // Interim answers count together, else a proxy could send them for ever.
    [Theory]
    [InlineData("HTTP/1.1 200 ", "a")]
    [InlineData("HTTP/1.1 200 OK\r\n", "a")]
    [InlineData("HTTP/1.1 200 OK\r\n", "A: b\r\n")]
    [InlineData("", "HTTP/1.1 100 Continue\r\n\r\n")]
    public void An_answer_without_end_stops_at_the_limit(string start, string repeated)
    {
        const int limit = 16 * 1024;
        byte[] bytes = Encoding.ASCII.GetBytes(start + string.Concat(Enumerable.Repeat(repeated, 40 * 1024)));
        var requested = new List<long>();
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            using HttpConnectRouteAnswer answer = Answer(limit);
            int taken = 0;
            var breach = Assert.Throws<RemoteProtocolException>(() =>
            {
                while (taken < bytes.Length)
                {
                    taken += answer.Take(bytes.AsSpan(taken, 1));
                }
            });

            Assert.Equal(nameof(RemoteLimits.MaxProxyResponseLength), breach.Limit);
            // The byte that would pass the limit is never asked for.
            Assert.Equal(limit - 1, taken);
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        Assert.NotEmpty(requested);
        Assert.All(requested, length => Assert.InRange(length, 1, limit));
    }

    private static HttpConnectRouteAnswer Answer(int limit = 16 * 1024) =>
        new(Proxy, Target, new RemoteLimits { MaxProxyResponseLength = limit });

    private static void AssertQuotes(RemoteException refusal, RemoteEndpoint about, string statusLine)
    {
        Assert.Equal(about, refusal.Endpoint);
        Assert.EndsWith(": " + statusLine + ".", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("proxy.example:3128", refusal.Message, StringComparison.Ordinal);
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
