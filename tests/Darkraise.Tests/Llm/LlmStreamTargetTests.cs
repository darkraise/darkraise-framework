using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Llm;

public sealed class LlmStreamTargetTests
{
    // What costs each provider the most, in memory or in time: many events, each of which begins a part or adds to one.
    private static readonly Dictionary<string, Func<byte[]>> Dearest = new()
    {
        ["anthropic, pieces of a text"] = () =>
            Filled(
                0,
                Event("""{"type":"message_start","message":{}}""")
                    + Event("""{"type":"content_block_start","index":0,"content_block":{"type":"text"}}"""),
                _ => Event("""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"a"}}""")
            ),
        ["openai, calls"] = () =>
            Filled(1, "", i =>
                Event($$$"""{"type":"response.output_item.added","output_index":{{{i}}},"item":{"type":"function_call"}}""")
            ),
        ["openai, pieces of a text"] = () =>
            Filled(1, "", _ => Event("""{"type":"response.output_text.delta","output_index":0,"content_index":0,"delta":"a"}""")),
        ["compatible, choices"] = () => Filled(2, "", i => Event($$"""{"choices":[{"index":{{i}}}]}""")),
        ["compatible, choices in one event"] = () => Filled(2, "data: {\"choices\":[{}", i => $$""",{"index":{{i}}}""", "]}\n\n"),
        ["compatible, reasoning"] = () =>
            Filled(2, "", _ => Event("""{"choices":[{"delta":{"reasoning_details":[{"type":"reasoning.text"}]}}]}""")),
        ["compatible, pieces of a text"] = () => Filled(2, "", _ => Event("""{"choices":[{"delta":{"content":"a"}}]}""")),
        ["gemini, steps"] = () => Filled(3, "", i => Event($$$"""{"event_type":"step.start","index":{{{i}}},"step":{}}""")),
        ["gemini, annotations"] = () =>
            Filled(
                3,
                Event(
                    """{"event_type":"step.start","index":0,"step":{"type":"model_output","content":[{"type":"text","text":""}]}}"""
                ),
                _ =>
                    Event(
                        """{"event_type":"step.delta","index":0,"delta":{"type":"text_annotation_delta","annotations":[0,0,0,0,0,0,0,0]}}"""
                    )
            ),
        ["ollama, lines without a word"] = () => Filled(4, "", _ => "{}\n"),
        ["ollama, pieces of a text"] = () => Filled(4, "", _ => """{"message":{"content":"a"}}""" + "\n"),
        ["whole, members"] = () => Filled(7, "{\"choices\":[],\"a\":{", i => $"\"{i}\":0,", "\"\":0}}"),
        ["error, details"] = () => Filled(11, "{\"error\":{\"details\":[{}", _ => """,{"reason":"a"}""", "]}}"),
    };

    public static TheoryData<string> Seeds =>
        [.. Directory.GetFiles(VerificationAssets.Path("fuzz/llm-stream/seeds")).Select(file => Path.GetFileName(file)).Order()];

    public static TheoryData<string> DearestInputs => [.. Dearest.Keys];

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("llm-stream");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Llm", "Darkraise.Net.Sse"], target.InstrumentPrefixes);
        Assert.Equal("llm-stream.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Llm", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/LlmStreamTarget.cs", target.SourcePaths);
        Assert.NotNull(target.Expected);
        Assert.False(target.Expected(new InvalidDataException("A client puts this into its response.")));
    }

    [Fact]
    public void The_seeds_are_those_of_the_target()
    {
        Dictionary<string, byte[]> seeds = LlmStreamTarget.Seeds();

        Assert.Equal(seeds.Keys.Order(StringComparer.Ordinal), Seeds.Select(row => row.Data).Order(StringComparer.Ordinal));
        Assert.All(seeds, seed =>
            Assert.Equal(seed.Value, File.ReadAllBytes(VerificationAssets.Path($"fuzz/llm-stream/seeds/{seed.Key}")))
        );
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes_whole_and_damaged(string name)
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path($"fuzz/llm-stream/seeds/{name}"));
        AssertPasses(seed, name);
        var random = new Random(2026);
        for (int i = 0; i < 40; i++)
        {
            byte[] damaged = [.. seed];
            int at = random.Next(1, seed.Length);
            damaged[at] = damaged[random.Next(1, seed.Length)];
            AssertPasses(damaged, $"{name}, change {i}, byte {at} set to {damaged[at]}");
        }
        AssertPasses(seed[..(seed.Length / 2)], $"{name}, its first half");
    }

    [Theory]
    [MemberData(nameof(DearestInputs))]
    public void The_dearest_input_passes_within_the_budgets(string name)
    {
        byte[] input = Dearest[name]();
        FuzzVerdict verdict = AssertPasses(input, name);

        // The target returns at once from an input that is longer than it takes, which would pass here too.
        Assert.True(verdict.HeapBytes > input.Length, $"The run took {verdict.HeapBytes} bytes for {input.Length} of input.");
    }

    private static FuzzVerdict AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("llm-stream")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}\n{verdict.StackTrace}");
        return verdict;
    }

    private static string Event(string data) => $"data: {data}\n\n";

    // The start, then one unit after the other as long as the end still fits into the longest input. The second reading takes 255
    // bytes at a time.
    private static byte[] Filled(byte selector, string start, Func<int, string> unit, string end = "")
    {
        var body = new StringBuilder(start);
        for (int i = 0; ; i++)
        {
            string next = unit(i);
            if (2 + body.Length + next.Length + end.Length > LlmStreamTarget.MaxInputBytes)
                break;
            body.Append(next);
        }
        return [selector, 255, .. Encoding.ASCII.GetBytes(body.Append(end).ToString())];
    }
}
