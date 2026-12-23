using Darkraise.Remote;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// What a session writes: the answers that carry data, and what the application sends.
public sealed class TelnetEncodingTests
{
    private const string TerminalType = "SB TTYPE IS 'XTERM-256COLOR'";
    private const string Speed = "SB TSPEED IS '38400,38400'";

    private static readonly TelnetSettings Silent = new() { OfferOptions = false };

    // The same again at the second request, which tells a server that there is no other type (RFC 1091).
    [Theory]
    [InlineData("xterm-256color", "XTERM-256COLOR")]
    [InlineData("VT100", "VT100")]
    [InlineData("!~i", "!~I")]
    public void The_terminal_type_goes_out_in_capitals(string type, string sent) =>
        TelnetTrial.Expect(
            Silent with
            {
                TerminalType = type,
            },
            "DO TTYPE, SB TTYPE SEND, SB TTYPE SEND",
            text: "",
            $"WILL TTYPE, SB TTYPE IS '{sent}', SB TTYPE IS '{sent}'"
        );

    // A request counts for what this side does, or has offered to do, and begins with SEND.
    [Theory]
    [InlineData(false, "DO TSPEED, SB TSPEED SEND", "WILL TSPEED, " + Speed)]
    [InlineData(false, "SB TTYPE SEND, SB TSPEED SEND, SB NEW-ENVIRON SEND", "")]
    [InlineData(true, "SB TSPEED SEND, SB TTYPE SEND", Speed + ", " + TerminalType)]
    [InlineData(true, "DONT TTYPE, SB TTYPE SEND", "")]
    [InlineData(false, "DO TTYPE, DONT TTYPE, SB TTYPE SEND", "WILL TTYPE, WONT TTYPE")]
    [InlineData(false, "DO TTYPE, SB TTYPE IS 'VT100', SB TTYPE, SB TTYPE 2, SB TTYPE 255 1", "WILL TTYPE")]
    [InlineData(false, "DO TTYPE, SB TTYPE SEND 'x' 255", "WILL TTYPE, " + TerminalType)]
    [InlineData(false, "DO NAWS, SB NAWS 1, DO SGA, SB SGA 1", "WILL NAWS, SB NAWS 0 80 0 24, WILL SGA")]
    public void A_sub_negotiation_is_answered_when_it_asks(bool offers, string server, string answers) =>
        TelnetTrial.Expect(Silent with { OfferOptions = offers }, server, text: "", answers);

    // RFC 1572: 0 is VAR, 3 USERVAR, 1 VALUE and 2 ESC. The variables are LANG, USER, one whose name starts with the byte 1 and
    // has no value, and DISPLAY, in this order.
    [Theory]
    [InlineData("", "0 'USER' 1 'joe' 0 'DISPLAY' 1 'h:0' 3 'LANG' 1 'C' 3 2 1 'x' 1")]
    [InlineData("0", "0 'USER' 1 'joe' 0 'DISPLAY' 1 'h:0'")]
    [InlineData("3", "3 'LANG' 1 'C' 3 2 1 'x' 1")]
    [InlineData("3 0", "3 'LANG' 1 'C' 3 2 1 'x' 1 0 'USER' 1 'joe' 0 'DISPLAY' 1 'h:0'")]
    [InlineData("3 'LANG' 0 'DISPLAY'", "3 'LANG' 1 'C' 0 'DISPLAY' 1 'h:0'")]
    // The example of section 6, but that a variable stands in an answer once.
    [InlineData("0 'USER' 0 'ACCT' 0 3", "0 'USER' 1 'joe' 0 'ACCT' 0 'DISPLAY' 1 'h:0' 3 'LANG' 1 'C' 3 2 1 'x' 1")]
    [InlineData("0 'USER' 3 'USER' 0 'USER'", "0 'USER' 1 'joe'")]
    // The type is the one that was asked for.
    [InlineData("3 'USER' 0 'LANG'", "3 'USER' 1 'joe' 0 'LANG' 1 'C'")]
    // Names that the application did not give, each as often as it comes.
    [InlineData("0 'ACCT' 0 'ACCT'", "0 'ACCT' 0 'ACCT'")]
    [InlineData("3 'lang' 3 'LAN' 3 'LANGS'", "3 'lang' 3 'LAN' 3 'LANGS'")]
    // The process has this one on every system, and the server learns nothing of it.
    [InlineData("3 'PATH'", "3 'PATH'")]
    [InlineData("'USER' 1 'x' 0 'USER'", "0 'USER' 1 'joe'")]
    [InlineData("'USER'", "")]
    [InlineData("2 0 'USER' 3 'LANG'", "3 'LANG' 1 'C'")]
    // Behind an ESC any byte is a part of the name.
    [InlineData("3 2 1 2 'x'", "3 2 1 'x' 1")]
    [InlineData("3 'a' 2 'b'", "3 'ab'")]
    [InlineData("3 'a' 2", "3 'a'")]
    // A name that is more than a word gets no answer, and the others in the request do.
    [InlineData("3 13 'reboot' 13", "")]
    [InlineData("0 'USER' 3 'a' 2 0 'b' 3 'LAN'", "0 'USER' 1 'joe' 3 'LAN'")]
    public void The_variables_are_answered_as_they_are_asked_for(string request, string answer) =>
        TelnetTrial.Expect(
            Silent with
            {
                Environment = TelnetTrial.Variables,
            },
            $"DO NEW-ENVIRON, SB NEW-ENVIRON SEND {request}",
            text: "",
            $"WILL NEW-ENVIRON, SB NEW-ENVIRON IS {answer}"
        );

