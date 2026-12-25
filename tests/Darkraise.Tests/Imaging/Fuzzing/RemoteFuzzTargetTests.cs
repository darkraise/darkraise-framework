using System.Buffers.Binary;
using System.Formats.Asn1;
using System.Numerics;
using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Remote;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The targets of the Remote module: their seeds pass, and so do the inputs that cost them the most. FuzzReplayTests replays
// their corpora, and FuzzStoreTests checks their stores.
public sealed class RemoteFuzzTargetTests
{
    // What costs each target the most, in one of its budgets or in time, found by measuring.
    private static readonly (string Target, Func<byte[]> Input)[] Dearest =
    [
        ("remote-connections-proxies", StatusLineWithoutEnd),
        ("remote-ssh-keys-public", BlobOfUnknownType),
        ("remote-ssh-keys-public", LineOfUnknownType),
        ("remote-ssh-keys-public", LongestPublicKey),
        ("remote-ssh-keys-private", LongestPrivateKey),
        ("remote-ssh-knownhosts-file", KeysThatCannotBeRead),
        ("remote-ssh-knownhosts-file", KeysOfUnknownType),
        ("remote-ssh-transport-packets", LinesOfControlCharacters),
        ("remote-ssh-transport-packets", ListsOfManyNames),
        ("remote-ssh-transport-packets", MessagesAnsweredOneByOne),
        ("remote-ssh-agent-messages", ListOfBrokenKeys),
        ("remote-ssh-agent-messages", LongestSignatures),
        ("remote-ssh-authentication-messages", QuestionsOfManyPrompts),
        ("remote-ssh-authentication-messages", ListOfManyMethods),
        ("remote-ssh-channels-messages", OutputOnReopenedChannels),
        ("remote-ssh-channels-messages", ChannelsClosedAndOpened),
        ("remote-ssh-forwarding-requests", LongestForwardedAddress),
        ("remote-ssh-forwarding-requests", RequestsOfOneByte),
        ("remote-ssh-configuration-files", OptionsThatNobodyKnows),
        ("remote-ssh-configuration-files", PatternsThatTakeNothingAway),
        ("remote-sftp-replies", ListingOfShortNames),
        ("remote-telnet-stream", SizeAskedForAgainAndAgain),
        ("remote-telnet-stream", RequestsForEveryVariable),
    ];

    private static readonly string[] Ids =
    [
        .. FuzzTargets.All.Select(target => target.Id).Where(id => id.StartsWith("remote-", StringComparison.Ordinal)),
    ];

    public static TheoryData<string> Targets => [.. Ids];

    public static IEnumerable<TheoryDataRow<string, string>> DearestInputs() =>
        Dearest.Select(row => new TheoryDataRow<string, string>(row.Target, row.Input.Method.Name));

    [Fact]
    public void Every_target_has_its_dearest_input() => Assert.Equal(Ids, Dearest.Select(row => row.Target).Distinct());

