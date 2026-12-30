using System.Collections.ObjectModel;
using Darkraise.Remote;
using Darkraise.Remote.Telnet;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-telnet-stream</c> target: a selector byte, then what a Telnet server sends. Bit 0 of the selector lets the
/// session offer its options, bit 1 lets it offer <c>BINARY</c> among them, bit 2 gives it variables that a server may ask for.
/// Its four high bits are the size of a cut, less one.
/// </summary>
/// <remarks>
/// One session reads the server's bytes in blocks, a second one reads every block in cuts. A run is a finding when the two do
/// not come to the same text, answers and mode, when an answer is no whole command, when a server gets more than two for an
/// <c>IAC</c>, and when a block's text, sent as an application would send it, is not what a server reads.
/// </remarks>
public static class RemoteTelnetStreamTarget
{
    /// <summary>The longest server's side: a longer one would only repeat what a block shows.</summary>
    public const int MaxInputBytes = 65_536;

    // A terminal reads up to four times as much at once.
    private const int BlockBytes = 4_096;

    // MaxSubnegotiationLength of a run, short enough for many inputs to pass it.
    private const int MaxSubnegotiationBytes = 256;

    // The answers to a block of `IAC DO 31 IAC DONT 31`, or of requests for every variable, are several times as long as the
    // block, in a buffer that doubles as it grows.
    private const long MaxRequest = 65_536;

