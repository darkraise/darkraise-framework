using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// What servers in use say, and what the client has to answer, byte for byte. Those of Cisco IOS, of a BSD telnetd and of NetBSD
// were seen on hosts that are open to the public. The others are from the sources of the servers, from Cisco's command reference
// and from a log in MikroTik's forum.
public sealed class TelnetTranscriptTests
{
    private const string Offers = "DO SGA, WILL SGA, DO ECHO, WILL NAWS, WILL TTYPE, WILL TSPEED";
    private const string Size = "SB NAWS 0 80 0 24";
    private const string Type = "SB TTYPE IS 'XTERM-256COLOR'";
    private const string Speed = "SB TSPEED IS '38400,38400'";

    private static readonly TelnetMode Keys = new() { ServerEchoes = true, CharacterAtATime = true };
    private static readonly TelnetMode KeysInBinary = Keys with { BinaryToServer = true };
    private static readonly TelnetMode Binary = KeysInBinary with { BinaryToClient = true };

    // What a telnetd of BSD's line and inetutils' say at first: they ask for all they know, and go on when each has its answer.
    private static readonly Turn[] TelnetdOpening =
    [
        new(
            "DO TTYPE, DO TSPEED, DO XDISPLOC, DO NEW-ENVIRON, DO OLD-ENVIRON",
            "WILL TTYPE, WILL TSPEED, WONT XDISPLOC, WONT NEW-ENVIRON, WONT OLD-ENVIRON"
        ),
        new("SB TSPEED SEND, SB TTYPE SEND", $"{Speed}, {Type}"),
        new(
            "WILL SGA, DO ECHO, DO LINEMODE, DO NAWS, WILL STATUS, DO LFLOW",
            $"DO SGA, WONT ECHO, WONT LINEMODE, WILL NAWS, {Size}, DONT STATUS, WONT LFLOW"
        ),
    ];

