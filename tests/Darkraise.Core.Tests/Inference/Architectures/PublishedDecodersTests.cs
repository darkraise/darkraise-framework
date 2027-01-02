using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Vulkan;
using Darkraise.Tests.Inference.Encoders;
using Darkraise.Tests.Inference.Vulkan;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>
/// Reads the language models that <c>tools/inference/models.py fetch decoders</c> downloads.
/// <c>DARKRAISE_INFERENCE_MODELS</c> names their folder.
/// </summary>
[Trait("Category", "ModelFiles")]
public sealed class PublishedDecodersTests
{
    // The continuations are what transformers 5.27.1 writes with the same weights, always the likeliest token, as far as its
    // logit is at least 0.9 above the next one. The numbers from one to eight are continued, or a sentence is translated.
    [Theory]
    [InlineData(
        "SmolLM2-135M-Instruct",
        "2705 28 827 28 1296 28 1876 28 2531 28 2976 28 4962 28 4475 28",
        "7462 28 3772 28 20654 28 11314 28 22063 28 24859 28"
    )]
    [InlineData(
        "SmolLM2-135M-Instruct-GGUF/SmolLM2-135M-Instruct-Q8_0.gguf",
        "2705 28 827 28 1296 28 1876 28 2531 28 2976 28 4962 28 4475 28",
        "7462 28 3772 28 20654 28 11314 28 22063 28 24859 28"
    )]
    [InlineData(
        "SmolLM2-135M-Instruct-GGUF/SmolLM2-135M-Instruct-Q4_K_M.gguf",
        "2705 28 827 28 1296 28 1876 28 2531 28 2976 28 4962 28 4475 28",
        "7462 28 3772 28 20654 28 11314 28 22063 28 24859 28"
    )]
    [InlineData(
        "SmolLM2-135M-Instruct-GGUF/SmolLM2-135M-Instruct-Q5_K_M.gguf",
        "2705 28 827 28 1296 28 1876 28 2531 28 2976 28 4962 28 4475 28",
        "7462 28 3772 28 20654 28 11314 28"
    )]
    [InlineData(
        "Qwen2.5-0.5B-Instruct-GGUF/qwen2.5-0.5b-instruct-q4_0.gguf",
        "3966 11 1378 11 2326 11 3040 11 4236 11 4743 11 8094 11 8063 11",
        "11627 11 5779 11 44214 11 29235 11 60659 11 62260 11 36655 11 58039 11 81397 11"
    )]
    [InlineData(
        "Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf",
        "3966 11 1378 11 2326 11 3040 11 4236 11 4743 11 8094 11 8063 11",
        "11627 11 5779 11 44214 11 29235 11 60659 11 62260 11 36655 11 58039 11 81397 11"
    )]
    [InlineData(
        "Hy-MT3-1.8B-GGUF/Hy-MT3-1.8B-Q8_0.gguf",
        "120000 120006 26403 252 1873 2602 1079 4717 1015 30995 38112 3801 22098 3615 65532 66689 4741 43985 19439 6055 43058 7563 4301 37683 13 120007",
        "7752 18905 316 4211 287 2442 252 64522 13 120020"
    )]
    public void A_model_continues_a_text_as_the_reference_does(string model, string text, string continuation)
    {
        string path = PathOf(model);
        using DecoderRunner runner = new(path, cacheType: TensorType.F16);
        int[] tokens = Numbers(text);
        List<int> written = [];

        float[] logits = runner.Run(new DecoderPiece(0, 0, tokens))[0].Logits;
        int columns = logits.Length / tokens.Length,
            wanted = Numbers(continuation).Length;
        while (true)
        {
            written.Add(Probabilities.IndexOfLargest(logits.AsSpan(logits.Length - columns)));
            if (written.Count == wanted)
                break;
            logits = runner.Run(new DecoderPiece(0, tokens.Length + written.Count - 1, [written[^1]]))[0].Logits;
        }

        Assert.Equal(continuation, string.Join(' ', written));
    }

    private static readonly string[] Prompts =
    [
        "The harbour of the small town lies between two hills, and every morning",
        "Water boils at 100 degrees Celsius because",
        "def fibonacci(n):\n    ",
        "Die Hauptstadt von Frankreich ist",
        "1, 2, 4, 8, 16,",
    ];

