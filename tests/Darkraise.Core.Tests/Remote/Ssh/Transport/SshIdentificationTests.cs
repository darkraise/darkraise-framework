using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

public sealed class SshIdentificationTests
{
    // Each text ends with the identification's line end or goes on with the bytes of a first packet, which stay untouched. The
    // bytes come whole and in pieces, one byte at a time among them.
    [Fact]
    public void The_identification_is_found_whatever_stands_around_it()
    {
        (string Received, string Behind, string Line, string? LastLine)[] cases =
        [
            ("SSH-2.0-OpenSSH_9.6\r\n", "", "SSH-2.0-OpenSSH_9.6", null),
            ("SSH-2.0-dropbear_2026.94\n", "", "SSH-2.0-dropbear_2026.94", null),
            ("SSH-1.99-Cisco-1.25\n", "", "SSH-1.99-Cisco-1.25", null),
            ("SSH-2.0-x with a comment\r\n", "\0\0\0\u001c\nSSH-2.0-y\n", "SSH-2.0-x with a comment", null),
            ("SSH-2.0-\n", "\n", "SSH-2.0-", null),
            ("Welcome.\r\nBe nice.\nSSH-2.0-x\r\n", "", "SSH-2.0-x", "Be nice."),
            ("text\n\r\nSSH-2.0-x\r\n", "", "SSH-2.0-x", ""),
            ("S\nSS\r\nSSH\nssh-2.0-no\nSSH-2.0-x\n", "", "SSH-2.0-x", "ssh-2.0-no"),
            (" SSH-2.0-no\nSSH-2.0-x\n", "", "SSH-2.0-x", " SSH-2.0-no"),
            ("SSH-2.0-x\r\r\n", "", "SSH-2.0-x\r", null),
            ("SSH-2.0-\u00ff\u00fe\0\u001b\r\n", "", "SSH-2.0-\u00ff\u00fe\0\u001b", null),
        ];
        List<string> failing = [];
        for (int i = 0; i < cases.Length; i++)
        {
            byte[] received = Encoding.Latin1.GetBytes(cases[i].Received + cases[i].Behind);
            foreach (int step in new[] { 1, 2, 3, 7, received.Length })
            {
                var identification = new SshIdentification(RemoteLimits.Default, 8);
                (bool found, int taken) = Feed(identification, received, step);
                if (
                    !found
                    || taken != cases[i].Received.Length
                    || Encoding.Latin1.GetString(identification.Line.Span) != cases[i].Line
                    || identification.LastLine != cases[i].LastLine
                )
                {
                    failing.Add($"case {i} in steps of {step}");
                }
            }
        }

        Assert.True(failing.Count == 0, string.Join(", ", failing));
    }

    [Fact]
    public void A_line_that_has_not_ended_is_waited_for()
    {
        var identification = new SshIdentification(RemoteLimits.Default, 8);

        Assert.False(identification.TryRead([], out int consumed));
        Assert.Equal(0, consumed);
        Assert.False(identification.TryRead("Not allowed at this time\r\nSSH-2.0-half"u8, out consumed));
        Assert.Equal("Not allowed at this time\r\n".Length, consumed);
        Assert.Equal("Not allowed at this time", identification.LastLine);
        Assert.True(identification.Line.IsEmpty);
    }

