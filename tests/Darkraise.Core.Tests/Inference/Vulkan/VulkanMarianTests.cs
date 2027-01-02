using System.Text.Json;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Running;
using Darkraise.Inference.Vulkan;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Running;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>Whole tiny translators on a graphics card.</summary>
public sealed class VulkanMarianTests
{
    [Theory]
    [InlineData("base", "float32")]
    [InlineData("base", "")]
    [InlineData("markers", "float32")]
    [InlineData("markers", "")]
    public void Every_form_gives_the_logits_of_CTranslate2(string id, string form)
    {
        int columns = MarianCorpus.Model(id).GetProperty("outputSize").GetInt32();
        using VulkanBackend backend = new(RealCard.Open());
        using StoredModel stored = MarianCorpus.Open(MarianCorpus.Folder(id, form));
        Network network = new(stored, backend, WeightForm.AsStored, columns);
        foreach (JsonElement entry in MarianCorpus.Form(id, "float32").GetProperty("logits").EnumerateArray())
        {
            float[] wanted = entry.Matrix("logits");
            int[] source = entry.Integers("source"),
                target = entry.Integers("target");

            RequireNear(wanted, network.Force(source, target, 1), columns, 1e-4f);
            RequireNear(wanted, network.Force(source, target, 5), columns, 1e-4f);
        }
    }

    [Theory]
    [InlineData("base")]
    [InlineData("markers")]
    public void Integers_give_the_logits_of_CTranslate2(string id)
    {
        int columns = MarianCorpus.Model(id).GetProperty("outputSize").GetInt32();
        using VulkanBackend card = new(RealCard.Open());
        Assert.SkipUnless(card.UsesIntegers, "The card multiplies no 8-bit numbers.");
        using StoredModel stored = MarianCorpus.Open(MarianCorpus.Folder(id, "int8"));
        Network network = new(stored, card, WeightForm.AsStored, columns);
        foreach (JsonElement entry in MarianCorpus.Form(id, "int8").GetProperty("logits").EnumerateArray())
        {
            float[] actual = network.Force(entry.Integers("source"), entry.Integers("target"), 4);
            RequireNear(entry.Matrix("logits"), actual, columns, 1e-3f);
        }
    }

    // Without integers the card does not round what it multiplies 8-bit weights with, so CTranslate2 is no reference.
    [Theory]
    [InlineData("base")]
    [InlineData("markers")]
    public void Eight_bit_weights_give_the_logits_of_their_numbers(string id)
    {
        int columns = MarianCorpus.Model(id).GetProperty("outputSize").GetInt32();
        using VulkanBackend card = new(RealCard.Open(), usesIntegers: false);
        using CpuBackend processor = new(3);
        using StoredModel stored = MarianCorpus.Open(MarianCorpus.Folder(id, "int8"));
        Network bytes = new(stored, card, WeightForm.AsStored, columns),
            floats = new(stored, processor, WeightForm.Floats, columns);
        foreach (JsonElement entry in MarianCorpus.Form(id, "int8").GetProperty("logits").EnumerateArray())
        {
            int[] source = entry.Integers("source"),
                target = entry.Integers("target");

            RequireNear(floats.Force(source, target, 4), bytes.Force(source, target, 4), columns, 1e-3f);
        }
    }

    // One at a time, because the card multiplies larger batches of these weights in 16 bits.
    [Theory]
    [InlineData("base")]
    [InlineData("markers")]
    public void Every_search_gives_the_translations_of_CTranslate2(string id) =>
        MarianModelTests.RequireEverySearch(id, "float32", RealCard.Options(), together: 1);

    [Fact]
    public void A_text_gives_the_same_bits_alone_and_among_others()
    {
        // The sums of floats depend on how a product is cut into groups.
        using (VulkanBackend card = new(RealCard.Open()))
            Assert.SkipUnless(card.UsesIntegers, "The card multiplies no 8-bit numbers.");
        MarianModelTests.RequireSameBits("int8", RealCard.Options());
    }

    [Theory]
    [InlineData("float32")]
    [InlineData("int8")]
    public void Each_marker_is_written_once_and_tags_in_their_order(string form) =>
        MarianModelTests.RequireMarkers(form, RealCard.Options());

