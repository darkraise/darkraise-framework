using Darkraise.Remote;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// What a session reads: the text, the commands in it and the sub-negotiations, wherever the stream is cut.
public sealed class TelnetSessionTests
{
    private const string TerminalType = "SB TTYPE IS 'XTERM-256COLOR'";

    private static readonly RemoteEndpoint Endpoint = new("host.example", 23);
    private static readonly TelnetSettings Silent = new() { Endpoint = Endpoint, OfferOptions = false };

    [Theory]
    [InlineData(@"'a\r\nb\r\0c'", @"'a\r\nb\rc'")]
    [InlineData(@"'\r\0\0'", @"'\r\0'")]
    [InlineData(@"'\r\r\0\n'", @"'\r\r\n'")]
    [InlineData(@"'\0a\0\n\0'", @"'\0a\0\n\0'")]
    [InlineData("#0102030405060708090B0C0E0F1B1F7F809BC3A9FE", "#0102030405060708090B0C0E0F1B1F7F809BC3A9FE")]
    [InlineData("'a', #FFFF, 'b', #FFFFFFFF", "'a', #FF, 'b', #FFFF")]
    [InlineData(@"'\r', #FFFF, '\0'", @"'\r', #FF, '\0'")]
    // A return and its zero belong together also when a command stands between them. The 13 of a command is no return.
    [InlineData(@"'\r', NOP, '\0a'", @"'\ra'")]
    [InlineData(@"'\r', SB 99 13, '\0a'", @"'\ra'")]
    [InlineData(@"#FF0D, '\0a'", @"'\0a'")]
    public void Text_passes_but_for_the_zero_behind_a_return(string server, string text) =>
        TelnetTrial.Expect(Silent, server, text, answers: "");

    // A 255 is doubled there too (RFC 856). Whether a zero is text is decided when it comes.
    [Theory]
    [InlineData(@"WILL BINARY, '\r\0\r\n', #FFFF", @"'\r\0\r\n', #FF", "DO BINARY", true)]
    [InlineData(@"'\r', WILL BINARY, '\0\r\0'", @"'\r\0\r\0'", "DO BINARY", true)]
    [InlineData(@"WILL BINARY, '\0\r', WONT BINARY, '\0a'", @"'\0\ra'", "DO BINARY, DONT BINARY", false)]
    public void Binary_data_are_as_they_are(string server, string text, string answers, bool isBinary) =>
        TelnetTrial.Expect(Silent, server, text, answers, new TelnetMode { BinaryToClient = isBinary });

    [Theory]
    [InlineData("'a', SE, NOP, DM, BRK, IP, AO, AYT, EC, EL, GA, 'b'", "'ab'", "")]
    [InlineData("'a', WILL 255, #FFFF, 'b'", "'a', #FF, 'b'", "DONT 255")]
    [InlineData("DO 240, WILL 250, DONT 255, WONT 13, 'a'", "'a'", "WONT 240, DONT 250")]
    public void A_command_leaves_nothing_in_the_text(string server, string text, string answers) =>
        TelnetTrial.Expect(Silent, server, text, answers);

    [Fact]
    public void A_command_that_does_not_exist_is_dropped_with_its_two_bytes()
    {
        for (int code = 0; code < TelnetCodes.Se; code++)
        {
            TelnetTrial.Expect(Silent, $"'a', #FF{code:X2}, 'b'", "'ab'", answers: "");
        }
    }

    [Theory]
    [InlineData("SB 99 'abc' 255 240, 'x'", "")]
    [InlineData("#FFFA, SE, 'x'", "")]
    [InlineData("DO TTYPE, SB TTYPE SEND, 'x'", "WILL TTYPE, " + TerminalType)]
    // Another command behind an IAC ends the content and is read itself.
    [InlineData("DO TTYPE, #FFFA1801, NOP, 'x'", "WILL TTYPE, " + TerminalType)]
    [InlineData("DO TTYPE, #FFFA1801, DO TSPEED, 'x'", "WILL TTYPE, " + TerminalType + ", WILL TSPEED")]
    [InlineData("DO TTYPE, #FFFA1801, SB TTYPE SEND, 'x'", "WILL TTYPE, " + TerminalType + ", " + TerminalType)]
    [InlineData("DO TTYPE, #FFFA1801FF0D, 'x'", "WILL TTYPE, " + TerminalType)]
    [InlineData("#FFFA, DO TTYPE, 'x'", "WILL TTYPE")]
    public void A_sub_negotiation_ends_at_the_next_command(string server, string answers) =>
        TelnetTrial.Expect(Silent, server, "'x'", answers);

    // The option counts, a doubled 255 counts once, and it makes no difference that the option was never agreed on.
    [Theory]
    [InlineData(63, " 65", false)]
    [InlineData(64, " 65", true)]
    [InlineData(63, " 255", false)]
    [InlineData(64, " 255", true)]
    public void A_sub_negotiation_is_no_longer_than_the_limit(int length, string value, bool isBreach)
    {
        TelnetSettings settings = Silent with { MaxSubnegotiationLength = 64 };
        string data = string.Concat(Enumerable.Repeat(value, length));

        TelnetTrial.Expect(
            settings,
            $"'a', WILL ECHO, SB 99{data}, 'b', DO 99",
            isBreach ? "'a'" : "'ab'",
            isBreach ? "DO ECHO" : "DO ECHO, WONT 99",
            new TelnetMode { ServerEchoes = true },
            isBreach
        );
    }

