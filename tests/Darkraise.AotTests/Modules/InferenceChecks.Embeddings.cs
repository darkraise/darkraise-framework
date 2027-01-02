using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Llm;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterEmbeddings(List<Check> checks) =>
        checks.Add(new("Inference", "texts get the vectors of sentence-transformers", EmbedTexts));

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
