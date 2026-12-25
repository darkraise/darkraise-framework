using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;
using static Darkraise.Tests.Remote.Ssh.Agent.RecordedAgent;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// The fields are those of RFC 4254 sections 7.1 and 7.2, and those of a socket the ones of section 2.4 of OpenSSH's PROTOCOL.
public sealed class ForwardMessagesTests
{
    private static readonly RemoteEndpoint Endpoint = new("host.test", 22);

    [Fact]
    public void The_messages_are_read_byte_for_byte()
    {
        byte[] tcpIp = Convert.FromHexString("000000096C6F63616C686F737400001F90000000093132372E302E302E310000C350");
        Assert.Equal(("localhost", 8080, "127.0.0.1:50000"), ForwardMessages.ReadTcpIp(tcpIp, Endpoint));

        byte[] streamLocal = Convert.FromHexString("0000000D2F72756E2F6170702E736F636B00000000");
        Assert.Equal("/run/app.sock", ForwardMessages.ReadStreamLocal(streamLocal, Endpoint));

        Assert.Equal(40_000, ForwardMessages.ReadPort([0x00, 0x00, 0x9C, 0x40], Endpoint));
    }

    // The address is compared with the one that was asked for, which is empty for every address, so nothing is made of it here.
    [Fact]
    public void What_names_the_forward_comes_as_the_server_wrote_it()
    {
        foreach (string text in new[] { "", "::1", "caf\u00E9", "\u001B[2J\\\n", new string('a', 5_000) })
        {
            (string address, int port, _) = ForwardMessages.ReadTcpIp(TcpIp(text, 65_535, "192.0.2.7", 1), Endpoint);
            Assert.Equal(text, address);
            Assert.Equal(65_535, port);

            Assert.Equal(text, ForwardMessages.ReadStreamLocal([.. Field(text), .. Field("")], Endpoint));
            Assert.Equal(text, ForwardMessages.ReadStreamLocal([.. Field(text), .. Field("root 0600")], Endpoint));
        }
    }

    // It is the server's word for who connected there. It ends in a list or a log, so it cannot do harm there, and nothing hangs
    // on it.
    [Fact]
    public void The_originator_is_escaped_and_not_judged()
    {
        (byte[] Address, uint Port, string Shown)[] rows =
        [
            ("192.0.2.7"u8.ToArray(), 1, "192.0.2.7:1"),
            ("2001:db8::7"u8.ToArray(), 443, "[2001:db8::7]:443"),
            ("db.internal"u8.ToArray(), 0, "db.internal:0"),
            ("db.internal"u8.ToArray(), uint.MaxValue, "db.internal:4294967295"),
            ([], 22, ":22"),
            ("\u001B[31mroot\r\n"u8.ToArray(), 22, @"\u001B[31mroot\r\n:22"),
            ("a\u202Eb\\c"u8.ToArray(), 22, @"a\u202Eb\\c:22"),
            ([(byte)'a', 0xFF, (byte)'b'], 22, "a\uFFFDb:22"),
            ([.. Enumerable.Repeat((byte)'x', 300)], 22, new string('x', 256) + "\u2026(+44 chars):22"),
        ];
        foreach ((byte[] address, uint port, string shown) in rows)
        {
            byte[] message = [.. Field("localhost"), .. Number(80), .. Field(address), .. Number(port)];

            Assert.Equal(shown, ForwardMessages.ReadTcpIp(message, Endpoint).Originator);
        }
    }

    // A server that opens a connection for port 0 names no forward, which is for the reader's caller to say. As the port it
    // chose, 0 makes no sense.
    [Fact]
    public void A_port_is_at_most_65535_and_the_one_a_server_chose_is_not_0()
    {
        Assert.Equal(0, ForwardMessages.ReadTcpIp(TcpIp("localhost", 0, "192.0.2.7", 1), Endpoint).Port);
        Assert.Equal(1, ForwardMessages.ReadPort(Number(1), Endpoint));
        Assert.Equal(65_535, ForwardMessages.ReadPort(Number(65_535), Endpoint));

        AssertBreaks(() => ForwardMessages.ReadPort(Number(0), Endpoint));
        foreach (uint port in new[] { 65_536u, 65_616u, 0x8000_0000u, uint.MaxValue })
        {
            AssertBreaks(() => ForwardMessages.ReadTcpIp(TcpIp("localhost", port, "192.0.2.7", 1), Endpoint));
            AssertBreaks(() => ForwardMessages.ReadPort(Number(port), Endpoint));
        }
    }

    [Fact]
    public void A_message_that_ends_early_or_goes_on_breaks_the_protocol()
    {
        (byte[] Message, Action<byte[]> Read)[] messages =
        [
            (TcpIp("localhost", 8080, "127.0.0.1", 50_000), bytes => ForwardMessages.ReadTcpIp(bytes, Endpoint)),
            ([.. Field("/run/app.sock"), .. Field("")], bytes => ForwardMessages.ReadStreamLocal(bytes, Endpoint)),
            (Number(40_000), bytes => ForwardMessages.ReadPort(bytes, Endpoint)),
        ];
        foreach ((byte[] message, Action<byte[]> read) in messages)
        {
            read(message);
            for (int length = 0; length < message.Length; length++)
            {
                byte[] cut = message[..length];
                AssertBreaks(() => read(cut));
            }

            AssertBreaks(() => read([.. message, 0]));
        }
    }

    // A length is the server's number, and there is no more to read than what came.
    [Fact]
    public void A_length_beyond_the_message_breaks_the_protocol()
    {
        foreach (uint length in new[] { 10u, 0x7FFF_FFFFu, 0x8000_0000u, uint.MaxValue })
        {
            byte[] cut = [.. Number(length), .. "/run/a"u8];

            AssertBreaks(() => ForwardMessages.ReadTcpIp(cut, Endpoint));
            AssertBreaks(() => ForwardMessages.ReadStreamLocal(cut, Endpoint));
        }
    }

    private static byte[] TcpIp(string address, uint port, string originator, uint originatorPort) =>
        [.. Field(address), .. Number(port), .. Field(originator), .. Number(originatorPort)];

    private static void AssertBreaks(Action read)
    {
        RemoteProtocolException breach = Assert.Throws<RemoteProtocolException>(read);
        Assert.Equal(Endpoint, breach.Endpoint);
        Assert.Null(breach.Limit);
    }
}
