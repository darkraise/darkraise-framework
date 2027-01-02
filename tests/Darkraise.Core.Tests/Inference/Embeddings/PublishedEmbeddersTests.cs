using Darkraise.Inference;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Vulkan;

namespace Darkraise.Tests.Inference.Embeddings;

/// <summary>
/// Uses the models that <c>tools/inference/models.py fetch embedders</c> downloads. <c>DARKRAISE_INFERENCE_MODELS</c> names their
/// folder.
/// </summary>
[Trait("Category", "ModelFiles")]
public sealed class PublishedEmbeddersTests
{
    // Two texts of each list are about the same thing, and the others are about something else.
    private static readonly (string Query, string Answer, string[] Others)[] Searches =
    [
        (
            "Во сколько открывается библиотека?",
            "Читальный зал работает с девяти утра до шести вечера.",
            [
                "Суп нужно варить на слабом огне около часа.",
                "Этот поезд идёт до побережья без пересадок.",
                "Кошка спит на подоконнике рядом с цветами.",
                "Весной мы посадили в саду три яблони.",
                "Врач посоветовал ему больше ходить пешком.",
                "Новый мост построили за два года.",
                "Зимой озеро покрывается толстым льдом.",
                "Она учится играть на скрипке уже пятый год.",
                "Велосипед стоит в гараже за старым шкафом.",
            ]
        ),
        (
            "Mấy giờ thư viện mở cửa?",
            "Phòng đọc sách phục vụ từ chín giờ sáng đến sáu giờ chiều.",
            [
                "Nấu canh trên lửa nhỏ khoảng một tiếng.",
                "Chuyến tàu này đi thẳng ra bờ biển.",
                "Con mèo ngủ trên bậu cửa sổ cạnh chậu hoa.",
                "Mùa xuân chúng tôi trồng ba cây táo trong vườn.",
                "Bác sĩ khuyên anh ấy đi bộ nhiều hơn.",
                "Cây cầu mới được xây trong hai năm.",
                "Mùa đông mặt hồ phủ một lớp băng dày.",
                "Cô ấy học chơi vĩ cầm đã năm năm.",
                "Chiếc xe đạp ở trong nhà kho sau cái tủ cũ.",
            ]
        ),
        (
            "When does the library open?",
            "The reading room is open from nine in the morning until six in the evening.",
            [
                "Simmer the soup over a low flame for about an hour.",
                "This train goes to the coast without a change.",
                "The cat sleeps on the windowsill next to the flowers.",
                "In spring we planted three apple trees in the garden.",
                "The doctor told him to walk more.",
                "The new bridge was built in two years.",
                "In winter the lake is covered with thick ice.",
                "She has been learning the violin for five years.",
                "The bicycle stands in the garage behind the old wardrobe.",
            ]
        ),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task E5_ranks_the_answer_of_a_question_first(bool isOnCard)
    {
        using EmbeddingModel model = Load("multilingual-e5-small", isOnCard, quantizes: null, options =>
            (options.QueryPrompt, options.DocumentPrompt) = ("query: ", "passage: ")
        );
        Assert.Equal((384, 512), (model.Dimensions, model.MostTokens));
        string[] questions = [.. Searches.Select(search => search.Query)];
        float[][] queries = await EmbedAsync(model, questions, EmbeddingInput.Query);
        for (int i = 0; i < Searches.Length; i++)
        {
            (_, string answer, string[] others) = Searches[i];
            float[][] documents = await EmbedAsync(model, [.. others[..4], answer, .. others[4..]], EmbeddingInput.Document);

            float[] similarities = Array.ConvertAll(documents, document => Similarity(queries[i], document));

            Assert.Equal(10, similarities.Length);
            Assert.Equal(4, Array.IndexOf(similarities, similarities.Max()));
        }
    }

    [Theory]
    [InlineData(false, false, 0.005f)]
    [InlineData(false, true, 0.02f)]
    [InlineData(true, false, 0.005f)]
    public async Task Bge_m3_gives_the_similarities_of_its_card(bool isOnCard, bool quantizes, float tolerance)
    {
        using EmbeddingModel model = Load("bge-m3", isOnCard, quantizes);
        Assert.Equal((1024, 8192), (model.Dimensions, model.MostTokens));

        float[][] queries = await EmbedAsync(model, ["What is BGE M3?", "Defination of BM25"]),
            documents =
                await EmbedAsync(
                    model,
                    [
                        "BGE M3 is an embedding model supporting dense retrieval, lexical matching and multi-vector interaction.",
                        "BM25 is a bag-of-words retrieval function that ranks a set of documents based on the query terms appearing in each document",
                    ]
                );

        float[] found = [.. queries.SelectMany(query => documents.Select(document => Similarity(query, document)))];
        float[] published = [0.6265f, 0.3477f, 0.3499f, 0.678f];
        Assert.All(found.Zip(published), pair => Assert.Equal(pair.Second, pair.First, tolerance));
    }

    private static EmbeddingModel Load(
        string name,
        bool isOnCard,
        bool? quantizes,
        Action<EmbeddingModelOptions>? configure = null
    )
    {
        string folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS") ?? "";
        Assert.SkipUnless(folder.Length > 0, "DARKRAISE_INFERENCE_MODELS names no folder of models");
        Assert.SkipUnless(Directory.Exists(Path.Combine(folder, name)), $"{name} was not downloaded");
        ModelLoadOptions device = isOnCard ? RealCard.Options() : new();
        return EmbeddingModel.Load(Path.Combine(folder, name), options =>
        {
            (options.Device, options.GpuName, options.QuantizeWeights) = (device.Device, device.GpuName, quantizes);
            configure?.Invoke(options);
        });
    }

    private static async Task<float[][]> EmbedAsync(EmbeddingModel model, string[] texts, EmbeddingInput? input = null)
    {
        LlmResult<EmbeddingBatch> result = await model.EmbedAsync(texts, new() { Input = input }, Token);
        Assert.Null(result.Error);
        return [.. result.Value!.Vectors.Select(vector => vector.ToArray())];
    }

    private static float Similarity(float[] a, float[] b) => a.Zip(b).Sum(pair => pair.First * pair.Second);
}
