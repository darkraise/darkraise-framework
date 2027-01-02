using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Llm;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterEmbeddings(List<Check> checks)
    {
        checks.Add(new("Inference", "texts get the vectors of sentence-transformers", EmbedTexts));
        checks.Add(new("Inference", "the layers of language models make the same vectors as the reference", EmbedOnDecoders));
    }

    private static void EmbedOnDecoders(CheckContext context)
    {
        string folder = WriteModel(context, "pooled");
        foreach (
            (string file, int dimensions, float[] first) in new[]
            {
                ("qwen3-last.gguf", 32, new[] { 0.308321f, 0.040812f, 0.053844f }),
                ("gemma3-mean.gguf", 24, [-0.097596f, -0.346632f, 0.100161f]),
            }
        )
        {
            using EmbeddingModel model = EmbeddingModel.Load(Path.Combine(folder, file), options =>
                (options.Threads, options.QuantizeWeights) = (2, false)
            );
            LlmResult<EmbeddingBatch> result = model
                .EmbedAsync(["Библиотека закрыта по понедельникам."])
                .GetAwaiter()
                .GetResult();
            float[] vector = result.Value?.Vectors[0].ToArray() ?? [];
            context.Require(
                vector.Length == dimensions && vector.Zip(first).All(pair => MathF.Abs(pair.First - pair.Second) < 1e-4f),
                $"the vector of {file} begins with {string.Join(", ", vector.Take(3))}, and the error is {result.Error?.Message}"
            );
        }
    }

    private static void EmbedTexts(CheckContext context)
    {
        const string text = "Библиотека закрыта по понедельникам.";
        string folder = WriteModel(context, "bert-mean");
        using (
            EmbeddingModel model = EmbeddingModel.Load(folder, options => (options.Threads, options.QuantizeWeights) = (2, false))
        )
        {
            RequireVector(null, [-0.078896f, 0.227728f, 0.146278f]);
            RequireVector(new() { Dimensions = 12 }, [-0.100939f, 0.291355f, 0.187147f]);
            RequireVector(new() { Input = EmbeddingInput.Query }, [-0.111988f, -0.049175f, 0.11536f]);

            void RequireVector(EmbeddingOptions? options, float[] first)
            {
                LlmResult<EmbeddingBatch> result = model.EmbedAsync([text], options).GetAwaiter().GetResult();
                float[] vector = result.Value?.Vectors[0][..first.Length].ToArray() ?? [];
                context.Require(
                    vector.Zip(first).Count(pair => MathF.Abs(pair.First - pair.Second) < 1e-4f) == first.Length,
                    $"the vector begins with {string.Join(", ", vector)}, and the error is {result.Error?.Message}"
                );
            }
        }

        string? message = null;
        try
        {
            TextClassifier.Load(folder).Dispose();
        }
        catch (UnsupportedFormatException e)
        {
            message = e.Message;
        }

        context.Require(message?.Contains(nameof(EmbeddingModel)) == true, $"a model for vectors as one for labels: {message}");
    }
}
