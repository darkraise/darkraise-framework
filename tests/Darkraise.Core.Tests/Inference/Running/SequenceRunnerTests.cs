using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Tests.Inference.Architectures;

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
        Assert.Throws<ComputeDeviceException>(() => Load(true, new ModelLoadOptions { Device = DevicePreference.RequireGpu }));
        using SequenceRunner runner = Load(true, new ModelLoadOptions { Device = DevicePreference.PreferGpu });
        Assert.NotNull(runner.Device.FallbackReason);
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