    [Theory]
    [InlineData("SSH-1.5-1.2.27")]
    [InlineData("SSH-1.98-x")]
    [InlineData("SSH-2.1-x")]
    [InlineData("SSH-20-x")]
    [InlineData("SSH-2.0")]
    [InlineData("SSH-3.0-x")]
    [InlineData("SSH-")]
    public void Another_version_is_refused_and_quoted(string line)
    {
        byte[] received = Encoding.ASCII.GetBytes("a line before\r\n" + line + "\r\n");
        var endpoint = new RemoteEndpoint("host.test", 22);
        foreach (int step in new[] { 1, received.Length })
        {
            var identification = new SshIdentification(RemoteLimits.Default, 8, endpoint);

            RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() => Feed(identification, received, step));

            Assert.Contains($"\"{line}\"", refused.Message, StringComparison.Ordinal);
            Assert.Equal(endpoint, refused.Endpoint);
            Assert.Null(refused.Limit);
        }
    }

    // A line of a peer goes into messages and logs, so it must not carry what drives a terminal.
    [Fact]
    public void What_a_message_quotes_is_escaped()
    {
        var identification = new SshIdentification(RemoteLimits.Default, 8);

        RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() =>
            identification.TryRead("go \u001b[2J away\nSSH-1.5-\u001b[31m\u0007\n"u8, out _)
        );

        Assert.Equal(@"go \u001B[2J away", identification.LastLine);
        Assert.Contains(@"SSH-1.5-\u001B[31m\u0007", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", refused.Message, StringComparison.Ordinal);
    }

    // RFC 4253 section 4.2: 255 characters with the line end. The line is refused at its 256th byte, whether or not it ends
    // there.
    [Theory]
    [InlineData(253, "\r\n", true)]
    [InlineData(254, "\n", true)]
    [InlineData(254, "\r\n", false)]
    [InlineData(255, "\n", false)]
    [InlineData(256, "", false)]
    [InlineData(100_000, "", false)]
    public void An_identification_has_at_most_255_bytes_with_its_line_end(int length, string lineEnd, bool taken)
    {
        byte[] received = Encoding.ASCII.GetBytes("SSH-2.0-".PadRight(length, 'x') + lineEnd);
        foreach (int step in new[] { 1, received.Length })
        {
            var identification = new SshIdentification(RemoteLimits.Default, 8);
            if (taken)
            {
                Assert.True(Feed(identification, received, step).Found);
                Assert.Equal(length, identification.Line.Length);
                continue;
            }

            RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() => Feed(identification, received, step));
            Assert.Equal(nameof(RemoteLimits.MaxIdentificationLength), refused.Limit);
            Assert.Contains("255", refused.Message, StringComparison.Ordinal);
        }

        Assert.False(new SshIdentification(RemoteLimits.Default, 8).TryRead(received.AsSpan(0, 250), out _));
    }

    [Fact]
    public void A_line_before_the_identification_has_at_most_the_length_of_its_limit()
    {
        var limits = new RemoteLimits { MaxLineLengthBeforeIdentification = 100 };
        string longest = new('x', 100);
        foreach (string lineEnd in new[] { "\n", "\r\n" })
        {
            var identification = new SshIdentification(limits, 8);
            Assert.True(Feed(identification, Encoding.ASCII.GetBytes(longest + lineEnd + "SSH-2.0-x\r\n"), 1).Found);
            Assert.Equal(longest, identification.LastLine);
        }

        // The CR may belong to the line end, so only the byte behind it says that the line is too long.
        Assert.False(new SshIdentification(limits, 8).TryRead(Encoding.ASCII.GetBytes(longest + "\r"), out _));
        foreach (string received in new[] { longest + "x", longest + "\rx", longest + "x\r\n" })
        {
            RemoteProtocolException refused = Assert.Throws<RemoteProtocolException>(() =>
                new SshIdentification(limits, 8).TryRead(Encoding.ASCII.GetBytes(received), out _)
            );
            Assert.Equal(nameof(RemoteLimits.MaxLineLengthBeforeIdentification), refused.Limit);
        }
    }

    // The line that is one too many is refused at the first byte that shows that it is no identification.
    [Theory]
    [InlineData(3, "a\nb\nc\nSSH-2.0-x\n", true, false)]
    [InlineData(3, "a\nb\nc\nSSH", false, false)]
    [InlineData(3, "a\nb\nc\nd", false, true)]
    [InlineData(3, "a\nb\nc\nSSx", false, true)]
    [InlineData(3, "a\nb\nc\n\n", false, true)]
    [InlineData(2, "\r\n\n\r\n", false, true)]
    [InlineData(0, "SSH-2.0-client\r\n", true, false)]
    [InlineData(0, "G", false, true)]
    [InlineData(0, "\r\n", false, true)]
    public void Only_so_many_lines_may_stand_before_the_identification(int most, string received, bool found, bool refused)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(received);
        foreach (int step in new[] { 1, bytes.Length })
        {
            var identification = new SshIdentification(RemoteLimits.Default, most);
            if (!refused)
            {
                Assert.Equal(found, Feed(identification, bytes, step).Found);
                continue;
            }

            RemoteProtocolException exceeded = Assert.Throws<RemoteProtocolException>(() => Feed(identification, bytes, step));
            Assert.Equal(nameof(RemoteLimits.MaxLinesBeforeIdentification), exceeded.Limit);
            Assert.Contains($"{most}", exceeded.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void This_sides_own_line_is_one_that_rfc_4253_allows()
    {
        string version = typeof(RemoteEndpoint).Assembly.GetName().Version!.ToString(3);

        Assert.Equal("SSH-2.0-Darkraise_" + version, SshIdentification.Client);
        Assert.Matches(@"^SSH-2\.0-Darkraise_[0-9]+(\.[0-9]+)*\z", SshIdentification.Client);
        var reader = new SshIdentification(RemoteLimits.Default, 0);
        Assert.True(reader.TryRead(Encoding.ASCII.GetBytes(SshIdentification.Client + "\r\n"), out _));
        Assert.Equal(SshIdentification.Client, Encoding.ASCII.GetString(reader.Line.Span));
    }

    // Gives the bytes as the transport does: what a call has not taken comes again with the bytes behind it.
    private static (bool Found, int Taken) Feed(SshIdentification identification, byte[] received, int step)
    {
        int taken = 0;
        int end = 0;
        while (end < received.Length)
        {
            end = Math.Min(end + step, received.Length);
            bool found = identification.TryRead(received.AsSpan(taken..end), out int consumed);
            taken += consumed;
            if (found)
            {
                return (true, taken);
            }
        }

        return (false, taken);
    }
}
