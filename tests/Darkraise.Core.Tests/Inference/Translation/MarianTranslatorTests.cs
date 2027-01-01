using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.DependencyInjection;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Running;
using Darkraise.Inference.Translation;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Translation;

namespace Darkraise.Tests.Inference.Translation;

public sealed class MarianTranslatorTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-translator-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("")]
    [InlineData("int8")]
    public async Task A_folder_translates(string form)
    {
        MarianCorpus.CopyWhole("markers", form, _folder);
        using MarianTranslator translator = MarianTranslator.Load(_folder, SpaceRangerText.Configure);
        string[] texts = ["Утром <Player> пьёт <br>чай на кухне.", "12", "Дети строят дом из песка."];

        IReadOnlyList<MarianTranslation> many = await translator.TranslateManyAsync(texts, cancellationToken: Token);
        TranslationResult one = await translator.TranslateAsync(new(Languages.Russian, Languages.English, texts[0]), Token);

        Assert.True(translator.Info.KnowsMarkers);
        Assert.Equal("marian", translator.Info.Architecture);
        Assert.Equal("CPU", translator.Device.Backend);
        Assert.Equal("ru", translator.LanguageCodeMapper.GetLanguageCode(Languages.Russian));
        Assert.Equal((many[0].Text, many[0].Error), (one.TargetText, one.Error));
        Assert.Equal((Languages.English, texts[0]), (one.TargetLanguage, one.SourceText));
        Assert.Equal("12", many[1].Text);
        Assert.InRange(many[2].Score, -20, -1e-6);
        Assert.All(many.Where(result => result.Text is not null), result => Assert.Null(result.Error));
    }

    [Fact]
    public async Task Without_a_graphics_card_the_processor_translates_and_the_reason_is_given()
    {
        MarianCorpus.CopyWhole("markers", "int8", _folder);
        VulkanLoader none = new(_ => 0);
        using MarianTranslator translator = MarianTranslator.Load(_folder, Prefer);
        string text = "Дети строят дом из песка.";

        MarianTranslation translation = (await translator.TranslateManyAsync([text], cancellationToken: Token))[0];

        Assert.Null(translation.Error);
        Assert.Equal("CPU", translator.Device.Backend);
        Assert.Equal(VulkanBackend.Open(none, null).Message, translator.Device.FallbackReason);
        ComputeDeviceException e = Assert.Throws<ComputeDeviceException>(() =>
            MarianTranslator.Load(_folder, o => (o.Device, o.Vulkan) = (DevicePreference.RequireGpu, none))
        );
        Assert.Equal(translator.Device.FallbackReason, e.Message);

        void Prefer(MarianTranslatorOptions options) => (options.Device, options.Vulkan) = (DevicePreference.PreferGpu, none);
    }

    [Fact]
    public async Task Another_pair_of_languages_is_an_error_of_the_result()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        using (MarianTranslator translator = MarianTranslator.Load(_folder))
        {
            TranslationResult other = await translator.TranslateAsync(new(Languages.English, Languages.Russian, "A day"), Token);
            Assert.False(other.IsSuccessful);
            Assert.Null(other.TargetText);
            Assert.Contains("from 'ru' to 'en', not from English to Russian", other.Error);
            Assert.False(translator.Info.KnowsMarkers);
        }

        File.Delete(Path.Combine(_folder, "tokenizer_config.json"));
        using MarianTranslator silent = MarianTranslator.Load(_folder);
        TranslationResult unknown = await silent.TranslateAsync(new(Languages.Russian, Languages.English, "День"), Token);
        Assert.Contains("tokenizer_config.json", unknown.Error);

        File.WriteAllText(Path.Combine(_folder, "tokenizer_config.json"), "{\"source_lang\": ");
        MalformedFileException e = Assert.Throws<MalformedFileException>(() => MarianTranslator.Load(_folder));
        Assert.StartsWith("tokenizer_config.json: ", e.Message);
    }

    [Fact]
    public async Task What_cannot_be_is_refused()
    {
        MarianCorpus.CopyWhole("markers", "int8", _folder);

        Assert.Throws<ArgumentException>(() => MarianTranslator.Load(_folder, o => o.Category = "poem"));
        Assert.Throws<ArgumentOutOfRangeException>(() => MarianTranslator.Load(_folder, o => o.Beams = 0));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            MarianTranslator.LoadAsync(Path.Combine(_folder, "missing"), cancellationToken: Token)
        );
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MarianTranslator.LoadAsync(_folder, cancellationToken: new CancellationToken(canceled: true))
        );
        using MarianTranslator translator = await MarianTranslator.LoadAsync(_folder, cancellationToken: Token);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            translator.TranslateManyAsync(["День", null!], cancellationToken: Token)
        );
    }

    [Fact]
    public async Task After_disposal_nothing_is_translated()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        MarianTranslator translator = MarianTranslator.Load(_folder, o => o.UseWholeVocabulary = true);
        Task<IReadOnlyList<MarianTranslation>> running = translator.TranslateManyAsync(
            [.. Enumerable.Range(0, 500).Select(i => $"Дети строят дом {i}.")],
            cancellationToken: Token
        );

        translator.Dispose();
        translator.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => running);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            translator.TranslateAsync(new(Languages.Russian, Languages.English, "12"), Token)
        );
    }

    [Fact]
    public async Task AddMarianTranslator_loads_one_model_when_it_is_asked_for()
    {
        MarianTranslator translator;
        using (ServiceContainer container = new())
        {
            int loads = 0;
            container.AddMarianTranslator(_folder, _ => loads++);
            Assert.Equal(0, loads);
            MarianCorpus.CopyWhole("base", "int8", _folder);

            translator = container.GetRequiredService<MarianTranslator>();

            Assert.Same(translator, container.GetRequiredService<ITranslator>());
            Assert.Equal(1, loads);
            Assert.Equal("12", (await translator.TranslateManyAsync(["12"], cancellationToken: Token))[0].Text);
        }

        await Assert.ThrowsAsync<ObjectDisposedException>(() => translator.TranslateManyAsync(["12"], cancellationToken: Token));
    }

    [Fact]
    [Trait("Category", "ModelFiles")]
    public async Task The_trained_model_keeps_every_token()
    {
        using MarianTranslator translator = MarianTranslator.Load(PublishedModel("srhd-translation"), SpaceRangerText.Configure);
        string[] tokens = ["<Player>", "<clr>", "<clrEnd>", "<br>", "[p1]", "<0>", "[d1:[p2]*2]"];
        string[] sentences = ReadSentences();
        string[] texts = [.. sentences.Take(60).Select(AddTokens)];

        IReadOnlyList<MarianTranslation> results = await translator.TranslateManyAsync(texts, cancellationToken: Token);

        Assert.True(translator.Info.KnowsMarkers);
        Assert.InRange(results.Count(result => result.Text is not null), 59, 60);
        foreach ((string text, MarianTranslation result) in texts.Zip(results).Where(pair => pair.Second.Text is not null))
        {
            Assert.Empty(
                TranslationChecks
                    .Find(new(Languages.Russian, Languages.English, text), result.Text!, SpaceRangerText.ProtectedText)
                    .Where(problem => problem.StartsWith("The tags", StringComparison.Ordinal))
            );
        }

        string AddTokens(string sentence, int number)
        {
            List<string> words = [.. sentence.Split(' ')];
            for (int i = 0; i < 1 + number % 4; i++)
                words.Insert((number + 3 * i) % (words.Count + 1), tokens[(number + i) % tokens.Length]);
            return string.Join(' ', words);
        }
    }

    // The rounding of 8-bit rows makes the smallest differences large: CTranslate2 agrees with itself in 44 to 46 % when it only
    // changes the instruction set.
    [Theory]
    [Trait("Category", "ModelFiles")]
    [InlineData(ReferenceTranslations.Floats, true, 0.95)]
    [InlineData(ReferenceTranslations.Bytes, false, 0.40)]
    public async Task The_trained_model_gives_the_tokens_of_CTranslate2(string reference, bool expandsRows, double least)
    {
        string[] expected = reference.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string[] sentences = ReadSentences();
        using SequenceRunner runner = SequenceRunner.Load(
            PublishedModel("srhd-translation"),
            beams: 4,
            usesWholeVocabulary: true,
            new ModelLoadOptions(),
            Token,
            expandsRows
        );
        int[][] sources = [.. sentences.Select(sentence => runner.Tokenizer.Encode(sentence, Token))];

        SearchResult[] results = await Task.WhenAll(
            runner.Search([.. sources.Select(source => new SearchRequest(source, runner.Sizes.LimitFor(source.Length)))])
        );

        Assert.Equal(expected.Length, results.Length);
        int equal = results.Zip(expected).Count(pair => Hash(pair.First.Hypotheses[0].Tokens) == pair.Second);
        Assert.True(equal >= least * expected.Length, $"{equal} of {expected.Length} translations are equal");

        static string Hash(int[] tokens) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(' ', tokens))))[..8];
    }

    [Fact]
    [Trait("Category", "ModelFiles")]
    public async Task The_model_of_transformers_translates()
    {
        using MarianTranslator translator = await MarianTranslator.LoadAsync(
            PublishedModel("opus-mt-ru-en"),
            cancellationToken: Token
        );

        TranslationResult result = await translator.TranslateAsync(
            new(Languages.Russian, Languages.English, "Сегодня в городе идёт дождь."),
            Token
        );

        Assert.Null(result.Error);
        Assert.Contains("rain", result.TargetText);
        Assert.False(translator.Info.KnowsMarkers);
    }

    private static string[] ReadSentences()
    {
        using JsonDocument neutral = JsonDocument.Parse(
            File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/conformance/inference/neutral.json"))
        );
        return [.. neutral.RootElement.GetProperty("russian").EnumerateArray().Select(line => line.GetString()!)];
    }

    private static string PublishedModel(string name)
    {
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        return Path.Combine(folder, name);
    }
}
