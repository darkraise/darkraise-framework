using Darkraise.Remote;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// Which side does what: the offers, the answers to what a server asks for and refuses, the mode that comes of them, the size,
// and that every exchange ends with both sides of one mind.
public sealed class TelnetNegotiationTests
{
    private const string Offers = "DO SGA, WILL SGA, DO ECHO, WILL NAWS, WILL TTYPE, WILL TSPEED";
    private const string Size = "SB NAWS 0 80 0 24";

    private static readonly TelnetSettings Offering = new();
    private static readonly TelnetSettings Silent = new() { OfferOptions = false };

    [Theory]
    [InlineData(true, false, false, Offers)]
    [InlineData(true, true, false, Offers + ", WILL NEW-ENVIRON")]
    [InlineData(true, false, true, Offers + ", WILL BINARY, DO BINARY")]
    [InlineData(true, true, true, Offers + ", WILL NEW-ENVIRON, WILL BINARY, DO BINARY")]
    [InlineData(false, true, true, "")]
    public void The_offers_go_out_in_their_order(bool offers, bool hasVariables, bool wantsBinary, string expected)
    {
        var settings = new TelnetSettings
        {
            OfferOptions = offers,
            RequestBinary = wantsBinary,
            Environment = hasVariables ? TelnetTrial.Variables : Silent.Environment,
        };
        using var session = new TelnetSession(settings);
        using var output = new WireBuffer();

        session.Start(output);

        Assert.Equal(expected, TelnetScript.Format(output.Span));
        Assert.Equal(new TelnetMode(), session.Mode);
    }

    // What is off gets an answer each time it is asked for, and none when it is refused. What is on gets one only when it ends.
    [Fact]
    public void Every_option_is_answered_by_what_holds()
    {
        const byte Binary = 0;
        const byte Echo = 1;
        const byte Sga = 3;
        const byte Naws = 31;
        byte[] allowed = [Binary, Echo, Sga];
        byte[] performed = [Binary, Sga, 24, Naws, 32, 39];
        TelnetSettings settings = Silent with { Environment = TelnetTrial.Variables };
        for (int option = 0; option < 256; option++)
        {
            string refusals = $"DONT {option}, DONT {option}, DONT {option}";
            TelnetTrial.Expect(
                settings,
                $"WONT {option}, WILL {option}, WILL {option}, WONT {option}, WONT {option}, WILL {option}",
                text: "",
                Array.IndexOf(allowed, (byte)option) >= 0 ? $"DO {option}, DONT {option}, DO {option}" : refusals,
                new TelnetMode
                {
                    ServerEchoes = option == Echo,
                    CharacterAtATime = option == Sga,
                    BinaryToClient = option == Binary,
                }
            );

            refusals = $"WONT {option}, WONT {option}, WONT {option}";
            string consent = option == Naws ? $"WILL {option}, {Size}" : $"WILL {option}";
            TelnetTrial.Expect(
                settings,
                $"DONT {option}, DO {option}, DO {option}, DONT {option}, DONT {option}, DO {option}",
                text: "",
                Array.IndexOf(performed, (byte)option) >= 0 ? $"{consent}, WONT {option}, {consent}" : refusals,
                new TelnetMode { BinaryToServer = option == Binary }
            );
        }
    }

    [Fact]
    public void Without_variables_their_option_is_refused()
    {
        TelnetTrial.Expect(Silent, "DO NEW-ENVIRON, SB NEW-ENVIRON SEND", text: "", "WONT NEW-ENVIRON");
        TelnetTrial.Expect(Offering, "DO NEW-ENVIRON, SB NEW-ENVIRON SEND", text: "", "WONT NEW-ENVIRON");
    }

