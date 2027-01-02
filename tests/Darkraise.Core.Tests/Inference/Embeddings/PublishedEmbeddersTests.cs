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

        RequireSimilarities([0.6265f, 0.3477f, 0.3499f, 0.678f], queries, documents, tolerance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Qwen3_gives_the_similarities_of_its_card(bool isOnCard)
    {
        // A .gguf file has no prompts. The line break ends the prompt of the card, without a space behind the colon.
        using EmbeddingModel model = Load(
            "Qwen3-Embedding-0.6B-GGUF/Qwen3-Embedding-0.6B-Q8_0.gguf",
            isOnCard,
            quantizes: null,
            options =>
                (options.QueryPrompt, options.DocumentPrompt) = (
                    "Instruct: Given a web search query, retrieve relevant passages that answer the query\nQuery:",
                    ""
                )
        );
        Assert.Equal((1024, 8192), (model.Dimensions, model.MostTokens));

        float[][] queries = await EmbedAsync(model, ["What is the capital of China?", "Explain gravity"], EmbeddingInput.Query),
            documents =
                await EmbedAsync(
                    model,
                    [
                        "The capital of China is Beijing.",
                        "Gravity is a force that attracts two bodies towards each other. It gives weight to physical objects and is responsible for the movement of planets around the sun.",
                    ],
                    EmbeddingInput.Document
                );

        RequireSimilarities([0.7646f, 0.1414f, 0.1355f, 0.6000f], queries, documents, 0.02f);
    }

    [Theory]
    [InlineData("embeddinggemma-300m", false, false, 0.01f)]
    [InlineData("embeddinggemma-300m", true, false, 0.01f)]
    [InlineData("embeddinggemma-300m", false, true, 0.02f)]
    [InlineData("embeddinggemma-300M-GGUF/embeddinggemma-300M-Q8_0.gguf", false, true, 0.02f)]
    [InlineData("embeddinggemma-300M-GGUF/embeddinggemma-300M-Q8_0.gguf", true, true, 0.02f)]
    public async Task EmbeddingGemma_gives_the_similarities_of_its_card(
        string name,
        bool isOnCard,
        bool quantizes,
        float tolerance
    )
    {
        // The prompts of the folder, which a .gguf file does not have.
        using EmbeddingModel model = Load(name, isOnCard, quantizes, options =>
        {
            if (name.EndsWith(".gguf", StringComparison.Ordinal))
                (options.QueryPrompt, options.DocumentPrompt) = ("task: search result | query: ", "title: none | text: ");
        });
        Assert.Equal((768, 2048), (model.Dimensions, model.MostTokens));

        float[][] queries = await EmbedAsync(model, ["Which planet is known as the Red Planet?"], EmbeddingInput.Query),
            documents =
                await EmbedAsync(
                    model,
                    [
                        "Venus is often called Earth's twin because of its similar size and proximity.",
                        "Mars, known for its reddish appearance, is often referred to as the Red Planet.",
                        "Jupiter, the largest planet in our solar system, has a prominent red spot.",
                        "Saturn, famous for its rings, is sometimes mistaken for the Red Planet.",
                    ],
                    EmbeddingInput.Document
                );

        RequireSimilarities([0.3011f, 0.6359f, 0.4930f, 0.4889f], queries, documents, tolerance);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Harrier_ranks_the_answers_of_its_card_first(bool isOnCard, bool quantizes)
    {
        using EmbeddingModel model = Load("harrier-oss-v1-270m", isOnCard, quantizes);
        Assert.Equal((640, 8192), (model.Dimensions, model.MostTokens));
        const int lineBreak = 107;
        Assert.Contains(lineBreak, model.Tokenizer.Encode("the query\nQuery: "));

        float[][] queries =
                await EmbedAsync(model, ["how much protein should a female eat", "summit define"], EmbeddingInput.Query),
            documents =
                await EmbedAsync(
                    model,
                    [
                        "As a general guideline, the CDC's average requirement of protein for women ages 19 to 70 is 46 grams per day. But, as you can see from this chart, you'll need to increase that if you're expecting or training for a marathon. Check out the chart below to see how much protein you should be eating each day.",
                        "Definition of summit for English Language Learners. : 1  the highest point of a mountain : the top of a mountain. : 2  the highest level. : 3  a meeting or series of meetings between the leaders of two or more governments.",
                    ]
                );

        for (int i = 0; i < queries.Length; i++)
            Assert.True(Similarity(queries[i], documents[i]) > Similarity(queries[i], documents[1 - i]));
    }

    [Theory]
    [InlineData("embeddinggemma-300m")]
    [InlineData("harrier-oss-v1-270m")]
    public async Task Weights_of_8_bits_stay_close(string name)
    {
        string[] texts = [.. Searches.SelectMany(search => search.Others.Append(search.Answer).Append(search.Query))];
        float[][] exact,
            rounded;
        using (EmbeddingModel model = Load(name, isOnCard: false, quantizes: false))
            exact = await EmbedAsync(model, texts);
        using (EmbeddingModel model = Load(name, isOnCard: false, quantizes: true))
            rounded = await EmbedAsync(model, texts);

        float least = exact.Zip(rounded, Similarity).Min();
        Assert.True(least > 0.99f, $"{least}");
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
        Assert.SkipUnless(Path.Exists(Path.Combine(folder, name)), $"{name} was not downloaded");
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

    private static void RequireSimilarities(float[] published, float[][] queries, float[][] documents, float tolerance)
    {
        float[] found = [.. queries.SelectMany(query => documents.Select(document => Similarity(query, document)))];
        Assert.Equal(published.Length, found.Length);
        Assert.All(found.Zip(published), pair => Assert.Equal(pair.Second, pair.First, tolerance));
    }

    private static float Similarity(float[] a, float[] b) => a.Zip(b).Sum(pair => pair.First * pair.Second);
}
