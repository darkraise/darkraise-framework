using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Evaluation;
using Darkraise.Inference.NGrams;
using Darkraise.Inference.Translation;
using Darkraise.Llm;
using Darkraise.Proofreading;
using Darkraise.Tests.Games.SpaceRanger.Quests;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Embeddings;
using Darkraise.Tests.Inference.Encoders;
using Darkraise.Tests.Inference.Models;
using Darkraise.Tests.Llm;
using Darkraise.Tests.Proofreading;
using Darkraise.Translation;

namespace Darkraise.Tests.Inference;

// Every C# sample of the README is a marked piece of this file, in the same order. They run on the tiny models of the corpus.
public sealed partial class InferenceDocumentationTests : IDisposable
{
    // The samples write to it in place of the console.
    private readonly StringWriter Console = new() { NewLine = "\n" };
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-readme-").FullName;

    public void Dispose()
    {
        Console.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Every_sample_of_the_README_is_code_of_this_file()
    {
        List<string> samples = RepositoryFiles.Blocks("src/Darkraise/Inference/README.md", "```csharp", "```");

        Assert.Equal(
            RepositoryFiles.Blocks(
                "tests/Darkraise.Core.Tests/Inference/InferenceDocumentationTests.cs",
                "// README:begin",
                "// README:end"
            ),
            samples
        );
        Assert.NotEmpty(samples);
    }

    [Fact]
    public async Task A_translator()
    {
        string folder = WriteTranslator();
        var text = "12 <br> 30";

        // README:begin
        using MarianTranslator translator = MarianTranslator.Load(folder, SpaceRangerText.Configure);
        TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
        Console.WriteLine(line.IsSuccessful ? line.TargetText : line.Error);
        // README:end

        Assert.Equal("12 <br> 30\n", Console.ToString());
    }

    [Fact]
    public async Task Many_texts_on_the_graphics_card()
    {
        string folder = WriteTranslator();
        string[] texts = ["Дети строят дом из песка.", "12"];

        // README:begin
        using MarianTranslator translator = await MarianTranslator.LoadAsync(folder, options =>
        {
            SpaceRangerText.Configure(options);
            options.Device = DevicePreference.PreferGpu;
        });
        Console.WriteLine(translator.Device.FallbackReason ?? $"Runs on {translator.Device.Name}.");

        IReadOnlyList<MarianTranslation> lines = await translator.TranslateManyAsync(texts);
        // README:end

        Assert.Equal(2, lines.Count);
        Assert.Equal("12", lines[1].Text);
        Assert.NotEqual("\n", Console.ToString());
    }

    [Fact]
    public async Task A_quest()
    {
        string folder = WriteTranslator(),
            source = Path.Combine(_folder, "quest.qm"),
            target = Path.Combine(_folder, "quest.qmm");
        File.WriteAllBytes(source, QuestFixtures.Load(QuestFixtures.QmNames[0]));
        using MarianTranslator translator = MarianTranslator.Load(folder, SpaceRangerText.Configure);

        // README:begin
        QuestTranslation quest = await new QuestTranslator(translator).TranslateAsync(File.ReadAllBytes(source));
        File.WriteAllBytes(target, quest.Data);
        foreach (QuestTextProblem problem in quest.Problems)
            Console.WriteLine($"{problem.Address}: {string.Join(" ", problem.Reasons)}");
        // README:end

        Assert.Equal(quest.Data, File.ReadAllBytes(target));
        Assert.Equal(quest.Problems.Count, Console.ToString().Count(character => character == '\n'));
    }

    [Fact]
    public async Task A_language_model()
    {
        string file = TinyModel.WriteGguf(_folder);

        // README:begin
        using LanguageModel model = LanguageModel.Load(file);
        GenerationResult answer = await model.AskAsync("Why is the sky blue?", new() { MaxTokens = 200 });
        Console.WriteLine(answer.Error ?? answer.Text);
        // README:end

        Assert.True(answer.IsSuccess, answer.Error);
        Assert.Equal(answer.Text + "\n", Console.ToString());
    }

    [Fact]
    public async Task A_language_model_behind_the_interface_of_the_providers()
    {
        using LanguageModel model = LanguageModel.Load(TinyModel.WriteGguf(_folder));
        var review = "Nice ship!";

        // README:begin
        IChatClient chat = model.AsChatClient();
        ChatResponse<Verdict> verdict = await chat.CompleteAsync($"Is this kind? {review}", ReviewJson.Default.Verdict);
        Console.WriteLine(verdict.IsSuccessful ? $"Kind: {verdict.Value.IsKind}" : verdict.Error.Message);
        // README:end

        Assert.True(verdict.IsSuccessful, verdict.Error?.Message);
        Assert.Equal($"Kind: {verdict.Value.IsKind}\n", Console.ToString());
    }

    // README:begin
    sealed record Verdict(bool IsKind);

    [JsonSerializable(typeof(Verdict))]
    sealed partial class ReviewJson : JsonSerializerContext;

    // README:end

    [Fact]
    public async Task A_translation_by_a_language_model()
    {
        using var chat = new ScriptedChatClient().Answer("Hello, ranger!");
        var text = "Привет, рейнджер!";

        // README:begin
        var translator = new ChatTranslator(
            chat,
            new ChatTranslatorOptions { Prompt = TranslationPrompts.HunYuan, ProtectedText = SpaceRangerText.ProtectedText }
        );
        TranslationResult line = await translator.TranslateAsync(new(Languages.Russian, Languages.English, text));
        // README:end

        Assert.Equal("Hello, ranger!", line.TargetText);
        Assert.StartsWith("Translate the following text into English.", Assert.Single(chat.Requests).Messages[^1].Text);
    }

    [Fact]
    public async Task An_answer_in_JSON()
    {
        using LanguageModel model = LanguageModel.Load(TinyModel.WriteGguf(_folder));
        var schema = (JsonObject)JsonNode.Parse("""{"type":"object","properties":{"a":{"type":"boolean"}},"required":["a"]}""")!;
        var question = "Is it?";

        // README:begin
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(schema);
        GenerationResult json = await model.AskAsync(question, new() { Constraint = constraint });
        // README:end

        Assert.Equal(GenerationEnd.Complete, json.End);
        Assert.NotNull(JsonNode.Parse(json.Text)!["a"]);
    }

    [Fact]
    public async Task A_tool_of_a_language_model()
    {
        using LanguageModel model = new ToolCallTests.Script(
            "«\n{\"name\": \"get_weather\", \"arguments\": {\"Name\": \"Hue\"}}\n»$",
            "Yes, it rains.$"
        ).Model(ToolCallTests.Tagged);
        Dictionary<string, string> forecasts = new() { ["Hue"] = "rain" };

        // README:begin
        ChatTool weather = ChatTool.Create(
            "get_weather",
            "The weather of a city today.",
            WeatherJson.Default.City,
            (city, cancellationToken) => Task.FromResult(forecasts.GetValueOrDefault(city.Name, "unknown"))
        );
        var session = new ChatSession(
            model.AsChatClient(),
            new ChatSessionOptions { Chat = new ChatOptions { Tools = [weather] } }
        );
        ChatResponse reply = await session.SendAsync("Do I need an umbrella in Huế?");
        Console.WriteLine(reply.IsSuccessful ? reply.Text : reply.Error.Message);
        // README:end

        Assert.Equal("Yes, it rains.\n", Console.ToString());
        var result = Assert.IsType<ToolResultPart>(Assert.Single(session.Messages[2].Parts));
        Assert.Equal([new TextPart("rain")], result.Output.Parts);
    }

    // README:begin
    sealed record City(string Name);

    [JsonSerializable(typeof(City))]
    sealed partial class WeatherJson : JsonSerializerContext;

    // README:end

    [Fact]
    public async Task The_text_that_is_closest_to_a_question()
    {
        string folder = EmbedderCorpus.Folder("xlm-roberta-mean");
        string[] texts = ["Дети строят дом из песка.", "12"];
        var question = texts[0];

        // README:begin
        using EmbeddingModel model = EmbeddingModel.Load(folder, options =>
        {
            options.QueryPrompt = "query: ";
            options.DocumentPrompt = "passage: ";
        });
        LlmResult<EmbeddingBatch> documents = await model.EmbedAsync(texts, new() { Input = EmbeddingInput.Document });
        LlmResult<EmbeddingBatch> asked = await model.EmbedAsync([question], new() { Input = EmbeddingInput.Query });
        if (documents.IsSuccessful && asked.IsSuccessful)
        {
            ReadOnlyMemory<float> query = asked.Value.Vectors[0];
            float Similarity(int i) => query.ToArray().Zip(documents.Value.Vectors[i].ToArray(), (a, b) => a * b).Sum();
            Console.WriteLine(texts[Enumerable.Range(0, texts.Length).MaxBy(Similarity)]);
        }
        // README:end

        Assert.Equal(texts[0] + "\n", Console.ToString());
    }

    [Fact]
    public async Task Labels_of_texts_and_words()
    {
        string topics = EncoderCorpus.Folder("bert-texts"),
            names = EncoderCorpus.Folder("bert-words");
        var text = "Дети строят дом из песка.";

        // README:begin
        using TextClassifier classifier = TextClassifier.Load(topics);
        Classification topic = (await classifier.ClassifyAsync([text]))[0];
        Console.WriteLine($"{topic.Label}: {topic.Probability:P0}");

        using TokenTagger tagger = TokenTagger.Load(names);
        IReadOnlyList<TaggedWord> words = (await tagger.TagAsync([text]))[0];
        foreach (LabelledSpan name in TaggingScores.FromTags(words))
            Console.WriteLine($"{name.Label}: {text.Substring(name.Start, name.Length)}");
        // README:end

        Assert.Contains(topic.Label, classifier.Labels);
        Assert.Equal(6, words.Count);
        Assert.StartsWith(topic.Label, Console.ToString());
    }

    [Fact]
    public async Task A_book_is_proofread()
    {
        string folder = EncoderCorpus.Folder("gector"),
            book = Path.Combine(_folder, "book.epub"),
            corrected = Path.Combine(_folder, "corrected.epub");
        File.WriteAllBytes(book, PlantedBook.Create().Build().ToArray());
        Dictionary<string, string> corrections = PlantedBook.Passages.ToDictionary(one => one.Wrong, one => one.Right);
        using IChatClient chat = CorrectingClients.Create("local", text => corrections[text]);

        // README:begin
        using GrammarTagger tagger = GrammarTagger.Load(folder);
        var proofreader = new EpubProofreader(new Proofreader([new GrammarCheck(tagger), new ChatCheck(chat)]));
        EpubProofreadingReport report = await proofreader.CheckAsync(book);
        foreach (EpubIssue found in report.Issues)
            Console.WriteLine($"{found.Document}: {found.Issue.Original} -> {found.Issue.Replacement}");

        EpubIssue[] accepted = [.. report.Issues.Where(found => found.Issue.Source == "chat")];
        OperationResult written = await EpubProofreader.ApplyAsync(book, corrected, accepted);
        // README:end

        Assert.NotEmpty(accepted);
        Assert.True(written.Success, written.Message);
        Assert.True(File.Exists(corrected));
    }

    [Fact]
    public void A_model_that_counts_characters()
    {
        string file = Path.Combine(_folder, "russian.klm");
        string[] sentences = [.. PlantedBook.Passages.Select(passage => passage.Right)];

        // README:begin
        var builder = new NgramModelBuilder(
            new NgramOptions
            {
                Unit = NgramUnit.Character,
                Order = 6,
                AllowFallbackDiscounts = true,
            }
        );
        foreach (string sentence in sentences)
            builder.Add(sentence);
        OperationResult<NgramModel> built = builder.Build();
        if (built.Success)
            built.Data!.Save(file);
        else
            Console.WriteLine(built.Message);
        // README:end

        built.Data?.Dispose();
        Assert.True(built.Success, built.Message);
        using NgramModel read = NgramModel.Load(file);
        Assert.Equal((6, NgramUnit.Character), (read.Order, read.Unit));
    }

    [Fact]
    public void Registration()
    {
        string folder = WriteTranslator(),
            file = TinyModel.WriteGguf(_folder),
            embedder = EmbedderCorpus.Folder("xlm-roberta-mean");
        using var container = new ServiceContainer();

        // README:begin
        container.AddMarianTranslator(folder, SpaceRangerText.Configure);
        container.AddLanguageModel(file, options => options.MaxSequences = 1, key: "local");
        container.AddEmbeddingModel(embedder);

        var translator = container.GetRequiredService<ITranslator>();
        var chat = container.GetRequiredKeyedService<IChatClient>("local");
        var vectors = container.GetRequiredService<IEmbeddingClient>();
        // README:end

        Assert.IsType<MarianTranslator>(translator);
        Assert.Equal("local", chat.Provider);
        Assert.IsType<EmbeddingModel>(vectors);
    }

    private string WriteTranslator()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_folder, "translator")).FullName;
        MarianCorpus.CopyWhole("markers", "int8", folder);
        return folder;
    }
}