    [Fact]
    public void A_breach_names_the_limit_and_the_endpoint()
    {
        using var session = new TelnetSession(Silent with { MaxSubnegotiationLength = 64 });
        using var output = new WireBuffer();
        Assert.Null(session.Breach);

        session.Decode(TelnetScript.Parse($"SB TTYPE '{new string('a', 64)}'"), output);

        RemoteProtocolException breach = Assert.IsType<RemoteProtocolException>(session.Breach);
        Assert.Equal(nameof(RemoteLimits.MaxSubnegotiationLength), breach.Limit);
        Assert.Contains("MaxSubnegotiationLength is 64", breach.Message, StringComparison.Ordinal);
        Assert.Equal(Endpoint, breach.Endpoint);
        Assert.False(breach.IsTransient);
    }

    [Fact]
    public void A_sub_negotiation_without_end_makes_no_buffer_grow_beyond_the_limit()
    {
        var requested = new List<long>();
        RemoteBuffers.RequestedForTests = requested.Add;
        try
        {
            using var session = new TelnetSession(Silent);
            using var output = new WireBuffer();
            session.Decode([TelnetCodes.Iac, TelnetCodes.Sb], output);
            int reads = 0;
            while (session.Breach is null && reads < 100)
            {
                session.Decode(new byte[1_000], output);
                reads++;
            }

            // Four reads fit into the default of 4,096 bytes, the fifth passes it.
            Assert.Equal(5, reads);
            Assert.DoesNotContain(requested, length => length > 4_096);
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }
    }

    // Streams of the bytes that mean something, under each of the settings that change what is answered.
    [Fact]
    public void A_stream_comes_out_the_same_however_it_is_cut()
    {
        byte[] alphabet = [255, 255, 255, 250, 250, 240, 251, 252, 253, 254, 0, 0, 1, 2, 3, 3, 13, 10, 24, 31, 32, 39, 39, 65];
        var random = new Random(1);
        for (int run = 0; run < 400; run++)
        {
            var settings = new TelnetSettings
            {
                OfferOptions = run % 2 == 0,
                RequestBinary = run % 4 == 0,
                Environment = run % 3 == 0 ? TelnetTrial.Variables : Silent.Environment,
                Size = new TerminalSize(255, 24),
                MaxSubnegotiationLength = 64,
            };
            byte[] server = new byte[random.Next(1, 500)];
            for (int i = 0; i < server.Length; i++)
            {
                server[i] = random.Next(8) == 0 ? (byte)random.Next(256) : alphabet[random.Next(alphabet.Length)];
            }

            string whole = TelnetTrial.Run(settings, server, first: server.Length, then: 1);
            foreach (int size in new[] { 1, 2, random.Next(3, 50) })
            {
                string cut = TelnetTrial.Run(settings, server, first: random.Next(1, 20), then: size);
                if (cut != whole)
                {
                    Assert.Fail($"{TelnetScript.Format(server)} in pieces of {size} gives {cut}, and at once {whole}");
                }
            }
        }
    }

    [Fact]
    public void The_events_are_the_commands_read_and_written_in_their_order()
    {
        List<TelnetEvent> events = [];
        using var session = new TelnetSession(new TelnetSettings { Environment = TelnetTrial.Variables }) { Events = events };
        using var output = new WireBuffer();

        session.Start(output);

        Assert.Equal(
            [
                new TelnetEvent(true, TelnetCodes.Do, TelnetCodes.Sga, 0),
                new TelnetEvent(true, TelnetCodes.Will, TelnetCodes.Sga, 0),
                new TelnetEvent(true, TelnetCodes.Do, TelnetCodes.Echo, 0),
                new TelnetEvent(true, TelnetCodes.Will, TelnetCodes.Naws, 0),
                new TelnetEvent(true, TelnetCodes.Will, TelnetCodes.Ttype, 0),
                new TelnetEvent(true, TelnetCodes.Will, TelnetCodes.Tspeed, 0),
                new TelnetEvent(true, TelnetCodes.Will, TelnetCodes.NewEnviron, 0),
            ],
            events
        );
        Assert.Equal(0, session.Answers);

        events.Clear();
        session.Decode(
            TelnetScript.Parse(
                "'text', DO NAWS, NOP, #FF0D, WILL 99, DONT 99, SB 99 255 1, #FFFA, SE, SB TTYPE SEND, "
                    + "SB NEW-ENVIRON SEND 3 'ab' 3 'c' 255"
            ),
            output
        );

        // The length is that of the data: IS or SEND counts, the option does not, and a doubled 255 counts once.
        Assert.Equal(
            [
                new TelnetEvent(false, TelnetCodes.Do, TelnetCodes.Naws, 0),
                new TelnetEvent(true, TelnetCodes.Sb, TelnetCodes.Naws, 4),
                new TelnetEvent(false, TelnetCodes.Nop, 0, 0),
                new TelnetEvent(false, 13, 0, 0),
                new TelnetEvent(false, TelnetCodes.Will, 99, 0),
                new TelnetEvent(true, TelnetCodes.Dont, 99, 0),
                new TelnetEvent(false, TelnetCodes.Dont, 99, 0),
                new TelnetEvent(false, TelnetCodes.Sb, 99, 2),
                new TelnetEvent(false, TelnetCodes.Sb, TelnetCodes.Ttype, 1),
                new TelnetEvent(true, TelnetCodes.Sb, TelnetCodes.Ttype, 15),
                new TelnetEvent(false, TelnetCodes.Sb, TelnetCodes.NewEnviron, 7),
                new TelnetEvent(true, TelnetCodes.Sb, TelnetCodes.NewEnviron, 4),
            ],
            events
        );
        Assert.Equal(4, session.Answers);

        // Neither is an answer, and another thread may make either while the events are read.
        events.Clear();
        session.Resize(new TerminalSize(100, 30), output);
        session.Command(TelnetCodes.Ayt, output);
        Assert.Empty(events);
        Assert.Equal(4, session.Answers);
    }

