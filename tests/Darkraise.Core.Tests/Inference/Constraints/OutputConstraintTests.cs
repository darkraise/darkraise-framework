using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference.Constraints;
using Darkraise.Llm.Schemas;
using Darkraise.Tests.Llm.Schemas;
using static Darkraise.Tests.Inference.Constraints.Vocabulary;

namespace Darkraise.Tests.Inference.Constraints;

public sealed class OutputConstraintTests
{
    // More columns than tokens, as published models have.
    private const int Columns = 448;

    // Each byte, and what the tokens of a language model write of JSON and of text, cut anywhere.
    private static readonly string[] Words =
    [
        .. "{\" \"} \": \", \":\" \",\" ,\n {\n } }} ]} ]] [[ [{ }, [] {} \n\n \n\t \"\" true false null tru al se nu ll".Split(
            ' '
        ),
        .. "name age kind tags left right value Spelling Grammar the -1 20 2026 12-31 T10 :30 Z 0. .5 e+ \\n \\u \\u0 \\\" \\uD8".Split(
            ' '
        ),
        .. new[] { "  ", "    ", " \"", " [", " {", ", ", ": ", ",\n  \"", "й", "слово", "é", "中文", "😀", "<|", "\"}</s>" },
    ];

    private static readonly byte[][] Pieces =
    [
        .. Enumerable.Range(0, 256).Select(value => new[] { (byte)value }),
        .. Words.Select(Encoding.UTF8.GetBytes),
        [0xD0],
        [0x9F, (byte)'"'],
        [0xF0, 0x9F],
    ];

    private static readonly TokenTrie Tokens = Create(Pieces);

    public static TheoryData<string, string> Schemas =>
        new()
        {
            { "anything", "" },
            { "typed answer", JsonSchemas.For(SchemaJson.Default.Everything).ToJsonString() },
            { "typed list", JsonSchemas.For(SchemaJson.Default.Change).ToJsonString() },
            {
                "numbers and texts",
                """{"type":"object","properties":{"n":{"type":"integer","minimum":-5,"maximum":1200},"x":{"type":["number","null"]},"t":{"minLength":1,"maxLength":3},"l":{"items":{"type":"integer"},"minItems":1,"maxItems":4}},"required":["n","t"]}"""
            },
            {
                "forms",
                """{"type":"array","minItems":4,"maxItems":4,"items":{"anyOf":[{"format":"date"},{"format":"time"},{"format":"date-time"},{"format":"uuid"}]}}"""
            },
            {
                "a tree",
                """{"$ref":"#/$defs/node","$defs":{"node":{"type":"object","properties":{"value":{"enum":["a",1,[null]]},"left":{"anyOf":[{"$ref":"#/$defs/node"},{"type":"null"}]},"right":{"type":["null","boolean"]}},"required":["value","left"]}}}"""
            },
            {
                "other members",
                """{"type":"object","properties":{"name":{"const":"x"},"né":{"const":1}},"additionalProperties":{"type":"boolean"}}"""
            },
        };

    [Theory]
    [MemberData(nameof(Schemas))]
    public void EveryAnswerOfARandomModel_ParsesAndFitsTheSchema(string name, string schema)
    {
        OutputConstraint constraint =
            schema.Length == 0 ? OutputConstraint.Json : OutputConstraint.FromJsonSchema((JsonObject)JsonNode.Parse(schema)!);
        JsonElement rules = JsonElement.Parse(schema.Length == 0 ? """{"type":["object","array"]}""" : schema);
        HashSet<string> answers = [];
        int finished = 0;
        for (int seed = 0; seed < 150; seed++)
        {
            if (Answer(new Random(seed), constraint) is not { } answer)
                continue;
            finished++;
            answers.Add(answer);
            JsonElement value = JsonElement.Parse(answer);
            if (!SchemaCheck.Fits(value, rules, rules))
                Assert.Fail($"With the seed {seed} the answer to '{name}' is {answer}");
            if (name.StartsWith("typed", StringComparison.Ordinal))
                Assert.Null(JsonSchemas.FindMismatch(value, (JsonObject)JsonNode.Parse(schema)!));
        }

        Assert.True(finished > 120 && answers.Count > 100, $"{finished} answers are complete, {answers.Count} different ones.");
    }

    /// <summary>
    /// The answer of a model that draws each token by random logits of the one before it, or null when it has no end. A token is
    /// drawn freely first, and only another time under the mask.
    /// </summary>
    private static string? Answer(Random random, OutputConstraint constraint)
    {
        float[]?[] model = new float[Pieces.Length + 1][];
        GrammarMatcher matcher = constraint.Match(Tokens);
        List<byte> answer = [];
        int last = 0;
        for (int step = 0; step < 4_000; step++)
        {
            float[] logits = [.. model[last] ??= [.. Enumerable.Range(0, Columns).Select(_ => random.NextSingle() * 6)]];
            last = Draw(random, logits);
            if (!matcher.TryAccept(last))
            {
                Assert.True(matcher.Apply(logits));
                last = Draw(random, logits);
                Assert.True(matcher.TryAccept(last));
            }

            if (last == Pieces.Length)
                return Encoding.UTF8.GetString([.. answer]);
            answer.AddRange(Pieces[last]);
        }

        return null;
    }

