using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Running;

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
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        string path = Path.Combine(folder!, model);
        Assert.SkipUnless(Path.Exists(path), $"{model} was not downloaded");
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

    private static int[] Numbers(string tokens) => [.. tokens.Split(' ').Select(int.Parse)];
}
