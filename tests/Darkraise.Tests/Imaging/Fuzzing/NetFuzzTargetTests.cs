using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The targets of the Net module: their seeds pass, and so do the inputs that cost them the most. FuzzReplayTests replays their
// corpora, and FuzzStoreTests checks their stores.
public sealed class NetFuzzTargetTests
{
    // What costs each target the most, in memory or in time.
    private static readonly (string Target, Func<byte[]> Input)[] Dearest =
    [
        ("net-sse", ShortestEvents),
        ("net-sse", LongestLine),
        ("net-jsonrpc", LinesThatAreNoJson),
        ("net-jsonrpc", ShortestMessages),
        ("net-jsonrpc", ObjectOfManyMembers),
        ("net-jsonrpc", MessageThatIsTooLong),
    ];

    private static readonly string[] Ids =
    [
        .. FuzzTargets.All.Select(target => target.Id).Where(id => id.StartsWith("net-", StringComparison.Ordinal)),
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
        Assert.True(verdict.HeapBytes > bytes.Length, $"The run took {verdict.HeapBytes} bytes for {bytes.Length} of input.");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void The_corpus_passes_and_not_all_of_it_is_refused(string id)
    {
        FuzzTarget target = Find(id);
        using var oracle = new FuzzOracle();
        int whole = 0;
        IEnumerable<string> inputs = Directory
            .EnumerateFiles(VerificationAssets.Path($"fuzz/{id}/corpus"))
            .Where(path => !Path.GetFileName(path).StartsWith('.'));
        foreach (string path in inputs)
        {
            FuzzVerdict verdict = oracle.Evaluate(target, File.ReadAllBytes(path), FuzzOracle.TheoryDeadline);

            AssertPass(verdict, Path.GetFileName(path));
            whole += verdict.ExceptionType is null ? 1 : 0;
        }

        Assert.True(whole > 0, "No input gets through its target.");
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void Only_the_documented_exception_is_a_refusal(string id)
    {
        Func<Exception, bool>? expected = Find(id).Expected;

        Assert.NotNull(expected);
        Assert.True(expected(new InvalidDataException("refused")));
        Assert.False(expected(new IOException("of the stream")));
        Assert.False(expected(new InvalidOperationException("a broken promise")));
    }

    // Each read returns one byte in the second reading, here and below.
    private static byte[] ShortestEvents() => Filled(NetSseTarget.MaxInputBytes, [0, 1], "data:a\n\n"u8);

    private static byte[] LongestLine() => Filled(NetSseTarget.MaxInputBytes, [0, 1, .. "data:"u8], "a"u8);

    // Each line costs an exception.
    private static byte[] LinesThatAreNoJson() => Filled(NetJsonRpcTarget.MaxInputBytes, [0, 1], "x\n"u8);

    private static byte[] ShortestMessages() => Filled(NetJsonRpcTarget.MaxInputBytes, [0, 1], "0\n"u8);

    // One message of nearly the longest length, each member of which becomes a node.
    private static byte[] ObjectOfManyMembers()
    {
        var message = new StringBuilder("""{"jsonrpc":"2.0","id":1""");
        for (int member = 0; message.Length < NetJsonRpcTarget.MaxMessageBytes - 16; member++)
            message.Append(",\"").Append(member).Append("\":0");
        return [0, 1, .. Encoding.ASCII.GetBytes(message.Append("}\n").ToString())];
    }

    private static byte[] MessageThatIsTooLong() => Filled(NetJsonRpcTarget.MaxInputBytes, [0, 1], "x"u8);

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
            unit.CopyTo(input.AsSpan(at));
        return input;
    }
}