    // The offers have gone out before. What a server says to one settles it, and a refusal is final until the server itself asks.
    [Theory]
    [InlineData("WILL SGA, DO SGA, WILL ECHO, DO TTYPE, DO TSPEED", "", true, true)]
    [InlineData("WONT SGA, DONT SGA, WONT ECHO, DONT NAWS, DONT TTYPE, DONT TSPEED", "", false, false)]
    [InlineData("DO NAWS, DO NAWS", Size, false, false)]
    [InlineData("DONT NAWS, DO NAWS, DONT NAWS", "WILL NAWS, " + Size + ", WONT NAWS", false, false)]
    [InlineData("WONT ECHO, WONT ECHO, WILL ECHO", "DO ECHO", true, false)]
    [InlineData("WILL SGA, WILL SGA, WONT SGA, WILL SGA", "DONT SGA, DO SGA", false, true)]
    [InlineData("DO ECHO", "WONT ECHO", false, false)]
    public void The_answer_to_an_offer_gets_none(string server, string answers, bool echoes, bool isCharacter) =>
        TelnetTrial.Expect(
            Offering,
            server,
            text: "",
            answers,
            new TelnetMode { ServerEchoes = echoes, CharacterAtATime = isCharacter }
        );

    // The mode says what holds and not what is offered, also when the server has answered another offer only.
    [Theory]
    [InlineData("DO TTYPE", "", false, false)]
    [InlineData("DO BINARY, WILL BINARY", "", true, true)]
    [InlineData("DONT BINARY, WILL BINARY", "", false, true)]
    [InlineData("DO BINARY, WONT BINARY", "", true, false)]
    [InlineData("DO BINARY, WILL BINARY, DONT BINARY", "WONT BINARY", false, true)]
    public void Binary_may_be_agreed_in_one_direction_alone(string server, string answers, bool toServer, bool toClient) =>
        TelnetTrial.Expect(
            Offering with
            {
                RequestBinary = true,
            },
            server,
            text: "",
            answers,
            new TelnetMode { BinaryToServer = toServer, BinaryToClient = toClient }
        );

    [Fact]
    public void The_answers_to_one_read_have_the_order_of_the_requests() =>
        TelnetTrial.Expect(
            Silent,
            "DO NAWS, WILL ECHO, 'login: ', DO 99, DO TTYPE, SB TTYPE SEND, WILL 98",
            "'login: '",
            "WILL NAWS, " + Size + ", DO ECHO, WONT 99, WILL TTYPE, SB TTYPE IS 'XTERM-256COLOR', DONT 98",
            new TelnetMode { ServerEchoes = true }
        );

    // Two numbers of 16 bits, the high byte first, of which 0 says that the number is not known (RFC 1073). The first three are
    // examples of the RFC.
    [Theory]
    [InlineData(80, 24, "0 80 0 24")]
    [InlineData(80, 64, "0 80 0 64")]
    [InlineData(300, 24, "1 44 0 24")]
    [InlineData(0, 0, "0 0 0 0")]
    [InlineData(255, 511, "0 255 1 255")]
    [InlineData(65_535, 65_280, "255 255 255 0")]
    public void A_size_is_four_bytes(int columns, int rows, string data)
    {
        TelnetSettings settings = Silent with { Size = new TerminalSize(columns, rows, PixelWidth: 1, PixelHeight: 2) };

        TelnetTrial.Expect(settings, "DO NAWS", text: "", $"WILL NAWS, SB NAWS {data}");
    }

    [Fact]
    public void A_new_size_goes_out_while_the_server_wants_sizes()
    {
        using var session = new TelnetSession(Offering);
        using var output = new WireBuffer();
        session.Start(output);
        Assert.Equal(Offers, Written());

        session.Resize(new TerminalSize(100, 30), output);
        Assert.Equal("", Written());
        session.Decode(TelnetScript.Parse("DO NAWS"), output);
        Assert.Equal("SB NAWS 0 100 0 30", Written());
        session.Resize(new TerminalSize(255, 43, PixelWidth: 1_020, PixelHeight: 860), output);
        Assert.Equal("SB NAWS 0 255 0 43", Written());
        session.Decode(TelnetScript.Parse("DONT NAWS"), output);
        Assert.Equal("WONT NAWS", Written());
        session.Resize(new TerminalSize(90, 20), output);
        Assert.Equal("", Written());
        session.Decode(TelnetScript.Parse("DO NAWS"), output);
        Assert.Equal("WILL NAWS, SB NAWS 0 90 0 20", Written());

        string Written()
        {
            string written = TelnetScript.Format(output.Span);
            output.Reset();
            return written;
        }
    }

