using System.Text.Json;
using Darkraise.Inference.Running;
using Darkraise.Tests.Inference.Architectures;

namespace Darkraise.Tests.Inference.Running;

/// <summary>Holds the network and the search against CTranslate2, on the models of <c>tools/inference/golden.py</c>.</summary>
public sealed class MarianModelTests
{
    private const float Tolerance = 1e-4f;

    [Theory]
    [InlineData("base", "float32", "float32", null)]
    [InlineData("base", "int8", "int8", null)]
    [InlineData("base", "", "float32", false)]
    [InlineData("base", "", "int8", true)]
    [InlineData("markers", "float32", "float32", null)]
    [InlineData("markers", "int8", "int8", null)]
    [InlineData("markers", "", "float32", false)]
    [InlineData("markers", "", "int8", true)]
    public void Every_form_gives_the_logits_of_CTranslate2(string id, string form, string reference, bool? quantizes)
    {
        int columns = MarianCorpus.Model(id).GetProperty("outputSize").GetInt32();
        // The files of CTranslate2 in F32 stay so.
        using SequenceModel model = MarianCorpus.Load(
            id,
            form,
            [.. Enumerable.Range(0, columns)],
            quantizes: quantizes ?? form == "int8"
        );
        JsonElement expected = MarianCorpus.Form(id, reference);
        foreach (JsonElement entry in expected.GetProperty("logits").EnumerateArray())
        {
            float[] wanted = entry.Matrix("logits");
            int[] source = entry.Integers("source"),
                target = entry.Integers("target");

            Assert.InRange(Distance(Force(model, source, target, 1), wanted, columns), 0, Tolerance);
            Assert.InRange(Distance(Force(model, source, target, 5), wanted, columns), 0, Tolerance);
        }

        if (!expected.TryGetProperty("controls", out JsonElement controls))
            return;
        foreach (JsonElement control in controls.EnumerateArray())
        {
            float[] actual = Force(model, control.Integers("source"), control.Integers("target"), 1);
            float distance = Distance(actual, control.Matrix("logits"), columns);
            Assert.True(distance > 5 * Tolerance, $"{control.GetProperty("term").GetString()} would not be noticed: {distance}");
        }
    }

    [Theory]
    [InlineData("base", "float32")]
    [InlineData("base", "int8")]
    [InlineData("markers", "float32")]
    [InlineData("markers", "int8")]
    public void Every_search_gives_the_translations_of_CTranslate2(string id, string form)
    {
        int cases = 0;
        foreach (
            IGrouping<(int Beams, string Words), JsonElement> group in MarianCorpus
                .Form(id, form)
                .GetProperty("searches")
                .EnumerateArray()
                .GroupBy(search => (search.GetProperty("beams").GetInt32(), search.GetProperty("vocabulary").GetString()!))
        )
        {
            int[] tokens =
                group.Key.Words == "target"
                    ? MarianCorpus.Model(id).Integers("targetVocabulary")
                    : MarianCorpus.WholeVocabulary(id);
            using SequenceModel model = MarianCorpus.Load(id, form, tokens, group.Key.Beams, quantizes: form == "int8");
            BeamSearch search = new(model, 0, []);
            foreach (JsonElement[] batch in group.Chunk(SequenceModel.MostTexts))
            {
                SearchResult?[] results = search.Run([.. batch.Select(ToRequest)], TestContext.Current.CancellationToken);
                for (int i = 0; i < batch.Length; i++, cases++)
                    RequireSame(batch[i], results[i]!);
            }
        }

        Assert.InRange(cases, 56, 72);
    }

    [Fact]
    public void The_pad_token_is_never_written()
    {
        int[] allowed = MarianCorpus.WholeVocabulary("markers");
        using SequenceModel right = MarianCorpus.Load("markers", "float32", allowed, quantizes: false),
            wrong = MarianCorpus.Load("markers", "float32", [.. allowed.Append(548).Order()], quantizes: false);
        foreach (JsonElement entry in MarianCorpus.Form("markers", "float32").GetProperty("padNotBanned").EnumerateArray())
        {
            SearchRequest request = ToRequest(entry);
            int[] ids = [.. entry.Integers("ids").Where(token => token != 0)];

            Assert.Equal(ids, Best(wrong, request).Tokens);
            Assert.NotEqual(ids, Best(right, request).Tokens);
        }

        static Hypothesis Best(SequenceModel model, SearchRequest request) =>
            new BeamSearch(model, 0, []).Run([request], CancellationToken.None)[0]!.Hypotheses[0];
    }

    [Theory]
    [InlineData("float32")]
    [InlineData("int8")]
    public void Each_marker_is_written_once_and_tags_in_their_order(string form)
    {
        // The first four markers are tags, the next four values.
        int[] markers = MarianCorpus.Model("markers").Integers("added");
        using SequenceModel model = MarianCorpus.Load(
            "markers",
            form,
            MarianCorpus.Model("markers").Integers("targetVocabulary")
        );
        BeamSearch search = new(model, 0, markers);
        SearchRequest[] requests =
        [
            .. MarianCorpus
                .Form("markers", "float32")
                .GetProperty("searches")
                .EnumerateArray()
                .Select(entry => entry.Integers("source"))
                .Where(source => source.Intersect(markers).Any())
                .DistinctBy(source => string.Join(' ', source))
                .Select(source => new SearchRequest(source, model.Sizes.LimitFor(source.Length))
                {
                    Tags = [.. source.Where(markers[..4].Contains)],
                    Values = [.. source.Where(markers[4..8].Contains)],
                }),
        ];
        int finished = 0;
        foreach (SearchRequest[] batch in requests.Chunk(SequenceModel.MostTexts))
        {
            SearchResult?[] results = search.Run(batch, TestContext.Current.CancellationToken);
            foreach ((SearchRequest request, SearchResult? result) in batch.Zip(results))
            {
                foreach (Hypothesis hypothesis in result!.Hypotheses.Where(hypothesis => hypothesis.IsComplete))
                {
                    int[] written = [.. hypothesis.Tokens.Where(markers.Contains)];
                    Assert.Equal(request.Tags, written.Where(request.Tags.Contains));
                    Assert.Equal(request.Values.Concat(request.Tags).Order(), written.Order());
                    finished++;
                }
            }
        }

        Assert.InRange(finished, requests.Length, int.MaxValue);
    }