    // Neither rounds to 8 bits here, so only a tie may give another token.
    [Theory]
    [InlineData("Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf")]
    [InlineData("SmolLM2-135M-Instruct-GGUF/SmolLM2-135M-Instruct-Q4_K_M.gguf")]
    [InlineData("SmolLM2-135M-Instruct-GGUF/SmolLM2-135M-Instruct-Q5_K_M.gguf")]
    [InlineData("gemma-3-270m-it")]
    [InlineData("gemma-3-270m-it-GGUF/gemma-3-270m-it-Q8_0.gguf")]
    public void A_graphics_card_writes_what_the_processor_writes(string model)
    {
        string path = PathOf(model);
        using DecoderRunner card =
                new(path, cacheType: TensorType.F16, backend: new VulkanBackend(RealCard.Open(), usesIntegers: false)),
            processor = new(path, cacheType: TensorType.F16, expandsBlocks: true);

        foreach ((float[] expected, float[][] actual) in Follow(path, processor, card))
        {
            float gap = expected.Max() - expected[Probabilities.IndexOfLargest(actual[0])];
            Assert.InRange(gap, 0, 1e-3f * expected.Max(Math.Abs));
        }
    }

    // A rounding to 8 bits that falls the other way changes all that follows it, also between two sets of instructions of one
    // processor. The card may be no further away than those are from each other.
    [Theory]
    [InlineData("Qwen3-0.6B-GGUF/Qwen3-0.6B-Q8_0.gguf")]
    [InlineData("SmolLM2-135M-Instruct-GGUF/SmolLM2-135M-Instruct-Q4_K_M.gguf")]
    [InlineData("SmolLM2-135M-Instruct-GGUF/SmolLM2-135M-Instruct-Q5_K_M.gguf")]
    [InlineData("gemma-3-270m-it-GGUF/gemma-3-270m-it-Q8_0.gguf")]
    public void With_integers_a_graphics_card_is_as_near_as_another_processor(string model)
    {
        string path = PathOf(model);
        VulkanBackend backend = new(RealCard.Open());
        using DecoderRunner card = new(path, cacheType: TensorType.F16, backend: backend),
            processor = new(path, cacheType: TensorType.F16),
            other = new(path, cacheType: TensorType.F16, backend: new CpuBackend(3, kernels: CpuKernels.For(CpuTier.V128)));
        Assert.SkipUnless(backend.UsesIntegers, "The card multiplies no 8-bit numbers.");
        double ofCard = 0,
            ofOther = 0;

        foreach ((float[] expected, float[][] actual) in Follow(path, processor, card, other))
        {
            ofCard += EncoderCorpus.Distance(actual[0], expected, expected.Length);
            ofOther += EncoderCorpus.Distance(actual[1], expected, expected.Length);
        }

        Assert.InRange(ofCard, 0, 1.25 * ofOther);
    }

    private static string PathOf(string model)
    {
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        string path = Path.Combine(folder!, model);
        Assert.SkipUnless(Path.Exists(path), $"{model} was not downloaded");
        return path;
    }

    /// <summary>The logits after each of 64 tokens of every prompt. All read what the first one writes.</summary>
    private static IEnumerable<(float[] Expected, float[][] Actual)> Follow(
        string path,
        DecoderRunner first,
        params DecoderRunner[] others
    )
    {
        TextTokenizer tokenizer;
        using (StoredModel stored = DecoderCorpus.Open(path))
            tokenizer = TextTokenizer.Open(stored.Folder, InferenceLimits.Default, TestContext.Current.CancellationToken);
        foreach (string prompt in Prompts)
        {
            int[] read = [.. tokenizer.Encode(prompt)];
            for (int written = 0, start = 0; written < 64; written++)
            {
                DecoderPiece piece = new(0, start, read);
                float[] expected = Last(first);
                yield return (expected, [.. others.Select(Last)]);
                start += read.Length;
                read = [Probabilities.IndexOfLargest(expected)];

                float[] Last(DecoderRunner runner)
                {
                    float[] logits = runner.Run(piece)[0].Logits;
                    return logits[^(logits.Length / piece.Tokens.Length)..];
                }
            }
        }
    }

    private static int[] Numbers(string tokens) => [.. tokens.Split(' ').Select(int.Parse)];
}