    // Every interleaving of a session with a server that changes its mind up to five times, for each direction of an option, one
    // that is agreed to and one that is refused. The session hears all of its history again at each step, so nothing is taken
    // for granted about what it remembers.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_exchange_is_endless_and_both_sides_end_of_one_mind(bool isBsd)
    {
        foreach (bool isServers in new[] { true, false })
        {
            byte agreed = isServers ? TelnetCodes.Echo : TelnetCodes.Ttype;
            foreach (bool serverAgrees in new[] { true, false })
            {
                Explore(new Exchange(isBsd, isServers, serverAgrees, Offers: true, agreed), endsOn: true);
                Explore(new Exchange(isBsd, isServers, serverAgrees, Offers: false, agreed), endsOn: true);
                Explore(new Exchange(isBsd, isServers, serverAgrees, Offers: false, Option: 99), endsOn: false);
            }
        }
    }

    private static void Explore(Exchange exchange, bool endsOn)
    {
        var first = new Moment("", default, exchange.Offers ? "+" : "", "", Changes: 5);
        var seen = new HashSet<Moment> { first };
        var waiting = new Queue<Moment>(seen);
        var ends = new HashSet<bool>();
        while (waiting.TryDequeue(out Moment now))
        {
            Assert.True(now.Heard.Length < 40, $"{exchange} goes on without end: {now}");
            foreach (Moment next in Next(exchange, now))
            {
                if (seen.Add(next))
                {
                    waiting.Enqueue(next);
                }
            }

            if (now.ToServer.Length == 0 && now.ToClient.Length == 0)
            {
                // A session answers the end of what is on, and of nothing else.
                bool isOn = exchange.Answer(now.Heard + "-").Length > 0;
                bool isOnThere = exchange.IsBsd ? now.Server.Flag : now.Server.State == State.Yes;
                Assert.True(isOn == isOnThere, $"{exchange} ends with two minds: {now}");
                ends.Add(isOn);
            }
        }

        Assert.Contains(false, ends);
        Assert.Equal(endsOn, ends.Contains(true));
    }

    private static IEnumerable<Moment> Next(Exchange exchange, Moment now)
    {
        if (now.ToServer.Length > 0)
        {
            bool isYes = now.ToServer[0] == '+';
            (Half server, string sent) = exchange.IsBsd
                ? HearAsBsd(now.Server, isYes, exchange.ServerAgrees)
                : HearAsRfc1143(now.Server, isYes, exchange.ServerAgrees);
            yield return now with
            {
                Server = server,
                ToServer = now.ToServer[1..],
                ToClient = now.ToClient + sent,
            };
        }

        if (now.ToClient.Length > 0)
        {
            string heard = now.Heard + now.ToClient[0];
            yield return now with
            {
                Heard = heard,
                ToClient = now.ToClient[1..],
                ToServer = now.ToServer + exchange.Answer(heard),
            };
        }

        foreach (bool isYes in new[] { true, false })
        {
            (Half Next, string Sent)? change = exchange.IsBsd ? AskAsBsd(now.Server, isYes) : AskAsRfc1143(now.Server, isYes);
            if (now.Changes > 0 && change is { } asked)
            {
                yield return now with
                {
                    Server = asked.Next,
                    ToClient = now.ToClient + asked.Sent,
                    Changes = now.Changes - 1,
                };
            }
        }
    }