    [Theory]
    [InlineData("float32")]
    [InlineData("int8")]
    public void A_text_gives_the_same_bits_alone_and_among_31_others(string form)
    {
        using SequenceModel model = MarianCorpus.Load("base", form, MarianCorpus.WholeVocabulary("base"));
        BeamSearch search = new(model, 0, []);
        SearchRequest[] requests =
        [
            .. MarianCorpus
                .Form("base", "float32")
                .GetProperty("searches")
                .EnumerateArray()
                .Select(entry => entry.Integers("source"))
                .DistinctBy(source => string.Join(' ', source))
                .Take(SequenceModel.MostTexts)
                .Select((source, i) => new SearchRequest(source, i % 5 == 0 ? 7 : model.Sizes.LimitFor(source.Length))),
        ];
        Assert.Equal(SequenceModel.MostTexts, requests.Length);

        SearchResult?[] together = search.Run(requests, TestContext.Current.CancellationToken);

        for (int i = 0; i < requests.Length; i++)
        {
            SearchResult alone = search.Run([requests[i]], TestContext.Current.CancellationToken)[0]!;
            Assert.Equal(alone.Hypotheses.Select(h => h.Score), together[i]!.Hypotheses.Select(h => h.Score));
            foreach ((Hypothesis expected, Hypothesis actual) in alone.Hypotheses.Zip(together[i]!.Hypotheses))
                Assert.Equal(expected.Tokens, actual.Tokens);
        }
    }

    [Fact]
    public void A_text_whose_caller_gave_up_leaves_the_batch()
    {
        using SequenceModel model = MarianCorpus.Load("base", "int8", MarianCorpus.WholeVocabulary("base"));
        BeamSearch search = new(model, 0, []);
        int[] source = MarianCorpus.Form("base", "int8").GetProperty("searches")[0].Integers("source");
        SearchRequest request = new(source, 40);

        SearchResult?[] results = search.Run(
            [request with { CancellationToken = new CancellationToken(canceled: true) }, request],
            TestContext.Current.CancellationToken
        );

        Assert.Null(results[0]);
        Assert.NotEmpty(results[1]!.Hypotheses);
        Assert.Throws<OperationCanceledException>(() => search.Run([request], new CancellationToken(canceled: true)));
        Assert.NotEmpty(search.Run([request], CancellationToken.None)[0]!.Hypotheses);
    }

    private static SearchRequest ToRequest(JsonElement search) =>
        new(search.Integers("source"), search.GetProperty("limit").GetInt32());

    private static void RequireSame(JsonElement search, SearchResult result)
    {
        JsonElement[] expected = [.. search.GetProperty("hypotheses").EnumerateArray()];
        string text = search.GetProperty("text").GetString()!;
        Assert.Null(result.Error);
        Assert.Equal(expected.Length, result.Hypotheses.Count);
        foreach ((JsonElement wanted, Hypothesis actual) in expected.Zip(result.Hypotheses))
        {
            int[] ids = actual.IsComplete ? [.. actual.Tokens, 0] : actual.Tokens;
            Assert.True(
                wanted.Integers("ids").SequenceEqual(ids),
                $"'{text}' gave {string.Join(' ', ids)}, expected {string.Join(' ', wanted.Integers("ids"))}"
            );
            Assert.Equal(wanted.GetProperty("score").GetSingle(), actual.Score, 3e-5f);
        }
    }

    // The logits after each token of a translation that is given, a few of its tokens at a time.
    private static float[] Force(SequenceModel model, int[] source, int[] target, int perStep)
    {
        model.Encode([source], CancellationToken.None);
        int[] read = [-1, .. target];
        List<float> logits = [];
        for (int start = 0; start < read.Length; start += perStep)
        {
            int rows = Math.Min(perStep, read.Length - start);
            DecoderInputs inputs = model.InputsFor(rows);
            for (int i = 0; i < start + rows; i++)
                inputs.Table[i] = i;
            for (int i = 0; i < rows; i++)
            {
                inputs.Ids[i] = read[start + i];
                inputs.Positions[i] = inputs.CacheRows[i] = start + i;
                (inputs.Ranges[2 * i], inputs.Ranges[2 * i + 1]) = (0, start + i + 1);
                (inputs.SourceRanges[2 * i], inputs.SourceRanges[2 * i + 1]) = (0, source.Length);
            }

            logits.AddRange(model.Decode(rows, start + rows, CancellationToken.None));
        }

        return [.. logits];
    }

    // The largest difference in a row, in parts of the row's largest number.
    private static float Distance(float[] actual, float[] expected, int columns)
    {
        Assert.Equal(expected.Length, actual.Length);
        float distance = 0;
        for (int row = 0; row < expected.Length; row += columns)
        {
            float largest = 0,
                off = 0;
            for (int i = row; i < row + columns; i++)
            {
                largest = Math.Max(largest, Math.Abs(expected[i]));
                off = Math.Max(off, Math.Abs(expected[i] - actual[i]));
            }

            distance = Math.Max(distance, off / largest);
        }

        return distance;
    }
}
