using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Vulkan;

namespace Darkraise.Tests.Inference.Running;

public sealed class SequenceRunnerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-model-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("")]
    [InlineData("int8")]
    public async Task A_folder_translates_texts(string form)
    {
        MarianCorpus.CopyWhole("base", form, _folder);
        using SequenceRunner runner = Load(usesWholeVocabulary: false);
        JsonElement[] searches =
        [
            .. MarianCorpus
                .Form("base", "int8")
                .GetProperty("searches")
                .EnumerateArray()
                .Where(search => search.GetProperty("vocabulary").GetString() == "target"),
        ];

        SearchResult[] results = await Task.WhenAll(
            runner.Search([
                .. searches.Select(search => new SearchRequest(
                    runner.Tokenizer.Encode(search.GetProperty("text").GetString()!),
                    search.GetProperty("limit").GetInt32()
                )),
            ])
        );

        for (int i = 0; i < searches.Length; i++)
        {
            int[] expected = searches[i].GetProperty("hypotheses")[0].Integers("ids");
            Hypothesis best = results[i].Hypotheses[0];
            Assert.Equal(expected, best.IsComplete ? [.. best.Tokens, 0] : best.Tokens);
        }

        Assert.Contains(results, result => runner.Tokenizer.Decode(result.Hypotheses[0].Tokens) is [{ Text: [_, ..] }]);
        Assert.Equal("CPU", runner.Device.Backend);
        Assert.Equal((128, 128), (runner.Sizes.Positions, runner.Sizes.MostTokens));
    }

    [Fact]
    public async Task Markers_are_those_of_the_model()
    {
        MarianCorpus.CopyWhole("markers", "int8", _folder);
        using SequenceRunner runner = Load(usesWholeVocabulary: true);
        int value = runner.Tokenizer.Markers["⦃V0⦄"];
        int[] source = runner.Tokenizer.Encode([new MarianPart("Бабушка печёт пироги с"), new MarianPart("⦃V0⦄", value)]);
        SearchRequest request = new(source, runner.Sizes.LimitFor(source.Length));

        SearchResult free = await runner.Search([request])[0];
        SearchResult bound = await runner.Search([request with { Values = [value] }])[0];

        // A marker that the request does not name is never written.
        Assert.DoesNotContain(value, free.Hypotheses.SelectMany(hypothesis => hypothesis.Tokens));
        Assert.All(bound.Hypotheses.Where(h => h.IsComplete), h => Assert.Single(h.Tokens, token => token == value));
        Assert.Contains(bound.Hypotheses, hypothesis => hypothesis.IsComplete);
        Assert.Throws<ArgumentException>(() => runner.Search([request with { Tags = [5] }]));
    }

    [Fact]
    public async Task A_ban_on_repetition_is_kept()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        using SequenceRunner runner = Load(usesWholeVocabulary: true);
        SearchRequest[] requests =
        [
            .. Enumerable
                .Range(3, 40)
                .Select(i => new SearchRequest([.. Enumerable.Range(0, 9).Select(k => 3 + i * k * 7 % 500), 0], 80)),
        ];

        SearchResult[] free = await Task.WhenAll(runner.Search(requests)),
            bound = await Task.WhenAll(runner.Search([.. requests.Select(request => request with { BansRepetition = true })]));

        Assert.Contains(free, result => Repeats(result.Hypotheses[0].Tokens));
        Assert.DoesNotContain(bound, result => result.Hypotheses.Any(hypothesis => Repeats(hypothesis.Tokens)));
    }

    [Fact]
    public void A_vocabulary_that_the_model_has_no_rows_for_is_refused()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        string file = Path.Combine(_folder, "vocab.json");
        File.WriteAllText(file, File.ReadAllText(file).TrimEnd()[..^1] + ", \"one\": 549}");

        MalformedFileException e = Assert.Throws<MalformedFileException>(() => Load(true));

        Assert.Equal("The vocabulary has 550 tokens, but the model has 548 rows for them.", e.Message);
    }

    [Fact]
    public void Options_that_cannot_be_are_refused()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);

        Assert.Throws<ArgumentOutOfRangeException>(() => Load(true, beams: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Load(true, beams: 65));
        Assert.Throws<ArgumentOutOfRangeException>(() => Load(true, new ModelLoadOptions { Threads = -1 }));
    }

    [Fact]
    public async Task A_lost_card_fails_what_runs_and_the_next_text_loads_the_model_again()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        using FakeDriver driver = new(new FakeCard("card"));
        ModelLoadOptions options = new() { Device = DevicePreference.RequireGpu, Vulkan = driver.Loader };
        SequenceRunner runner = Load(false, options);
        // The model keeps what it was loaded with.
        options.Device = DevicePreference.Cpu;
        SearchRequest request = new([5, 6, 0], 8);
        Assert.Null((await runner.Search([request])[0]).Error);

        driver.Results["vkQueueSubmit2"] = VkResult.VK_ERROR_DEVICE_LOST;
        SearchResult[] lost = await Task.WhenAll(runner.Search([request, request]));
        Assert.All(lost, result =>
            Assert.Equal(
                ("The model failed: card is lost: vkQueueSubmit2 gave VK_ERROR_DEVICE_LOST.", 0),
                (result.Error, result.Hypotheses.Count)
            )
        );
        Assert.Equal((0, 0), (driver.LiveDevices, driver.LiveAllocations));

        driver.Results.Clear();
        Assert.Null((await runner.Search([request])[0]).Error);
        Assert.Equal(("card", 1), (runner.Device.Name, driver.LiveDevices));

        driver.Results["vkWaitSemaphores"] = VkResult.VK_ERROR_DEVICE_LOST;
        Assert.Contains("second failure within a minute", (await runner.Search([request])[0]).Error);
        driver.Results.Clear();
        Assert.Contains("second failure within a minute", (await runner.Search([request])[0]).Error);
        Assert.Equal(0, driver.LiveDevices);
        runner.Dispose();
    }

    [Fact]
    public async Task A_card_without_memory_fails_the_texts_and_keeps_the_model()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        using FakeDriver driver = new(new FakeCard("card"));
        using SequenceRunner runner = Load(
            false,
            new ModelLoadOptions { Device = DevicePreference.RequireGpu, Vulkan = driver.Loader }
        );
        SearchRequest request = new([5, 6, 0], 8);
        driver.Results["vkAllocateMemory"] = VkResult.VK_ERROR_OUT_OF_DEVICE_MEMORY;
        for (int i = 0; i < 3; i++)
            Assert.Matches("^The model failed: card has no memory for .* bytes\\.$", (await runner.Search([request])[0]).Error!);
        Assert.Equal(1, driver.LiveDevices);

        driver.Results.Clear();
        Assert.Null((await runner.Search([request])[0]).Error);
    }

    [Fact]
    public async Task A_model_whose_card_is_gone_goes_on_with_the_processor()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        using FakeDriver driver = new(new FakeCard("card"));
        using SequenceRunner runner = Load(
            false,
            new ModelLoadOptions { Device = DevicePreference.PreferGpu, Vulkan = driver.Loader }
        );
        SearchRequest request = new([5, 6, 0], 8);
        Assert.Equal(("Vulkan", null), (runner.Device.Backend, runner.Device.FallbackReason));

        driver.Results["vkQueueSubmit2"] = VkResult.VK_ERROR_DEVICE_LOST;
        Assert.NotNull((await runner.Search([request])[0]).Error);
        driver.Results["vkCreateDevice"] = VkResult.VK_ERROR_INITIALIZATION_FAILED;
        SearchResult result = await runner.Search([request])[0];

        Assert.Equal("CPU", runner.Device.Backend);
        Assert.Contains("vkCreateDevice gave VK_ERROR_INITIALIZATION_FAILED", runner.Device.FallbackReason);
        using SequenceRunner processor = Load(false);
        Assert.Equal((await processor.Search([request])[0]).Hypotheses[0].Tokens, result.Hypotheses[0].Tokens);
    }

    [Fact]
    public async Task Files_that_are_gone_or_changed_are_an_error_of_the_result()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        using FakeDriver driver = new(new FakeCard("card"));
        using SequenceRunner runner = Load(
            false,
            new ModelLoadOptions { Device = DevicePreference.PreferGpu, Vulkan = driver.Loader }
        );
        driver.Results["vkQueueSubmit2"] = VkResult.VK_ERROR_DEVICE_LOST;
        await runner.Search([new([5, 6, 0], 8)])[0];
        driver.Results.Clear();
        File.Delete(Path.Combine(_folder, "model.bin"));

        Assert.StartsWith(
            "The model failed: The model could not be loaded again: ",
            (await runner.Search([new([5, 6, 0], 8)])[0]).Error
        );
    }

    [Fact]
    public async Task Disposal_ends_the_searches()
    {
        MarianCorpus.CopyWhole("base", "int8", _folder);
        SequenceRunner runner = Load(usesWholeVocabulary: true);
        Task<SearchResult>[] tasks = runner.Search([.. Enumerable.Repeat(new SearchRequest([5, 6, 0], 128), 500)]);

        runner.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => tasks[^1]);
        Assert.Throws<ObjectDisposedException>(() => runner.Search([new SearchRequest([5, 0], 9)]));
    }

    private static bool Repeats(int[] tokens)
    {
        for (int group = 1; group <= 16; group++)
        {
            for (int start = 0; start + 3 * group <= tokens.Length; start++)
            {
                ReadOnlySpan<int> first = tokens.AsSpan(start, group);
                if (
                    first.SequenceEqual(tokens.AsSpan(start + group, group))
                    && first.SequenceEqual(tokens.AsSpan(start + 2 * group, group))
                )
                    return true;
            }
        }

        return false;
    }

    private SequenceRunner Load(bool usesWholeVocabulary, ModelLoadOptions? options = null, int beams = 4) =>
        SequenceRunner.Load(
            _folder,
            beams,
            usesWholeVocabulary,
            options ?? new ModelLoadOptions { Threads = 3 },
            TestContext.Current.CancellationToken
        );
}