    private static int Draw(Random random, float[] logits)
    {
        double[] weights = [.. logits.Select(logit => Math.Exp(logit))];
        double left = random.NextDouble() * weights.Sum();
        int token = 0;
        for (int i = 0; i < weights.Length && left >= 0; i++)
        {
            if (weights[i] == 0)
                continue;
            token = i;
            left -= weights[i];
        }

        return token;
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void TheMaskOfALargeVocabulary_TakesAFewMilliseconds()
    {
        TokenTrie tokens = Create(LargeVocabulary(150_000));
        JsonObject schema = JsonSchemas.For(SchemaJson.Default.Change);
        foreach (string beginning in new[] { "", "{\"Before\":{\"", "{\"Before\":{\"Wrong\":\"" })
        {
            TimeSpan best = TimeSpan.MaxValue;
            for (int round = 0; round < 10; round++)
            {
                // A new constraint remembers nothing.
                GrammarMatcher matcher = OutputConstraint.FromJsonSchema(schema).Match(tokens);
                foreach (char sign in beginning)
                    Assert.True(matcher.TryAccept(sign));
                float[] logits = new float[151_000];
                long start = Stopwatch.GetTimestamp();
                Assert.True(matcher.Apply(logits));
                best = TimeSpan.FromTicks(Math.Min(best.Ticks, Stopwatch.GetElapsedTime(start).Ticks));
            }

            Assert.True(best < TimeSpan.FromMilliseconds(5), $"The mask behind '{beginning}' takes {best.TotalMilliseconds} ms.");
        }
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void TheMaskOfManyAlternatives_TakesNotMuchLonger()
    {
        TokenTrie tokens = Create(LargeVocabulary(150_000));
        string lengths = string.Join(',', Enumerable.Range(1, 80).Select(length => $$"""{"maxLength":{{length}}}"""));
        string schema = $$"""{"anyOf":[{{lengths}}]}""";
        TimeSpan best = TimeSpan.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            GrammarMatcher matcher = OutputConstraint.FromJsonSchema((JsonObject)JsonNode.Parse(schema)!).Match(tokens);
            Assert.True(matcher.TryAccept('"'));
            float[] logits = new float[151_000];
            long start = Stopwatch.GetTimestamp();
            Assert.True(matcher.Apply(logits));
            best = TimeSpan.FromTicks(Math.Min(best.Ticks, Stopwatch.GetElapsedTime(start).Ticks));
        }

        Assert.True(best < TimeSpan.FromMilliseconds(50), $"The mask takes {best.TotalMilliseconds} ms.");
    }

    [Fact]
    public void ACancelledMask_LeavesTheAnswerAsItIs()
    {
        GrammarMatcher matcher = OutputConstraint.Json.Match(Create(Pieces));
        float[] logits = new float[Columns];

        Assert.Throws<OperationCanceledException>(() => matcher.Apply(logits, new CancellationToken(canceled: true)));

        Assert.All(logits, logit => Assert.Equal(0, logit));
        Assert.Contains('{', Allowed(matcher, Columns));
    }

    [Fact]
    public void AnswersAtTheSameTime_AllowTheSame()
    {
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(JsonSchemas.For(SchemaJson.Default.Everything));
        string?[] expected = [.. Enumerable.Range(0, 40).Select(seed => Answer(new Random(seed), constraint))];
        OutputConstraint shared = OutputConstraint.FromJsonSchema(JsonSchemas.For(SchemaJson.Default.Everything));
        string?[] answers = new string?[expected.Length];

        Parallel.For(0, answers.Length, seed => answers[seed] = Answer(new Random(seed), shared));

        Assert.Equal(expected, answers);
    }

    /// <summary>Each byte, and words of Latin, Cyrillic and Chinese letters that share beginnings, as tokens do.</summary>
    private static byte[][] LargeVocabulary(int count)
    {
        Random random = new(20);
        HashSet<string> words = [" "];
        List<string> known = [" "];
        while (words.Count < count - 256)
        {
            string word =
                known[random.Next(known.Count)]
                + (char)(
                    random.Next(8) switch
                    {
                        0 => random.Next(0x4E00, 0x9FA5),
                        < 3 => random.Next('а', 'я'),
                        _ => random.Next('a', 'z' + 1),
                    }
                );
            if (word.Length <= 16 && words.Add(word))
                known.Add(word);
        }

        return [.. Enumerable.Range(0, 256).Select(value => new[] { (byte)value }), .. known.Select(Encoding.UTF8.GetBytes)];
    }
}
