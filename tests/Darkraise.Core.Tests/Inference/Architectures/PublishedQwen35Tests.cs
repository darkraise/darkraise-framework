using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Vulkan;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Running;
using Darkraise.Tests.Inference.Vulkan;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>
/// Holds the published models of Qwen3.5, which <c>tools/inference/models.py fetch decoders</c> downloads, against transformers
/// 5.27.1. <c>DARKRAISE_INFERENCE_MODELS</c> names their folder.
/// </summary>
[Trait("Category", "ModelFiles")]
public sealed class PublishedQwen35Tests
{
    private const string Folder = "Qwen3.5-0.8B";
    private const string Separate = "Qwen3.5-0.8B-GGUF/Qwen3.5-0.8B-Q4_K_M.gguf";
    private const string Merged = "Qwen3.5-0.8B-merged-GGUF/Qwen3.5-0.8B-Q8_0.gguf";

    private static readonly (string Prompt, string Continuation)[] Reference =
    [
        (
            "My favourite condiment is",
            "264 2545 2612 314 1092 30 198 32 13 26173 198 33 13 29904 198 34 13 48023 11816 198 35 13 49488 198 36 13 50038 271 248068 271 248069 271 760 4087 369 2972 35 13 49488 159034 271 43 7064 22105 369 13177 6306 799 314 279 1379 5243 9464 12198 303 279 1814 13 1049 369 1429 303 4409 1396"
        ),
        (
            "The harbour of the small town lies between two hills, and every morning",
            "279 6797 35937 888 279 6092 13 198 760 6092 369 264 2526 6092 11 321 279 6092 369 264 2526 6092 13 198 760 6092 369 264 2526 6092 11 321 279 6092 369 264 2526 6092 13 198 760 6092 369 264 2526 6092 11 321 279 6092 369 264 2526 6092 13 198 760 6092 369 264 2526 6092 11 321"
        ),
        (
            "Water boils at 100 degrees Celsius because",
            "314 279 67943 4649 314 279 2919 33470 13 271 248068 271 248069 271 9175 11 421 369 4252 13 561 48161 1406 314 2919 369 220 16 15 15 11995 59275 318 17 16 17 11995 66401 8 506 5129 42900 7035 13 1061 13273 1521 2919 33470 513 14537 6992 4016 310 27462 4649 13 271 8160 369 264 29006 314 3069"
        ),
        (
            "def fibonacci(n):\n    ",
            "413 307 2564 220 16 25 198 260 460 307 198 257 460 73111 1393 12 16 8 478 73111 1393 12 17 8 271 1302 925 564 38044 7 16 15 578 198 1302 925 564 38044 7 16 15 15 578 198 1302 925 564 38044 7 16 15 15 15 578 198 1302 925 564 38044 7 16 15 15 15"
        ),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Always the likeliest token, with the same weights as F32.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_smallest_model_writes_what_the_reference_writes(bool isOnCard)
    {
        string path = PathOf(Folder);
        using DecoderRunner runner = new(path, backend: isOnCard ? new VulkanBackend(RealCard.Open()) : null);
        foreach ((string prompt, string continuation) in Reference)
        {
            int[] expected = [.. continuation.Split(' ').Select(int.Parse)],
                read = [.. Open(path, tokenizer => tokenizer.Encode(prompt))];
            int start = 0;
            Assert.Equal(64, expected.Length);
            foreach (int token in expected)
            {
                float[] logits = runner.Run(new DecoderPiece(0, start, read))[0].Logits;
                float[] last = logits[^(logits.Length / read.Length)..];
                // Only a tie may give another token.
                Assert.InRange(last.Max() - last[token], 0, 1e-3f * last.Max(Math.Abs));
                start += read.Length;
                read = [token];
            }
        }

        int[] tokens = [1, 306, 4658, 278, 6593, 310, 2834, 338];
        float[] rows = runner.Run(new DecoderPiece(0, 0, tokens))[0].Logits;
        Assert.Equal(
            [198, 74, 9230, 198, 1, 264, 1, 198],
            rows.Chunk(rows.Length / tokens.Length).Select(row => Probabilities.IndexOfLargest(row))
        );
    }

    [Theory]
    [InlineData(Folder)]
    [InlineData(Separate)]
    [InlineData(Merged)]
    public void A_text_has_the_tokens_of_the_reference(string model)
    {
        string path = PathOf(model);
        (string Text, int[] Tokens)[] expected =
        [
            ("Hello world", [9419, 1814]),
            ("I'LL don't 12345 ", [40, 6, 3950, 1459, 914, 220, 16, 17, 18, 19, 20, 220]),
            ("  a\n\n b\t", [220, 264, 271, 292, 197]),
            ("ภาษาไทย đường", [229936, 170038]),
            ("e\u0301", [933]),
            ("def f(x):\n    return x+1\r\n", [727, 281, 2007, 1590, 198, 262, 460, 830, 10, 16, 317]),
        ];

        Open(path, tokenizer =>
        {
            foreach ((string text, int[] tokens) in expected)
                Assert.Equal(tokens, tokenizer.Encode(text));
            Assert.Equal([248068, 198, 248069], Trusted(tokenizer, "<think>\n</think>"));
            Assert.DoesNotContain(248068, tokenizer.Encode("<think>\n</think>"));
            return 0;
        });
    }

    [Theory]
    [InlineData(Folder)]
    [InlineData(Separate)]
    [InlineData(Merged)]
    public async Task An_answer_stops_at_both_ends(string model)
    {
        const string asked = "<|im_start|>user\nSay yes.<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\nYes.";
        string path = PathOf(model);
        TextTokenizer? tokenizer = null;
        string[] ends = [];
        using GenerationRunner runner = GenerationRunner.Load(
            path,
            stored =>
            {
                ends = [.. stored.ReadGenerationSettings().EndTexts];
                return tokenizer = TextTokenizer.Open(stored.Folder, InferenceLimits.Default, Token);
            },
            new LanguageModelOptions { MaxSequences = 1, ContextLength = 64 },
            progress: null,
            Token
        );

        Assert.Equal([248046, 248044], ends.Distinct().Select(text => tokenizer!.SpecialTokens[text]));
        foreach (string text in new[] { asked, asked + "<|im_end|>\n" })
        {
            GenerationResult result = (
                await runner.AnswerAsync(
                    new GenerationPrompt(Trusted(tokenizer!, text)),
                    new() { Temperature = 0, MaxTokens = 9 }
                )
            ).Result;
            Assert.Equal(("", GenerationEnd.Complete, 0), (result.Text, result.End, result.AnswerTokens));
        }
    }

    [Theory]
    [InlineData(Folder)]
    [InlineData(Separate)]
    [InlineData(Merged)]
    public async Task Each_turn_of_a_chat_uses_the_turns_before_it(string model)
    {
        using LanguageModel loaded = LanguageModel.Load(PathOf(model));
        using IChatClient client = loaded.AsChatClient();
        ChatSession session = new(
            client,
            new()
            {
                Chat = new() { MaxOutputTokens = 60, Reasoning = ReasoningEffort.None },
            }
        );
        List<long> cached = [];

        foreach (
            string said in new[]
            {
                "I plan a journey to France this summer. What is its capital, and what can I see there?",
                "Which river flows through it?",
                "How long is that river?",
            }
        )
        {
            ChatResponse response = await session.SendAsync(said, Token);

            Assert.Null(response.Error);
            Assert.NotEqual("", response.Text);
            Assert.DoesNotContain("<|im_end|>", response.Text);
            cached.Add(response.Usage!.CacheReadTokens);
        }

        Assert.True(cached[0] < cached[1] && cached[1] < cached[2], $"{string.Join(", ", cached)} tokens were used again");
    }

    [Fact]
    public async Task The_card_and_the_processor_write_the_same()
    {
        string path = PathOf(Folder);
        string[] asked =
        [
            "Name three fruits.",
            "What is the capital of Norway? Answer with one sentence.",
            "Write one sentence about a small harbour.",
        ];
        string[][] answers = [await AnswerAsync(DevicePreference.Cpu), await AnswerAsync(DevicePreference.RequireGpu)];

        Assert.Equal(answers[0], answers[1]);

        async Task<string[]> AnswerAsync(DevicePreference device)
        {
            using LanguageModel model = LanguageModel.Load(path, options =>
                (options.Device, options.QuantizeWeights, options.ContextLength) = (device, false, 512)
            );
            using IChatClient client = model.AsChatClient();
            ChatOptions options = new()
            {
                Temperature = 0,
                MaxOutputTokens = 64,
                Reasoning = ReasoningEffort.None,
            };
            return
            [
                .. (await Task.WhenAll(asked.Select(text => client.CompleteAsync(text, options, Token)))).Select(r => r.Text),
            ];
        }
    }

    private static int[] Trusted(TextTokenizer tokenizer, string text) =>
        [.. tokenizer.Encode(text, [Range.All], cancellationToken: Token).Select(token => token.Token)];

    private static T Open<T>(string path, Func<TextTokenizer, T> use)
    {
        using StoredModel stored = DecoderCorpus.Open(path);
        return use(TextTokenizer.Open(stored.Folder, InferenceLimits.Default, Token));
    }

    private static string PathOf(string model)
    {
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        string path = Path.Combine(folder!, model);
        Assert.SkipUnless(Path.Exists(path), $"{model} was not downloaded");
        return path;
    }
}
