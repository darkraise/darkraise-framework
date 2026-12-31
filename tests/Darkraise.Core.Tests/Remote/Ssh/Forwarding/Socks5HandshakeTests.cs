using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What a program says to a dynamic forward, and what it hears, byte for byte as RFC 1928 lays it out.
public sealed class Socks5HandshakeTests
{
    // The version, one method, and that this is to go without a login; then a CONNECT to example.org:443.
    private static readonly byte[] Greeting = [0x05, 0x01, 0x00];
    private static readonly byte[] ToExampleOrg = Convert.FromHexString("050100030B6578616D706C652E6F726701BB");

    // 63 characters four times and three dots: 255 bytes, the longest name that a byte can count.
    private static readonly string LongestName = string.Join('.', Enumerable.Repeat(new string('a', 63), 4));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_connect_is_taken_and_nothing_behind_it()
    {
        (byte[] Request, SshForwardAddress Target)[] rows =
        [
            (ToExampleOrg, SshForwardAddress.Tcp("example.org", 443)),
            (Convert.FromHexString("05010001C00002070050"), SshForwardAddress.Tcp("192.0.2.7", 80)),
            (Convert.FromHexString("0501000420010DB80000000000000000000000070016"), SshForwardAddress.Tcp("2001:db8::7", 22)),
            (
                Convert.FromHexString("0501000400000000000000000000FFFFC00002070016"),
                SshForwardAddress.Tcp("::ffff:192.0.2.7", 22)
            ),
            (Named("a"u8, 1), SshForwardAddress.Tcp("a", 1)),
            (Named(Encoding.ASCII.GetBytes(LongestName), 65_535), SshForwardAddress.Tcp(LongestName, 65_535)),
            (Named("127.0.0.1"u8, 80), SshForwardAddress.Tcp("127.0.0.1", 80)),
            (Named("::1"u8, 80), SshForwardAddress.Tcp("::1", 80)),
        ];
        foreach ((byte[] request, SshForwardAddress target) in rows)
        {
            foreach (int readSize in new[] { 1, 3, int.MaxValue })
            {
                byte[] exchange = [.. Greeting, .. request];
                var program = new Program([.. exchange, .. "GET / HTTP/1.1"u8], readSize);

                Assert.Equal(target, await Socks5Handshake.ReadRequestAsync(program, Token));

                // What stands behind the request is for the target, and the answer to it is the caller's.
                Assert.Equal(exchange.Length, program.Taken);
                Assert.Equal([0x05, 0x00], program.Heard);
            }
        }
    }

    [Fact]
    public async Task A_program_goes_without_a_login_wherever_it_offers_that()
    {
        byte[][] offers =
        [
            [0],
            [0, 2],
            [2, 0],
            [0x80, 1, 0, 2],
            [.. Methods(1, 254), 0],
        ];
        foreach (byte[] methods in offers)
        {
            var program = new Program([0x05, (byte)methods.Length, .. methods, .. ToExampleOrg]);

            Assert.Equal(SshForwardAddress.Tcp("example.org", 443), await Socks5Handshake.ReadRequestAsync(program, Token));
            Assert.Equal([0x05, 0x00], program.Heard);
        }
    }

    [Fact]
    public async Task A_program_that_insists_on_a_login_hears_that_none_is_acceptable()
    {
        byte[][] offers =
        [
            [],
            [2],
            [1, 2],
            [0xFF],
            Methods(1, 255),
        ];
        foreach (byte[] methods in offers)
        {
            byte[] greeting = [0x05, (byte)methods.Length, .. methods];
            var program = new Program([.. greeting, .. ToExampleOrg]);

            await RefusalOfAsync(program);

            Assert.Equal([0x05, 0xFF], program.Heard);
            Assert.Equal(greeting.Length, program.Taken);
        }
    }