    // RFC 1143 section 7: what a server does that hears of a WILL or a DO, or of a WONT or a DONT, and one that wants a change.
    // Flag is the queue bit there: meanwhile the opposite was asked for.
    private static (Half Next, string Sent) HearAsRfc1143(Half half, bool isYes, bool agrees) =>
        (half.State, half.Flag, isYes) switch
        {
            (State.No, _, true) => agrees ? (new Half(State.Yes), "+") : (half, "-"),
            (State.Yes, _, false) => (new Half(State.No), "-"),
            (State.WantNo, true, true) => (new Half(State.Yes), ""),
            (State.WantNo, true, false) => (new Half(State.WantYes), "+"),
            (State.WantNo, false, _) => (new Half(State.No), ""),
            (State.WantYes, true, true) => (new Half(State.WantNo), "-"),
            (State.WantYes, false, true) => (new Half(State.Yes), ""),
            (State.WantYes, _, false) => (new Half(State.No), ""),
            _ => (half, ""),
        };

    private static (Half Next, string Sent)? AskAsRfc1143(Half half, bool isYes) =>
        (half.State, half.Flag, isYes) switch
        {
            (State.No, _, true) => (new Half(State.WantYes), "+"),
            (State.Yes, _, false) => (new Half(State.WantNo), "-"),
            (State.WantNo, false, true) or (State.WantYes, false, false) => (half with { Flag = true }, ""),
            (State.WantNo, true, false) or (State.WantYes, true, true) => (half with { Flag = false }, ""),
            _ => null,
        };

    // The servers of BSD's line do not wait for the answer to one request before they make the next. They count the requests that
    // have none yet, and act on what they hear once all have. Flag is the state they want.
    private static (Half Next, string Sent) HearAsBsd(Half half, bool isYes, bool agrees)
    {
        int unanswered = half.Unanswered;
        if (unanswered > 0)
        {
            unanswered--;
            if (unanswered > 0 && isYes == (half.State == State.Yes))
            {
                unanswered--;
            }
        }

        bool wants = half.Flag;
        string sent = "";
        if (unanswered == 0 && isYes != wants)
        {
            if (agrees || !isYes)
            {
                wants = isYes;
            }
            else
            {
                unanswered++;
            }

            sent = wants ? "+" : "-";
        }

        return (new Half(isYes ? State.Yes : State.No, wants, unanswered), sent);
    }

    private static (Half Next, string Sent)? AskAsBsd(Half half, bool isYes) =>
        isYes == half.Flag || (half.Unanswered == 0 && isYes == (half.State == State.Yes))
            ? null
            : (half with { Flag = isYes, Unanswered = half.Unanswered + 1 }, isYes ? "+" : "-");

    private enum State
    {
        No,
        WantNo,
        WantYes,
        Yes,
    }

    // What a server keeps of one direction of an option.
    private readonly record struct Half(State State, bool Flag = false, int Unanswered = 0);

    // What the session has heard so far, what the server keeps, what is under way each way, and how often the server may still
    // change its mind. '+' stands for WILL or DO and '-' for WONT or DONT.
    private readonly record struct Moment(string Heard, Half Server, string ToServer, string ToClient, int Changes);

    private sealed record Exchange(bool IsBsd, bool IsServers, bool ServerAgrees, bool Offers, byte Option)
    {
        // What a new session answers to the last word of what it hears.
        public string Answer(string heard)
        {
            using var session = new TelnetSession(Offers ? Offering : Silent);
            using var output = new WireBuffer();
            session.Start(output);
            foreach (char word in heard)
            {
                output.Reset();
                byte verb =
                    word == '+'
                        ? (IsServers ? TelnetCodes.Will : TelnetCodes.Do)
                        : (IsServers ? TelnetCodes.Wont : TelnetCodes.Dont);
                session.Decode([TelnetCodes.Iac, verb, Option], output);
            }

            return output.Length == 0 ? ""
                : output.Span[1] is TelnetCodes.Will or TelnetCodes.Do ? "+"
                : "-";
        }
    }
}