    // What asks may be a text on its way to the screen, where the far end is a shell that lets a 255 through. The answer is typed
    // into that shell, so a name of the asker's choice comes back only when it is made of letters, digits and `_`.
    [Fact]
    public void A_name_that_a_shell_could_run_does_not_come_back()
    {
        const string Word = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_";
        TelnetSettings settings = Silent with { Environment = TelnetTrial.Variables };
        for (int value = 0; value <= 255; value++)
        {
            string answer = Word.Contains((char)value, StringComparison.Ordinal) ? $" 3 'A' {value}" : "";
            TelnetTrial.Expect(
                settings,
                $"DO NEW-ENVIRON, SB NEW-ENVIRON SEND 3 'A' 2 {value}",
                text: "",
                $"WILL NEW-ENVIRON, SB NEW-ENVIRON IS{answer}"
            );
        }
    }

    // Section 5 of the RFC. Any other name is a USERVAR, and the case of the letters counts.
    [Fact]
    public void Six_names_are_well_known()
    {
        string[] known = ["USER", "JOB", "ACCT", "PRINTER", "SYSTEMTYPE", "DISPLAY"];
        var variables = new Dictionary<string, string> { ["user"] = "me" };
        foreach (string name in known)
        {
            variables.Add(name, "me");
        }

        variables.Add("TERM", "me");

        TelnetTrial.Expect(
            Silent with
            {
                Environment = variables,
            },
            "DO NEW-ENVIRON, SB NEW-ENVIRON SEND 0, SB NEW-ENVIRON SEND 3",
            text: "",
            $"WILL NEW-ENVIRON, SB NEW-ENVIRON IS {string.Join(' ', known.Select(name => $"0 '{name}' 1 'me'"))}, "
                + "SB NEW-ENVIRON IS 3 'user' 1 'me' 3 'TERM' 1 'me'"
        );
    }

    [Fact]
    public void A_variable_is_utf_8_and_comes_again_in_the_next_answer()
    {
        var variables = new Dictionary<string, string> { ["é\u0003"] = "\0ÿ\u0002" };
        const string Answer = "SB NEW-ENVIRON IS 3 195 169 2 3 1 2 0 195 191 2 2";

        TelnetTrial.Expect(
            Silent with
            {
                Environment = variables,
            },
            "DO NEW-ENVIRON, SB NEW-ENVIRON SEND, SB NEW-ENVIRON SEND 3 195 169 2 3",
            text: "",
            $"WILL NEW-ENVIRON, {Answer}, {Answer}"
        );
    }