    // The codes are 1 for a general failure, 7 for a command and 8 for a type of address that is not supported.
    [Fact]
    public async Task What_is_no_usable_connect_is_answered_and_says_what_came()
    {
        (byte[] Request, byte Code, string Says)[] rows =
        [
            ([5, 2, 0, 1, 192, 0, 2, 7, 0, 80], 7, "BIND"),
            ([5, 3, 0, 1, 0, 0, 0, 0, 0, 0], 7, "UDP ASSOCIATE"),
            ([5, 3, 0, 4, .. new byte[16], 0, 0], 7, "UDP ASSOCIATE"),
            ([5, 0, 0, 3, 1, (byte)'a', 0, 80], 7, "0x00"),
            ([5, 0x7F, 0, 1, 192, 0, 2, 7, 0, 80], 7, "0x7F"),
            ([5, 1, 0, 0, 192, 0, 2, 7, 0, 80], 8, "0x00"),
            ([5, 1, 0, 2, 192, 0, 2, 7, 0, 80], 8, "0x02"),
            ([5, 1, 0, 0xFF, 192, 0, 2, 7, 0, 80], 8, "0xFF"),
            ([4, 1, 0, 1, 192, 0, 2, 7, 0, 80], 1, "04010001"),
            ([5, 1, 1, 1, 192, 0, 2, 7, 0, 80], 1, "05010101"),
            ([5, 1, 0, 1, 192, 0, 2, 7, 0, 0], 1, "port"),
            ([5, 1, 0, 4, .. new byte[15], 1, 0, 0], 1, "port"),
            (Named("example.org"u8, 0), 1, "port"),
            (Named("a,b"u8, 80), 1, "\"a,b\""),
            (Named([], 80), 1, "\"\""),
            (Named("*"u8, 80), 1, "\"*\""),
            (Named("a b"u8, 80), 1, "\"a b\""),
            (Named("a\0b"u8, 80), 1, "\"a\\u0000b\""),
            (Named("a\u007F"u8, 80), 1, "\"a\\u007F\""),
            (Named("b\u00FCcher.example"u8, 80), 1, "b\u00FCcher.example"),
            (Named([(byte)'a', 0x80], 80), 1, "\"a\uFFFD\""),
            (Named("-oProxyCommand=x"u8, 80), 1, "-oProxyCommand=x"),
            (Named("example.org:22"u8, 80), 1, "example.org:22"),
            (Named("\u001B]0;x\u0007\r\n"u8, 80), 1, "\"\\u001B]0;x\\u0007\\r\\n\""),
        ];
        var wrong = new List<string>();
        foreach ((byte[] request, byte code, string says) in rows)
        {
            foreach (int readSize in new[] { 1, int.MaxValue })
            {
                var program = new Program([.. Greeting, .. request], readSize);

                SshForwardException refusal = await RefusalOfAsync(program);

                byte[] expected = [5, 0, 5, code, 0, 1, 0, 0, 0, 0, 0, 0];
                bool isAnswered = program.Heard.AsSpan().SequenceEqual(expected);
                bool isTold = refusal.Message.Contains(says, StringComparison.Ordinal) && !refusal.Message.Any(char.IsControl);
                if (!isAnswered || !isTold)
                {
                    string heard = Convert.ToHexString(program.Heard);
                    wrong.Add($"{Convert.ToHexString(request)}: {heard}, {RemoteText.Escape(refusal.Message)}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // A system resets a connection that is closed with bytes unread, and the reset can overtake the answer.
    [Fact]
    public async Task A_request_that_is_understood_is_read_to_its_end_before_it_is_refused()
    {
        byte[][] requests =
        [
            [5, 2, 0, 1, 192, 0, 2, 7, 0, 80],
            [5, 3, 0, 4, .. new byte[18]],
            [5, 9, 0, 3, 3, .. "a,b"u8, 0, 80],
            Named("a,b"u8, 80),
            Named("example.org"u8, 0),
        ];
        foreach (byte[] request in requests)
        {
            var program = new Program([.. Greeting, .. request]);

            await RefusalOfAsync(program);

            Assert.Equal(Greeting.Length + request.Length, program.Taken);
        }
    }

    // SOCKS4 starts with a 4, HTTP with a letter and TLS with a 16h. None of them would understand an answer.
    [Fact]
    public async Task Another_protocol_gets_no_answer()
    {
        for (int first = 0; first <= byte.MaxValue; first++)
        {
            if (first == 5)
            {
                continue;
            }

            var program = new Program([(byte)first, .. "ET http://example.org/ HTTP/1.1\r\n"u8]);

            SshForwardException refusal = await RefusalOfAsync(program);

            Assert.Contains($"0x{first:X2}", refusal.Message, StringComparison.Ordinal);
            Assert.Equal(first is >= 'A' and <= 'Z', refusal.Message.Contains("HTTP", StringComparison.Ordinal));
            Assert.Equal(first == 4, refusal.Message.Contains("SOCKS4", StringComparison.Ordinal));
            Assert.Empty(program.Heard);
            Assert.Equal(1, program.Taken);
        }
    }

    // Whoever probes a port, or gives up, has asked for nothing.
    [Fact]
    public async Task A_program_that_leaves_before_its_request_is_whole_is_no_unusable_request()
    {
        byte[] whole = [.. Greeting, .. ToExampleOrg];
        var reset = new IOException("The program reset its connection.");
        for (int length = 0; length < whole.Length; length++)
        {
            var left = new Program(whole[..length]);
            await Assert.ThrowsAsync<EndOfStreamException>(() => Socks5Handshake.ReadRequestAsync(left, Token));

            var broke = new Program(whole[..length]) { ReadFailure = reset };
            EndOfStreamException end = await Assert.ThrowsAsync<EndOfStreamException>(() =>
                Socks5Handshake.ReadRequestAsync(broke, Token)
            );
            Assert.Same(reset, end.InnerException);
        }

        var deaf = new Program(whole) { WriteFailure = reset };
        await Assert.ThrowsAsync<EndOfStreamException>(() => Socks5Handshake.ReadRequestAsync(deaf, Token));
    }

    [Fact]
    public async Task A_request_is_unusable_although_nobody_waits_for_the_answer()
    {
        var program = new Program([5, 1, 2]) { WriteFailure = new IOException("The program reset its connection.") };

        await RefusalOfAsync(program);
    }

    // A failure of the module says more than that a program left.
    [Fact]
    public async Task A_failure_of_the_module_passes_unchanged()
    {
        var lost = new RemoteConnectionException("the link is lost", isTransient: true);
        Program[] programs =
        [
            new([]) { ReadFailure = lost },
            new(Greeting) { ReadFailure = lost },
            new(Greeting) { WriteFailure = lost },
            new([5, 1, 2]) { WriteFailure = lost },
        ];
        foreach (Program program in programs)
        {
            Assert.Same(
                lost,
                await Assert.ThrowsAsync<RemoteConnectionException>(() => Socks5Handshake.ReadRequestAsync(program, Token))
            );
        }
    }

    [Fact(Timeout = 30_000)]
    public async Task A_wait_for_a_silent_program_ends_with_its_token()
    {
        byte[][] beginnings =
        [
            [],
            [5],
            Greeting,
            [.. Greeting, 5, 1, 0, 3, 11],
        ];
        foreach (byte[] sent in beginnings)
        {
            var duplex = new MemoryDuplex();
            await duplex.First.WriteAsync(sent, Token);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
            Task<SshForwardAddress> waiting = Socks5Handshake.ReadRequestAsync(duplex.Second, stop.Token);
            Assert.False(waiting.IsCompleted);

            await stop.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        }
    }

    // The module has the other side of RFC 1928 too, for proxies. It waits for each answer before it goes on.
    [Theory(Timeout = 30_000)]
    [InlineData("host.example")]
    [InlineData("192.0.2.7")]
    [InlineData("2001:db8::7")]
    public async Task The_modules_own_client_comes_through(string host)
    {
        var duplex = new MemoryDuplex();
        var route = new Socks5Route(new RemoteEndpoint("127.0.0.1", 1080))
        {
            Via = new RecordingRoute((_, _) => Task.FromResult<Stream>(duplex.First)),
        };
        Task<Stream> opening = route.OpenAsync(new ConnectionRequest(new RemoteEndpoint(host, 22)), Token);

        Assert.Equal(SshForwardAddress.Tcp(host, 22), await Socks5Handshake.ReadRequestAsync(duplex.Second, Token));
        byte[] reply = new byte[10];
        Socks5Handshake.WriteReply(reply, 0);
        await duplex.Second.WriteAsync(reply, Token);
        await using Stream tunnel = await opening;

        await duplex.Second.WriteAsync("SSH"u8.ToArray(), Token);
        byte[] arrived = new byte[3];
        await tunnel.ReadExactlyAsync(arrived, Token);
        Assert.Equal("SSH"u8, arrived);
    }

    [Fact]
    public void A_reply_is_ten_bytes_and_names_no_address()
    {
        foreach (byte code in new byte[] { 0, 1, 2, 4, 7, 8 })
        {
            byte[] reply = Enumerable.Repeat((byte)0xAA, 12).ToArray();

            Socks5Handshake.WriteReply(reply, code);

            Assert.Equal([5, code, 0, 1, 0, 0, 0, 0, 0, 0, 0xAA, 0xAA], reply);
        }
    }

    private static async Task<SshForwardException> RefusalOfAsync(Program program)
    {
        SshForwardException refusal = await Assert.ThrowsAsync<SshForwardException>(() =>
            Socks5Handshake.ReadRequestAsync(program, Token)
        );
        Assert.Equal(SshForwardError.UnusableRequest, refusal.Reason);
        Assert.False(refusal.IsTransient);
        return refusal;
    }

    // A CONNECT to a host by its name.
    private static byte[] Named(ReadOnlySpan<byte> host, int port) =>
        [5, 1, 0, 3, (byte)host.Length, .. host, (byte)(port >> 8), (byte)port];

    private static byte[] Methods(int first, int last) =>
        [.. Enumerable.Range(first, last - first + 1).Select(method => (byte)method)];

    // The forward's end of a connection to a program that sent all it has to say at once. Each read brings `readSize` bytes at
    // most.
    private sealed class Program(byte[] sent, int readSize = int.MaxValue) : PeerStream
    {
        private readonly List<byte> _heard = [];

        // How the connection ends behind what the program sent, or null when the program closed it.
        public Exception? ReadFailure { get; init; }

        public Exception? WriteFailure { get; init; }

        public int Taken { get; private set; }

        public byte[] Heard => [.. _heard];

        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int count = Math.Min(Math.Min(buffer.Length, readSize), sent.Length - Taken);
            if (count == 0 && ReadFailure is not null)
            {
                return ValueTask.FromException<int>(ReadFailure);
            }

            sent.AsMemory(Taken, count).CopyTo(buffer);
            Taken += count;
            return ValueTask.FromResult(count);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (WriteFailure is not null)
            {
                return ValueTask.FromException(WriteFailure);
            }

            _heard.AddRange(buffer.Span);
            return ValueTask.CompletedTask;
        }
    }
}