    // The numbers of this token are only too large for the logits.
    [Fact]
    public void Logits_that_are_none_fail_the_translation()
    {
        int[] tokens = MarianCorpus.Model("base").Integers("targetVocabulary");
        string folder = Directory.CreateTempSubdirectory("darkraise-marian-").FullName;
        try
        {
            MarianCorpus.CopyWhole("base", "float32", folder);
            MarianCorpus.Enlarge(folder, tokens[^1], 1e38f);
            using StoredModel stored = MarianCorpus.Open(folder);
            using SequenceModel model = SequenceModel.Load(
                stored,
                tokens,
                beams: 2,
                RealCard.Options(),
                TestContext.Current.CancellationToken,
                keptTokens: 1
            );
            SearchRequest request = new([5, 6, 0], 12);

            SearchResult result = new BeamSearch(model, 0, []).Run([request], TestContext.Current.CancellationToken)[0]!;

            Assert.Equal("The model failed: Product 'output' gave a value that is not finite.", result.Error);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_search_refuses_a_model_that_does_not_keep_what_it_has_rules_for()
    {
        int[] tokens = MarianCorpus.Model("base").Integers("targetVocabulary");
        using SequenceModel model = MarianCorpus.Load("base", "int8", tokens, keptTokens: 1, beams: 4, RealCard.Options());

        Assert.Throws<ArgumentException>(() => new BeamSearch(model, tokens[1], []));
        Assert.Throws<ArgumentException>(() => new BeamSearch(model, tokens[0], [tokens[1]]));
    }

    private static void RequireNear(float[] expected, float[] actual, int columns, float tolerance)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int row = 0; row < expected.Length; row += columns)
        {
            float largest = expected.Skip(row).Take(columns).Max(Math.Abs);
            for (int i = row; i < row + columns; i++)
            {
                if (!(Math.Abs(expected[i] - actual[i]) <= tolerance * largest))
                    Assert.Fail($"row {row / columns}, token {i - row} is {actual[i]:R}, expected {expected[i]:R}");
            }
        }
    }

    /// <summary>The graphs of a model on a backend, each with room for a few more rows than it is given.</summary>
    private sealed class Network
    {
        private const int CacheRows = 600,
            SourceRows = 600,
            Capacity = 7;

        private readonly EncoderGraph _encoder;
        private readonly DecoderGraph _decoder;
        private readonly IComputePlan _encoding;
        private readonly IComputePlan _decoding;

        internal Network(StoredModel stored, IComputeBackend backend, WeightForm form, int outputs)
        {
            WeightSet set = stored.Weights(form, [.. Enumerable.Range(0, outputs)]);
            var weights = set.Sources.ToDictionary(w => w.Request.Name, w => backend.LoadWeight(w.Request, w.Source));
            var states = stored.Graphs.States(CacheRows, SourceRows).ToDictionary(s => s.Name, backend.CreateState);
            _encoder = stored.Graphs.Encoder(set.Requests, SourceRows, SourceRows);
            _decoder = stored.Graphs.Decoder(set.Requests, Capacity, CacheRows, CacheRows, SourceRows);
            _encoding = backend.Compile(_encoder.Graph, weights, states);
            _decoding = backend.Compile(_decoder.Graph, weights, states);
        }

        /// <summary>The logits after each token of a translation that is given, a few of its tokens at a time.</summary>
        internal float[] Force(int[] source, int[] target, int perStep)
        {
            for (int i = 0; i < source.Length; i++)
            {
                _encoding.Integers(_encoder.Ids)[i] = source[i];
                _encoding.Integers(_encoder.Positions)[i] = _encoding.Integers(_encoder.Targets)[i] = i;
                _encoding.Integers(_encoder.Ranges)[2 * i] = 0;
                _encoding.Integers(_encoder.Ranges)[2 * i + 1] = source.Length;
            }

            _encoding.Run([new AxisCount(_encoder.Rows, source.Length)], CancellationToken.None);
            int[] read = [-1, .. target];
            List<float> logits = [];
            for (int start = 0; start < read.Length; start += perStep)
            {
                int rows = Math.Min(perStep, read.Length - start);
                for (int i = 0; i < start + rows; i++)
                    _decoding.Integers(_decoder.Table)[i] = i;
                for (int i = 0; i < rows; i++)
                {
                    _decoding.Integers(_decoder.Ids)[i] = read[start + i];
                    _decoding.Integers(_decoder.Positions)[i] = _decoding.Integers(_decoder.Targets)[i] = start + i;
                    _decoding.Integers(_decoder.Ranges)[2 * i] = _decoding.Integers(_decoder.SourceRanges)[2 * i] = 0;
                    _decoding.Integers(_decoder.Ranges)[2 * i + 1] = start + i + 1;
                    _decoding.Integers(_decoder.SourceRanges)[2 * i + 1] = source.Length;
                }

                _decoding.Run(
                    [new AxisCount(_decoder.Rows, rows), new AxisCount(_decoder.History, start + rows)],
                    CancellationToken.None
                );
                logits.AddRange(_decoding.Read(_decoder.Logits));
            }

            return [.. logits];
        }
    }
}