    // As text, as text without a line feed behind a return, and in binary.
    [Theory]
    [InlineData(@"'abc\n'", @"'abc\n'", @"'abc\n'", @"'abc\n'")]
    [InlineData(@"'\r'", @"'\r\n'", @"'\r\0'", @"'\r'")]
    [InlineData(@"'\r\n'", @"'\r\n'", @"'\r\n'", @"'\r\n'")]
    [InlineData(@"'\r\r\n\r'", @"'\r\n\r\n\r\n'", @"'\r\0\r\n\r\0'", @"'\r\r\n\r'")]
    [InlineData(@"'\n\ra'", @"'\n\r\na'", @"'\n\r\0a'", @"'\n\ra'")]
    [InlineData(@"'\r\0'", @"'\r\n\0'", @"'\r\0\0'", @"'\r\0'")]
    [InlineData("#FF, 'a', #FFFF", "#FFFF, 'a', #FFFFFFFF", "#FFFF, 'a', #FFFFFFFF", "#FFFF, 'a', #FFFFFFFF")]
    [InlineData("#FF0DFF0D0A", "#FFFF0D0AFFFF0D0A", "#FFFF0D00FFFF0D0A", "#FFFF0DFFFF0D0A")]
    [InlineData(
        "#010203090B1B7F809BC3A9F0FE",
        "#010203090B1B7F809BC3A9F0FE",
        "#010203090B1B7F809BC3A9F0FE",
        "#010203090B1B7F809BC3A9F0FE"
    )]
    public void What_is_sent_takes_the_form_of_the_protocol(string data, string text, string withZero, string binary)
    {
        CheckSent(Silent, isBinary: false, data, text);
        CheckSent(Silent with { LineFeedAfterReturn = false }, isBinary: false, data, withZero);
        CheckSent(Silent, isBinary: true, data, binary);
        CheckSent(Silent with { LineFeedAfterReturn = false }, isBinary: true, data, binary);
    }

    [Fact]
    public void Nothing_is_taken_once_the_limit_is_reached()
    {
        using var session = new TelnetSession(Silent);
        using var output = new WireBuffer();

        Assert.Equal(3, session.Encode("abcd"u8, output, 3));
        Assert.Equal(0, session.Encode("d"u8, output, 3));
        Assert.Equal(0, session.Encode("d"u8, output, 0));
        Assert.Equal(0, session.Encode([], output, 100));
        Assert.Equal("'abc'", TelnetScript.Format(output.Span));
    }

    // A line end is one only within a write.
    [Fact]
    public void A_line_feed_that_comes_in_the_next_write_is_another()
    {
        using var session = new TelnetSession(Silent);
        using var output = new WireBuffer();

        session.Encode("\r"u8, output, 100);
        session.Encode("\n"u8, output, 100);

        Assert.Equal(@"'\r\n\n'", TelnetScript.Format(output.Span));
    }

    // What this side sends changes with its own consent, which stands before it in the same buffer.
    [Fact]
    public void Binary_begins_and_ends_with_this_sides_word()
    {
        using var session = new TelnetSession(Silent);
        using var output = new WireBuffer();

        session.Encode("\r"u8, output, 100);
        session.Decode(TelnetScript.Parse("DO BINARY"), output);
        session.Encode("\r"u8, output, 100);
        session.Decode(TelnetScript.Parse("DONT BINARY"), output);
        session.Encode("\r"u8, output, 100);

        Assert.Equal(@"'\r\n', WILL BINARY, '\r', WONT BINARY, '\r\n'", TelnetScript.Format(output.Span));
    }

    [Fact]
    public void An_offer_of_binary_changes_nothing_until_it_is_accepted()
    {
        using var session = new TelnetSession(new TelnetSettings { RequestBinary = true });
        using var output = new WireBuffer();
        session.Start(output);
        output.Reset();

        session.Encode("\r"u8, output, 100);
        session.Decode(TelnetScript.Parse("DO BINARY"), output);
        session.Encode("\r"u8, output, 100);

        Assert.Equal(@"'\r\n\r'", TelnetScript.Format(output.Span));
    }