    private const byte Nul = 0;
    private const byte LineFeed = (byte)'\n';
    private const byte CarriageReturn = (byte)'\r';

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "remote-telnet-stream",
            [RemoteRun.Prefix],
            // The files that the session is made of, not their folder: the terminals beside them do not run here.
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteTelnetStreamTarget.cs",
                "src/Darkraise/Remote/Telnet/ITerminalCodec.cs",
                "src/Darkraise/Remote/Telnet/TelnetCodes.cs",
                "src/Darkraise/Remote/Telnet/TelnetEvent.cs",
                "src/Darkraise/Remote/Telnet/TelnetMode.cs",
                "src/Darkraise/Remote/Telnet/TelnetSession.cs",
                "src/Darkraise/Remote/Telnet/TelnetSettings.cs",
                "src/Darkraise/Remote/TerminalSize.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest),
            null,
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        RemoteRun.Counted(() => Read(input.Span[0], input.Span[1..]));
    }

    private static void Read(byte selector, ReadOnlySpan<byte> server)
    {
        var settings = new TelnetSettings
        {
            OfferOptions = (selector & 1) != 0,
            RequestBinary = (selector & 2) != 0,
            // With a 255 in it, which an answer has to double.
            Size = new TerminalSize(255, 24),
            Environment = (selector & 4) != 0 ? Variables() : ReadOnlyDictionary<string, string>.Empty,
            MaxSubnegotiationLength = MaxSubnegotiationBytes,
        };
        int cut = (selector >> 4) + 1;
        using var whole = new TelnetSession(settings);
        using var divided = new TelnetSession(settings);
        using var answers = new WireBuffer();
        using var sameAnswers = new WireBuffer();
        whole.Start(answers);
        divided.Start(sameAnswers);

        // Two more send the text that comes out, one of them in binary, which the server asks for here.
        var plain = new TelnetSettings { OfferOptions = false, LineFeedAfterReturn = false };
        using var inText = new TelnetSession(plain);
        using var inBinary = new TelnetSession(plain);
        using var sent = new WireBuffer();
        inBinary.Decode([TelnetCodes.Iac, TelnetCodes.Do, TelnetCodes.Binary], sent);

        byte[] block = new byte[BlockBytes];
        byte[] cuts = new byte[BlockBytes];
        while (!server.IsEmpty && whole.Breach is null)
        {
            ReadOnlySpan<byte> received = server[..Math.Min(BlockBytes, server.Length)];
            server = server[received.Length..];
            answers.Reset();
            sameAnswers.Reset();
            long answered = whole.Answers;

            received.CopyTo(block);
            ReadOnlySpan<byte> text = block.AsSpan(0, whole.Decode(block.AsSpan(0, received.Length), answers));
            ReadOnlySpan<byte> sameText = cuts.AsSpan(0, DecodeInCuts(divided, received, cut, cuts, sameAnswers));
            Require(text.SequenceEqual(sameText), "The text is another when the stream is cut.");
            Require(answers.Span.SequenceEqual(sameAnswers.Span), "The answers are others when the stream is cut.");
            Require(whole.Answers == divided.Answers, "The number of answers is another when the stream is cut.");
            Require(whole.Mode == divided.Mode, "The mode is another when the stream is cut.");
            Require((whole.Breach is null) == (divided.Breach is null), "Whether a limit holds is up to how the stream is cut.");

            int commands = CountCommands(answers.Span);
            Require(commands == whole.Answers - answered, "The session does not count the answers it writes.");
            // The command of the first answers may have begun in the block before.
            Require(commands <= 2 * (received.Count(TelnetCodes.Iac) + 1), "A command got more than two answers.");

            CheckSent(inText, text, isBinary: false, cut, sent);
            CheckSent(inBinary, text, isBinary: true, cut, sent);
        }

        if (whole.Breach is { } breach)
        {
            throw breach;
        }
    }

    // A well-known name, a value with bytes that have to be escaped, and a name that starts with one and has no value.
    private static Dictionary<string, string> Variables() =>
        new()
        {
            ["USER"] = "joe",
            ["LANG"] = "C\u0003\u00FF",
            ["\u0001x"] = "",
        };

    // The text of the cuts, side by side in `cuts`: that of each moves to the front of the piece it came in.
    private static int DecodeInCuts(TelnetSession session, ReadOnlySpan<byte> received, int cut, byte[] cuts, WireBuffer answers)
    {
        int length = 0;
        while (!received.IsEmpty && session.Breach is null)
        {
            ReadOnlySpan<byte> piece = received[..Math.Min(cut, received.Length)];
            received = received[piece.Length..];
            piece.CopyTo(cuts.AsSpan(length));
            length += session.Decode(cuts.AsSpan(length, piece.Length), answers);
        }

        return length;
    }

    // Answers are whole commands and nothing else: a verb with its option, or a sub-negotiation in which each 255 stands twice.
    private static int CountCommands(ReadOnlySpan<byte> answers)
    {
        int count = 0;
        while (!answers.IsEmpty)
        {
            Require(answers.Length > 2 && answers[0] == TelnetCodes.Iac, "An answer is no command.");
            int length = 3;
            if (answers[1] == TelnetCodes.Sb)
            {
                byte last = TelnetCodes.Iac;
                while (last != TelnetCodes.Se)
                {
                    Require(last == TelnetCodes.Iac, "A 255 stands alone in an answer.");
                    int iac = answers[length..].IndexOf(TelnetCodes.Iac);
                    Require(iac >= 0 && length + iac + 1 < answers.Length, "An answer has no end.");
                    length += iac + 2;
                    last = answers[length - 1];
                }
            }
            else
            {
                Require(answers[1] is >= TelnetCodes.Will and <= TelnetCodes.Dont, "An answer is another command.");
            }

            answers = answers[length..];
            count++;
        }

        return count;
    }

    // Reads what a session sends for the text as a server does: a 255 stands twice, and in text a return has a line feed or a
    // zero behind it, of which the zero is dropped.
    private static void CheckSent(TelnetSession session, ReadOnlySpan<byte> text, bool isBinary, int step, WireBuffer output)
    {
        output.Reset();
        ReadOnlySpan<byte> rest = text;
        while (!rest.IsEmpty)
        {
            int taken = session.Encode(rest, output, output.Length + step);
            Require(taken > 0, "Nothing is sent although there is room.");
            rest = rest[taken..];
        }

        ReadOnlySpan<byte> sent = output.Span;
        foreach (byte value in text)
        {
            Require(!sent.IsEmpty && sent[0] == value, "A server reads another byte than was sent.");
            sent = sent[1..];
            if (value == TelnetCodes.Iac)
            {
                Require(!sent.IsEmpty && sent[0] == TelnetCodes.Iac, "A 255 is sent alone.");
                sent = sent[1..];
            }
            else if (value == CarriageReturn && !isBinary)
            {
                Require(!sent.IsEmpty && (sent[0] is LineFeed or Nul), "A return is sent alone.");
                sent = sent[0] == Nul ? sent[1..] : sent;
            }
        }

        Require(sent.IsEmpty, "A server reads more than was sent.");
    }

    private static void Require(bool holds, string finding)
    {
        if (!holds)
        {
            throw new InvalidOperationException(finding);
        }
    }
}