    [Fact]
    public void A_null_argument_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new TelnetSession(null!));
        using var session = new TelnetSession(Silent);
        Assert.Throws<ArgumentNullException>(() => session.Start(null!));
        Assert.Throws<ArgumentNullException>(() => session.Decode([], null!));
        Assert.Throws<ArgumentNullException>(() => session.Encode([], null!, 1));
        Assert.Throws<ArgumentNullException>(() => session.Resize(default, null!));
        Assert.Throws<ArgumentNullException>(() => session.Command(TelnetCodes.Nop, null!));
        session.Dispose();
    }
}

// Gives a server's bytes to sessions and says what came of them. A stream may be cut anywhere, so the bytes are given whole,
// in two pieces cut at every place, and one at a time.
internal static class TelnetTrial
{
    // Two well-known names and two others, one with no value and bytes in its name that have to be escaped.
    public static IReadOnlyDictionary<string, string> Variables { get; } =
        new Dictionary<string, string>
        {
            ["LANG"] = "C",
            ["USER"] = "joe",
            ["\u0001x"] = "",
            ["DISPLAY"] = "h:0",
        };

    // The scripts are in the notation of TelnetScript. What the session offers at its start is not among the answers.
    public static void Expect(
        TelnetSettings settings,
        string server,
        string text,
        string answers,
        TelnetMode mode = default,
        bool isBreach = false
    )
    {
        byte[] bytes = TelnetScript.Parse(server);
        string expected = Describe(TelnetScript.Parse(text), TelnetScript.Parse(answers), mode, isBreach);
        Check("one byte at a time", Run(settings, bytes, first: 1, then: 1));
        for (int cut = 1; cut <= bytes.Length; cut++)
        {
            Check($"with {cut} of {bytes.Length} bytes first", Run(settings, bytes, first: cut, then: bytes.Length));
        }

        void Check(string how, string actual)
        {
            if (actual != expected)
            {
                Assert.Fail($"{server}, {how}, gives {actual}, and not {expected}");
            }
        }
    }

    // The first read has `first` bytes, each one after it `then`. A breach ends the session.
    public static string Run(TelnetSettings settings, byte[] server, int first, int then)
    {
        using var session = new TelnetSession(settings);
        using var output = new WireBuffer();
        session.Start(output);
        output.Reset();
        List<byte> text = [];
        int position = 0;
        while (position < server.Length && session.Breach is null)
        {
            int size = Math.Min(position == 0 ? first : then, server.Length - position);
            byte[] data = server[position..(position + size)];
            position += size;
            int length = session.Decode(data, output);
            text.AddRange(data[..length]);
        }

        Assert.Equal(CountCommands(output.Span), session.Answers);
        return Describe([.. text], output.Span, session.Mode, session.Breach is not null);
    }

    private static string Describe(ReadOnlySpan<byte> text, ReadOnlySpan<byte> answers, TelnetMode mode, bool isBreach) =>
        $"text {TelnetScript.Format(text)}; answers {TelnetScript.Format(answers)}; {mode}{(isBreach ? "; a breach" : "")}";

    // Answers are whole commands and nothing else: a verb and its option, or a sub-negotiation up to its end.
    private static int CountCommands(ReadOnlySpan<byte> answers)
    {
        int count = 0;
        while (!answers.IsEmpty)
        {
            Assert.Equal(TelnetCodes.Iac, answers[0]);
            int length = 3;
            if (answers[1] == TelnetCodes.Sb)
            {
                while (answers[length] != TelnetCodes.Iac || answers[length + 1] == TelnetCodes.Iac)
                {
                    length += answers[length] == TelnetCodes.Iac ? 2 : 1;
                }

                Assert.Equal(TelnetCodes.Se, answers[length + 1]);
                length += 2;
            }
            else
            {
                Assert.InRange(answers[1], TelnetCodes.Will, TelnetCodes.Dont);
            }

            answers = answers[length..];
            count++;
        }

        return count;
    }
}