    private static readonly Transcript[] Table =
    [
        new(
            "cisco-ios",
            [
                new(
                    @"WILL ECHO, WILL SGA, DO TTYPE, DO NAWS, '\r\n\r\nUser Access Verification\r\n\r\nUsername: '",
                    $"DO ECHO, DO SGA, WILL TTYPE, WILL NAWS, {Size}"
                ),
                new("SB TTYPE SEND", Type),
            ],
            "\r\n\r\nUser Access Verification\r\n\r\nUsername: ",
            Keys
        ),
        new(
            "cisco-ios-8-bits",
            [
                new(
                    "WILL ECHO, WILL SGA, WILL BINARY, DO BINARY, DO NAWS",
                    $"DO ECHO, DO SGA, DO BINARY, WILL BINARY, WILL NAWS, {Size}"
                ),
            ],
            "",
            Binary
        ),
        new("inetutils-telnetd", [.. TelnetdOpening, new("WILL ECHO, DO TM, 'login: '", "DO ECHO, WONT TM")], "login: ", Keys),
        // That of a public route server, which does not ask for the timing mark.
        new("bsd-telnetd", [.. TelnetdOpening, new("WILL ECHO, 'login: '", "DO ECHO")], "login: ", Keys),
        new(
            "netbsd-telnetd",
            [
                new("DO AUTHENTICATION", "WONT AUTHENTICATION"),
                new($"WILL ENCRYPT, {TelnetdOpening[0].Says}", $"DONT ENCRYPT, {TelnetdOpening[0].Answer}"),
                TelnetdOpening[1],
                TelnetdOpening[2],
                new("WILL ECHO, DO TM, DO BINARY", "DO ECHO, WONT TM, WILL BINARY"),
                new("'login: '", ""),
            ],
            "login: ",
            KeysInBinary
        ),
        new(
            "mikrotik-routeros",
            [
                new(
                    "DO TTYPE, DO TSPEED, DO XDISPLOC, DO NEW-ENVIRON",
                    "WILL TTYPE, WILL TSPEED, WONT XDISPLOC, WONT NEW-ENVIRON"
                ),
                TelnetdOpening[1],
                new(
                    "WILL SGA, DO ECHO, DO NAWS, WILL STATUS, DO LFLOW",
                    $"DO SGA, WONT ECHO, WILL NAWS, {Size}, DONT STATUS, WONT LFLOW"
                ),
                // It says once more what has been agreed.
                new(@"WILL SGA, WILL ECHO, 'MikroTik v3.23\r\nLogin: '", "DO ECHO"),
            ],
            "MikroTik v3.23\r\nLogin: ",
            Keys
        ),
        new(
            "busybox-telnetd",
            [new("DO ECHO, DO NAWS, WILL ECHO, WILL SGA, 'login: '", $"WONT ECHO, WILL NAWS, {Size}, DO ECHO, DO SGA")],
            "login: ",
            Keys
        ),
        new(
            "busybox-telnetd-old",
            [
                new(
                    "DO ECHO, DO NAWS, DO LFLOW, WILL ECHO, WILL SGA, 'login: '",
                    $"WONT ECHO, WILL NAWS, {Size}, WONT LFLOW, DO ECHO, DO SGA"
                ),
            ],
            "login: ",
            Keys
        ),
        new(
            "qemu-serial",
            [new("WILL ECHO, WILL SGA, WILL BINARY, DO BINARY", "DO ECHO, DO SGA, DO BINARY, WILL BINARY")],
            "",
            Binary
        ),
        // It speaks no Telnet at all.
        new("line-service", [new(@"'220 ready\r\n'", "")], "220 ready\r\n", new TelnetMode()),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Each transcript with the client's offers and without them, and with every byte by itself in both directions as well.
    public static IEnumerable<TheoryDataRow<int, bool, int>> Sessions()
    {
        for (int i = 0; i < Table.Length; i++)
        {
            foreach (bool offers in new[] { false, true })
            {
                foreach (int capacity in new[] { 262_144, 1 })
                {
                    string start = offers ? "offers" : "waits";
                    string cut = capacity == 1 ? "byte-by-byte" : "whole";
                    yield return new(i, offers, capacity) { Key = $"{Table[i].Name}_{start}_{cut}" };
                }
            }
        }
    }

    [Theory(Timeout = BothTerminals.Limit)]
    [MemberData(nameof(Sessions))]
    public async Task A_server_gets_the_answers_it_waits_for(int index, bool offers, int capacity)
    {
        Transcript transcript = Table[index];
        var peer = new TelnetServerPeer(capacity);
        var options = new TelnetTerminalOptions("host.test")
        {
            Route = peer.Route,
            OfferOptions = offers,
            Time = new ManualClock(),
        };
        await using TelnetTerminal terminal = await TelnetTerminal.ConnectAsync(options, Token);
        await peer.ExpectAsync(offers ? Offers : "", Token);
        foreach (Turn turn in transcript.Turns)
        {
            await peer.SendAsync(turn.Says, Token);
            await peer.ExpectAsync(offers ? WithoutOffered(turn.Answer) : turn.Answer, Token);
        }

        // Then the user types a name. That comes next on the wire, so there was no other answer.
        await terminal.WriteAsync("admin\r"u8.ToArray(), Token);
        await peer.ExpectAsync(transcript.Mode.BinaryToServer ? @"'admin\r'" : @"'admin\r\n'", Token);

        peer.End();
        Assert.Equal(transcript.Shown, Encoding.ASCII.GetString(await BothTerminals.ReadToEndAsync(terminal)));
        Assert.Equal(transcript.Mode, terminal.Mode);
        Assert.Equal(new TerminalExit(), await terminal.Completion.WaitAsync(Token));
    }

    // The transcripts are worth what their server notices: other bytes, an end and a silence.
    [Fact(Timeout = BothTerminals.Limit)]
    public async Task The_scripted_server_shows_what_it_missed()
    {
        var peer = new TelnetServerPeer();
        await peer.Wire.First.WriteAsync(TelnetScript.Parse("DO ECHO, WONT TM, WONT 99"), Token);
        await peer.ExpectAsync("DO ECHO", Token);
        await peer.ExpectAsync("", Token);
        InvalidDataException wrong = await Assert.ThrowsAsync<InvalidDataException>(() => peer.ExpectAsync("WILL TM", Token));
        Assert.Equal("The client was to send WILL TM, and it sent WONT TM.", wrong.Message);

        // Behind the bytes that were wrong the next ones still stand.
        peer.Wire.First.EndWriting();
        wrong = await Assert.ThrowsAsync<InvalidDataException>(() => peer.ExpectAsync("WONT 99, 'x'", Token));
        Assert.Equal("The client was to send WONT 99, 'x', and it ended the stream behind WONT 99.", wrong.Message);

        var silent = new TelnetServerPeer();
        using var source = new CancellationTokenSource();
        Task waiting = silent.ExpectAsync("DO ECHO", source.Token);
        await source.CancelAsync();
        wrong = await Assert.ThrowsAsync<InvalidDataException>(() => waiting);
        Assert.Equal("The client was to send DO ECHO, and it had sent nothing when the token was cancelled.", wrong.Message);
    }

    // What the client has offered it does not say a second time when the server agrees.
    private static string WithoutOffered(string answer)
    {
        string[] offered = ["DO SGA", "DO ECHO", "WILL NAWS", "WILL TTYPE", "WILL TSPEED"];
        return string.Join(", ", answer.Split(", ").Where(item => !offered.Contains(item)));
    }

    // What the server says at once, and all that the client answers when it has offered nothing.
    private sealed record Turn(string Says, string Answer);

    // Shown: the text that the terminal reads. Mode: what the two have agreed on in the end.
    private sealed record Transcript(string Name, Turn[] Turns, string Shown, TelnetMode Mode);
}