    // Where a return goes out with a zero behind it, and in binary, a server that keeps to the protocol reads the very bytes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Any_bytes_arrive_as_they_were_sent(bool isBinary)
    {
        byte[] alphabet = [255, 255, 13, 13, 10, 0, 0, 65];
        var random = new Random(1);
        using var sender = new TelnetSession(Silent with { LineFeedAfterReturn = false });
        using var receiver = new TelnetSession(Silent);
        using var output = new WireBuffer();
        using var answers = new WireBuffer();
        if (isBinary)
        {
            sender.Decode(TelnetScript.Parse("DO BINARY"), answers);
            receiver.Decode(TelnetScript.Parse("WILL BINARY"), answers);
        }

        for (int run = 0; run < 300; run++)
        {
            byte[] data = new byte[random.Next(1, 60)];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = random.Next(4) == 0 ? (byte)random.Next(256) : alphabet[random.Next(alphabet.Length)];
            }

            output.Reset();
            Assert.Equal(data.Length, sender.Encode(data, output, int.MaxValue));
            byte[] sent = output.Span.ToArray();
            int length = receiver.Decode(sent, answers);

            Assert.Equal(TelnetScript.Format(data), TelnetScript.Format(sent.AsSpan(0, length)));
        }
    }

    [Fact]
    public void A_command_is_an_iac_and_its_code()
    {
        using var session = new TelnetSession(Silent);
        using var output = new WireBuffer();

        session.Command(TelnetCodes.Brk, output);
        session.Command(TelnetCodes.Ayt, output);

        Assert.Equal("BRK, AYT", TelnetScript.Format(output.Span));
    }

    // A request of every kind, a new size and a line that was typed.
    [Fact]
    public void Reading_and_writing_allocate_nothing()
    {
        using var session = new TelnetSession(new TelnetSettings { Environment = TelnetTrial.Variables });
        using var output = new WireBuffer();
        session.Start(output);
        byte[] server = TelnetScript.Parse(
            "'login: ', NOP, DONT NAWS, DO NAWS, WILL ECHO, WONT ECHO, WILL 99, SB TTYPE SEND, SB TSPEED SEND, "
                + "SB NEW-ENVIRON SEND 3 'LANG' 0 'ACCT' 0, SB NEW-ENVIRON SEND"
        );
        byte[] data = new byte[server.Length];

        // Twice, because only the first round has the offers' answers in it.
        Exchange();
        Exchange();

        long allocated = AllocatedBytes.Of(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                Exchange();
            }
        });

        Assert.Equal(0, allocated);

        void Exchange()
        {
            output.Reset();
            server.CopyTo(data, 0);
            session.Decode(data, output);
            session.Resize(new TerminalSize(100, 30), output);
            session.Encode("ls\r"u8, output, 65_536);
        }
    }

    // In steps of any size. A step ends at its limit, or one byte behind it where the last two belong together.
    private static void CheckSent(TelnetSettings settings, bool isBinary, string data, string expected)
    {
        byte[] bytes = TelnetScript.Parse(data);
        byte[] sent = TelnetScript.Parse(expected);
        for (int step = 1; step <= sent.Length + 1; step++)
        {
            using var session = new TelnetSession(settings);
            using var output = new WireBuffer();
            if (isBinary)
            {
                session.Decode(TelnetScript.Parse("DO BINARY"), output);
                output.Reset();
            }

            ReadOnlySpan<byte> rest = bytes;
            while (!rest.IsEmpty)
            {
                int limit = output.Length + step;
                int taken = session.Encode(rest, output, limit);
                Assert.InRange(taken, 1, rest.Length);
                rest = rest[taken..];
                Assert.InRange(output.Length, rest.IsEmpty ? 1 : limit, limit + 1);
            }

            Assert.Equal(TelnetScript.Format(sent), TelnetScript.Format(output.Span));
        }
    }
}