    [Theory]
    [MemberData(nameof(DearestInputs))]
    public void The_dearest_input_passes_within_the_budgets(string id, string input)
    {
        byte[] bytes = Dearest.Single(row => row.Target == id && row.Input.Method.Name == input).Input();

        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(Find(id), bytes, FuzzOracle.TheoryDeadline);

        AssertPass(verdict, input);

        // A target returns at once from an input that is longer than it takes, which would pass here too.
        long bytesTaken = verdict.BufferBytes + verdict.HeapBytes;
        Assert.True(bytesTaken > 4_096, $"The run took {bytesTaken} bytes for {bytes.Length} bytes of input.");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void The_seeds_pass_and_not_all_of_them_are_refused(string id)
    {
        FuzzTarget target = Find(id);
        using var oracle = new FuzzOracle();
        int whole = 0;
        foreach (string seed in Directory.EnumerateFiles(VerificationAssets.Path($"fuzz/{id}/seeds")))
        {
            FuzzVerdict verdict = oracle.Evaluate(target, File.ReadAllBytes(seed), FuzzOracle.TheoryDeadline);

            AssertPass(verdict, Path.GetFileName(seed));
            whole += verdict.ExceptionType is null ? 1 : 0;
        }

        Assert.True(whole > 0, "No seed gets through its target.");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void Only_a_failure_of_the_module_is_a_refusal(string id)
    {
        Func<Exception, bool>? expected = Find(id).Expected;

        Assert.NotNull(expected);
        Assert.True(expected(new RemoteProtocolException("refused")));
        Assert.False(expected(new IOException("the base of the module's failures")));
        Assert.False(expected(new InvalidOperationException("a broken promise")));
    }

    [Fact]
    public void A_request_of_the_module_counts_against_the_budget()
    {
        static FuzzTarget Asking(int length) =>
            new(
                "remote-counted",
                [RemoteRun.Prefix],
                [],
                RemoteRun.Budgets(4_096),
                null,
                true,
                (_, _) => RemoteRun.Counted(() => RemoteBuffers.Return(RemoteBuffers.Rent(length))),
                RemoteRun.IsExpected
            );
        using var oracle = new FuzzOracle();

        FuzzVerdict within = oracle.Evaluate(Asking(4_096), default, FuzzOracle.TheoryDeadline);
        FuzzVerdict over = oracle.Evaluate(Asking(4_097), default, FuzzOracle.TheoryDeadline);

        Assert.Equal(FuzzKind.Pass, within.Kind);
        Assert.Equal(4_096, within.MaxRequestBytes);
        Assert.Equal(FuzzKind.Overcap, over.Kind);
        Assert.Equal(4_097, over.MaxRequestBytes);
    }

    // The buffer of an HTTP proxy's answer doubles up to its limit, once for each of the two ways to read it.
    private static byte[] StatusLineWithoutEnd() =>
        Filled(RemoteProxiesTarget.MaxInputBytes, [2, 1, .. "HTTP/1.1 200 "u8], "a"u8);

    // What nobody knows is copied as it is.
    private static byte[] BlobOfUnknownType() => Filled(1 + RemotePublicKeyTarget.MaxInputBytes, [0, .. Text("x"u8)], [0]);

    private static byte[] LineOfUnknownType()
    {
        string blob = Convert.ToBase64String([.. Text("x"u8), .. new byte[12_280]]);
        return [1, .. "x "u8, .. Encoding.ASCII.GetBytes(blob)];
    }

    // 16,384 bits, and the longest exponent.
    private static byte[] LongestPublicKey() => [0, .. Text("ssh-rsa"u8), .. Text([0, .. Ones(8)]), .. Text([0, .. Ones(2_048)])];

    // A PKCS#1 file, which has to be read twice, because nothing in it shows the public half beforehand. Its numbers belong
    // together, so that the work is done to the end, although p and q are no primes.
    private static byte[] LongestPrivateKey()
    {
        BigInteger e = 65_537;
        BigInteger p = (BigInteger.One << 8_192) - 1;
        BigInteger q = p - 2;
        BigInteger phi = (p - 1) * (q - 1);
        BigInteger d = (((e - BigInteger.ModPow(phi, e - 2, e)) * phi) + 1) / e;
        BigInteger inverseQ = (p - 1) / 2;
        BigInteger[] numbers = [0, p * q, e, d, p, q, d % (p - 1), d % (q - 1), inverseQ];
        var file = new AsnWriter(AsnEncodingRules.DER);
        using (file.PushSequence())
        {
            foreach (BigInteger number in numbers)
            {
                file.WriteInteger(number);
            }
        }

        return [4, .. file.Encode()];
    }

    // Each line costs an exception, each time the file is read.
    private static byte[] KeysThatCannotBeRead() => Filled(RemoteKnownHostsTarget.MaxInputBytes, [0], "* a b\n"u8);

    private static byte[] KeysOfUnknownType() => Filled(RemoteKnownHostsTarget.MaxInputBytes, [0], "* x AAAAAXg=\n"u8);

    // What a server says in front of its identification is kept for the message of a failure, made readable.
    private static byte[] LinesOfControlCharacters() =>
        Filled(2 + RemoteTransportTarget.MaxInputBytes, [0, 1], [.. Enumerable.Repeat((byte)1, 63), (byte)'\n']);

    // Two EXT_INFO messages that announce one list of signature algorithms.
    private static byte[] ListsOfManyNames()
    {
        byte[] names = [.. Filled(32_736, [], "a,"u8), .. "aa"u8];
        byte[] message = [7, 0, 0, 0, 1, .. Text("server-sig-algs"u8), .. Text(names)];
        return Filled(2 + RemoteTransportTarget.MaxInputBytes, [1, 1], Announced(message));
    }

    // Each message has a number that no layer knows, and the answer leaves before the next one is read.
    private static byte[] MessagesAnsweredOneByOne() =>
        Filled(2 + RemoteTransportTarget.MaxInputBytes, [0x0B, 1], Announced(200));

    // As many keys as the client takes, each of a known type and with a negative number.
    private static byte[] ListOfBrokenKeys()
    {
        byte[] blob = [.. Text("ssh-rsa"u8), .. Text([1, 0, 1]), .. Text([0x80])];
        byte[] key = [.. Text(blob), .. Text([])];
        int count = RemoteLimits.Default.MaxAgentIdentities;
        byte[] list = [12, .. Number(count), .. Enumerable.Repeat(key, count).SelectMany(bytes => bytes)];
        return [0, 0, .. Text(list)];
    }

    // Answers of the length that the client allows, byte by byte.
    private static byte[] LongestSignatures()
    {
        int length = RemoteLimits.Default.MaxAgentMessageLength;
        byte[] name = Text("ssh-rsa"u8);
        byte[] signature = [.. name, .. Text(new byte[length - 1 - 4 - name.Length - 4])];
        return Filled(2 + RemoteAgentTarget.MaxInputBytes, [1, 1], Text([14, .. Text(signature)]));
    }

    // As many questions in a row as the login takes, each with as many prompts, and that again and again.
    private static byte[] QuestionsOfManyPrompts()
    {
        const int limit = 64;
        byte[] failure = Announced([51, .. Text([]), 0]);
        byte[] question = Announced([
            60,
            .. Text([]),
            .. Text([]),
            .. Text([]),
            .. Number(limit),
            .. new byte[limit * (sizeof(int) + 1)],
        ]);
        return Filled(
            1 + RemoteAuthenticationTarget.MaxInputBytes,
            [1, .. Announced([6, .. Text("ssh-userauth"u8)]), .. failure],
            [.. Enumerable.Repeat(question, limit).SelectMany(bytes => bytes), .. failure]
        );
    }

    // The longest message that the target can play.
    private static byte[] ListOfManyMethods()
    {
        byte[] names = [.. Filled(32_758, [], "a,"u8), (byte)'a'];
        return [1, .. Announced([6, .. Text("ssh-userauth"u8)]), .. Announced([51, .. Text(names), 0])];
    }

    // The client reads in every eighth step only, and each output takes a segment for its first byte. Channel 0 is closed by both
    // sides and opened again, then the server sends to both of its outputs and to channel 1.
    private static byte[] OutputOnReopenedChannels()
    {
        byte[] close = Announced(97, 0, 0, 0, 0);
        byte[] output = Announced(94, 0, 0, 0, 0, 0, 0, 0, 1, (byte)'x');
        byte[] errorOutput = Announced(95, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, (byte)'x');
        byte[] otherOutput = Announced(94, 0, 0, 0, 1, 0, 0, 0, 1, (byte)'x');
        return Filled(
            1 + RemoteChannelsTarget.MaxInputBytes,
            [3],
            [.. close, 0, 0, 8, 0, 0, 28, .. output, .. errorOutput, .. otherOutput, .. otherOutput, 0, 0, 29]
        );
    }

    // The client closes channel 0 and asks for another one in its place, which the server confirms.
    private static byte[] ChannelsClosedAndOpened() => Filled(1 + RemoteChannelsTarget.MaxInputBytes, [1], [0, 0, 8, 0, 0, 28]);

    // Each pair turns the option for the terminal's size on, which is answered with the size, and off again.
    private static byte[] SizeAskedForAgainAndAgain() =>
        Filled(1 + RemoteTelnetStreamTarget.MaxInputBytes, [0], [255, 253, 31, 255, 254, 31]);

    // The session has offered its variables, and answers each request with all of them.
    private static byte[] RequestsForEveryVariable() =>
        Filled(1 + RemoteTelnetStreamTarget.MaxInputBytes, [5], [255, 250, 39, 1, 255, 240]);

    // As many names as one message of the server holds, each with one letter, and then a path of bytes that are no text.
    private static byte[] ListingOfShortNames()
    {
        byte[] entry = [.. Text("a"u8), .. Text([]), .. Number(0)];
        int count = (RemoteLimits.SmallestSftpMessageLength - 9) / entry.Length;
        byte[] listing = [104, .. Number(3), .. Number(count), .. Enumerable.Repeat(entry, count).SelectMany(bytes => bytes)];
        byte[] path = [.. Enumerable.Repeat((byte)0xFF, RemoteSftpTarget.MaxInputBytes - listing.Length - 29)];
        byte[] real = [104, .. Number(4), .. Number(1), .. Text(path), .. Text([]), .. Number(0)];
        return [0, 1, .. Text(listing), .. Text(real)];
    }

    // The address of a forwarded connection in the longest text that the target takes, of bytes that are no text.
    private static byte[] LongestForwardedAddress() => [2, .. Text(Ones(65_500)), .. Number(80), .. Text([]), .. Number(1)];

    // Requests to a forwarded agent of a type that is not passed on.
    private static byte[] RequestsOfOneByte() => Filled(1 + RemoteForwardingTarget.MaxInputBytes, [5], [0, 0, 0, 1, 1]);

    // As many lines as a run reads, 16 KiB, each of which is reported. The first one makes it read them twice.
    private static byte[] OptionsThatNobodyKnows() =>
        [
            .. "CanonicalizeHostname yes\n"u8,
            .. Enumerable.Range(0, 4_000).SelectMany(number => Encoding.ASCII.GetBytes($"{number:x3}\n")),
        ];

    // Each of the patterns in the second half is compared with each of the names in the first one.
    private static byte[] PatternsThatTakeNothingAway()
    {
        IEnumerable<string> words = Enumerable
            .Range(0, 2_000)
            .Select(number => $"{number:x3}")
            .Concat(Enumerable.Repeat("-g*", 2_000));
        IEnumerable<string> lines = words.Chunk(500).Select(line => $"SendEnv {string.Join(' ', line)}\n");
        return Encoding.ASCII.GetBytes($"CanonicalizeHostname yes\n{string.Concat(lines)}");
    }

    private static FuzzTarget Find(string id) =>
        FuzzTargets.Find(id) ?? throw new InvalidOperationException($"There is no target {id}.");

    private static void AssertPass(FuzzVerdict verdict, string input) =>
        Assert.True(
            verdict.Kind == FuzzKind.Pass,
            $"{input}: {verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
        );

    // The start, then the unit as often as it fits into the length.
    private static byte[] Filled(int length, ReadOnlySpan<byte> start, ReadOnlySpan<byte> unit)
    {
        int times = (length - start.Length) / unit.Length;
        byte[] input = new byte[start.Length + (times * unit.Length)];
        start.CopyTo(input);
        for (int at = start.Length; at < input.Length; at += unit.Length)
        {
            unit.CopyTo(input.AsSpan(at));
        }

        return input;
    }

    private static byte[] Ones(int length) => [.. Enumerable.Repeat((byte)0xFF, length)];

    private static byte[] Number(int value)
    {
        byte[] bytes = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    // A string of the SSH protocol, which its length stands in front of.
    private static byte[] Text(ReadOnlySpan<byte> value) => [.. Number(value.Length), .. value];

    // A message of a script, behind its length in two bytes.
    private static byte[] Announced(params ReadOnlySpan<byte> message) =>
        [(byte)(message.Length >> 8), (byte)message.Length, .. message];
}
