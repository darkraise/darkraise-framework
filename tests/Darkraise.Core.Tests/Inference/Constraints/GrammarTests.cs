using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Inference.Constraints;
using static Darkraise.Tests.Inference.Constraints.Vocabulary;

namespace Darkraise.Tests.Inference.Constraints;

public sealed class GrammarTests
{
    [Fact]
    public void RandomGrammars_AgreeWithAPlainMatcher()
    {
        string[] texts = [""];
        for (int length = 1; length <= 6; length++)
            texts = [.. texts, .. texts.Where(text => text.Length == length - 1).SelectMany(text => "abc".Select(c => text + c))];
        int allowed = 0;
        int refused = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            Random random = new(seed);
            PlainGrammar plain = new(random);
            Grammar grammar = plain.Build();
            OutputConstraint constraint = new(grammar);
            Assert.Equal(plain.Match("").IsAllowed, grammar.HasText);
            foreach (string text in texts)
            {
                (bool IsAllowed, bool IsComplete) expected = plain.Match(text);
                // Before its first byte a matcher cannot tell that nothing will be allowed.
                if (expected != Write(constraint, Encoding.UTF8.GetBytes(text)) && (text.Length > 0 || grammar.HasText))
                    Assert.Fail($"Grammar {seed} takes '{text}' otherwise.");
                _ = expected.IsAllowed ? allowed++ : refused++;
            }

            CheckTokens(seed, random, plain, constraint);
        }

        Assert.True(allowed > 20_000 && refused > 20_000, $"{allowed} texts are allowed and {refused} refused.");
    }

    private static void CheckTokens(int seed, Random random, PlainGrammar plain, OutputConstraint constraint)
    {
        string[] words =
        [
            .. Enumerable
                .Range(0, 100)
                .Select(_ =>
                    string.Concat(Enumerable.Range(0, random.Next(0, 6)).Select(_ => "abcd"[random.Next(random.Next(3, 5))]))
                ),
        ];
        TokenTrie tokens = Create([.. words.Select(Encoding.UTF8.GetBytes)]);
        for (int round = 0; round < 5; round++)
        {
            GrammarMatcher matcher = constraint.Match(tokens);
            string text = "";
            while (text.Length < 12)
            {
                (bool isAllowed, bool isComplete) = plain.Match(text);
                int[] expected =
                [
                    .. Enumerable
                        .Range(0, words.Length)
                        .Where(i => words[i].Length > 0 && plain.Match(text + words[i]).IsAllowed),
                    .. isComplete ? [words.Length] : Array.Empty<int>(),
                ];
                Assert.Equal(expected, Allowed(matcher, words.Length + 70));
                Assert.Equal(isComplete, matcher.IsComplete);
                Assert.Equal(isComplete, matcher.TryAccept(words.Length));
                int next = random.Next(words.Length);
                if (!expected.Contains(next))
                {
                    Assert.False(matcher.TryAccept(next), $"Grammar {seed} takes '{words[next]}' behind '{text}'.");
                    if (expected.Length == 0 || expected[0] == words.Length)
                        break;
                    next = expected[random.Next(expected.Length - (isComplete ? 1 : 0))];
                }

                Assert.True(matcher.TryAccept(next));
                text += words[next];
            }
        }
    }

    [Fact]
    public void ATokenOfAnyCut_CanEndInsideACharacter()
    {
        OutputConstraint constraint = OutputConstraint.Json;
        TokenTrie tokens = Create(
            [0xD0],
            [0xB9, (byte)'"'],
            [0xB9],
            [(byte)'"'],
            "[\""u8.ToArray(),
            "]"u8.ToArray(),
            null,
            [],
            "й\"]"u8.ToArray()
        );
        GrammarMatcher matcher = constraint.Match(tokens);

        Assert.Equal([4], Allowed(matcher, 20));
        Assert.True(matcher.TryAccept(4));
        Assert.Equal([0, 3, 4, 5, 8], Allowed(matcher, 20));
        Assert.True(matcher.TryAccept(0));
        Assert.Equal([1, 2], Allowed(matcher, 20));
        Assert.False(matcher.TryAccept(3));
        Assert.True(matcher.TryAccept(1));
        Assert.Equal([5], Allowed(matcher, 20));
        Assert.False(matcher.TryAccept(6));
        Assert.False(matcher.TryAccept(7));
        Assert.False(matcher.TryAccept(9));
        Assert.False(matcher.TryAccept(-1));
        Assert.False(matcher.TryAccept(1_000));
        Assert.True(matcher.TryAccept(5));
        Assert.True(matcher.IsComplete);
        Assert.Equal([9], Allowed(matcher, 20));
        // Where the model has fewer columns than tokens, those are all that can be left.
        Assert.Equal([], Allowed(matcher, 9));
    }

    [Fact]
    public void AVocabularyThatLacksWhatHasToCome_LeavesNothing()
    {
        GrammarMatcher matcher = OutputConstraint.Json.Match(Create("["u8.ToArray()));

        Assert.True(matcher.TryAccept(0));
        Assert.True(matcher.Apply(new float[2]));
        for (int level = 1; level < Grammar.MaxLevels; level++)
            Assert.True(matcher.TryAccept(0));
        Assert.False(matcher.Apply(new float[2]));
    }

    [Fact]
    public void MasksAndStates_AreKeptForTheNextAnswerAndDroppedWhenThereAreMany()
    {
        // The characters that are left are part of a state, so each of the 4,000 places of a text has one of its own.
        Grammar grammar = JsonSchemaGrammar.Create(
            new()
            {
                ["type"] = "string",
                ["minLength"] = 3_000,
                ["maxLength"] = 4_000,
            }
        );
        OutputConstraint constraint = new(grammar);
        GrammarStates states = new(grammar, Bytes);
        GrammarState state = states.After(states.Start, '"')!;
        ulong[] first = states.MaskOf(state).ToArray();
        ulong[]? kept = state.Mask;
        states.MaskOf(state);
        Assert.True(kept is not null && ReferenceEquals(kept, state.Mask));
        Assert.True(ReferenceEquals(state, states.After(states.Start, '"')));

        GrammarState next = state;
        for (int i = 0; i < GrammarStates.MaxMasks; i++)
        {
            next = states.After(next, 'a')!;
            states.MaskOf(next);
        }

        Assert.Null(state.Mask);
        Assert.NotNull(next.Mask);
        Assert.Equal(first, states.MaskOf(state).ToArray());

        string longest = "\"" + new string('a', 4_000);
        for (int round = 0; round < 3; round++)
        {
            string text = string.Concat(Enumerable.Repeat(round == 1 ? "й" : "b", 4_000));
            Assert.True(Fits(constraint, $"\"{text}\""));
            Assert.False(Fits(constraint, $"\"{text}c\""));
            Assert.False(Fits(constraint, $"\"{text[..2_999]}\""));
            Assert.Equal((true, false), Write(constraint, Encoding.UTF8.GetBytes(longest)));
        }
    }

    [Fact]
    public async Task OneConstraint_ServesAnswersOfSeveralThreads()
    {
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(
            new()
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "integer" },
            }
        );
        bool[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(i => Task.Run(() => Fits(constraint, $"[{string.Join(", ", Enumerable.Range(i, 500))}]")))
        );

        Assert.Equal(Enumerable.Repeat(true, 8), results);
    }
}
