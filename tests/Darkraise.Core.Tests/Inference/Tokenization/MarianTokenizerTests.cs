using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Tokenization;

/// <summary>Holds the tokenizer against sentencepiece 0.2.3, on the corpus that <c>tools/inference/golden.py</c> writes.</summary>
public sealed class MarianTokenizerTests
{
    private const string ModelsVariable = "DARKRAISE_INFERENCE_MODELS";

    private static readonly string Corpus = RepositoryFiles.Path("tests/assets/verification/conformance/inference");
    private static readonly string Family = Path.Combine(Corpus, "cases", "marian");

    [Fact]
    public void Every_line_gives_the_pieces_and_tokens_of_the_reference()
    {
        using JsonDocument lines = Json(Path.Combine(Corpus, "neutral.json"));
        using JsonDocument expected = Json(Path.Combine(Family, "expected.json"));
        MarianTokenizer tokenizer = Open(Read);
        // Each model takes the part of both, so that the target model is held to the reference as well.
        MarianTokenizer reversed = Open(name =>
            Read(
                name switch
                {
                    "source.spm" => "target.spm",
                    "target.spm" => "source.spm",
                    _ => name,
                }
            )
        );
        int cases = 0;
        int decoded = 0;
        foreach (JsonElement line in expected.RootElement.GetProperty("tokenizer").EnumerateArray())
        {
            string text = lines
                .RootElement.GetProperty(line.GetProperty("group").GetString()!)[line.GetProperty("line").GetInt32()]
                .GetString()!;
            foreach (
                (string side, MarianTokenizer encodes, MarianTokenizer decodes) in new[]
                {
                    ("source", tokenizer, reversed),
                    ("target", reversed, tokenizer),
                }
            )
            {
                JsonElement wanted = line.GetProperty(side);
                SentencePieceModel model = SentencePieceFile.Read(Read(side + ".spm")!);
                ReadOnlySpan<byte> normalized = new SentencePieceNormalizer(model).Normalize(text);
                List<TokenPiece> pieces = [];
                new UnigramModel(model).Encode(normalized, pieces, default);
                Assert.Equal(wanted.GetProperty("normalized").GetString(), Encoding.UTF8.GetString(normalized));
                Assert.Equal(Integers(wanted.GetProperty("pieces")), pieces.Select(piece => piece.Token));

                int[] tokens = encodes.Encode(text);
                Assert.Equal([.. Integers(wanted.GetProperty("ids")), encodes.EndToken], tokens);
                cases++;
                if (tokens.Contains(encodes.UnknownToken))
                    continue;
                Assert.Equal(wanted.GetProperty("decoded").GetString(), Written(decodes.Decode(tokens)));
                decoded++;
            }
        }

        Assert.Equal(616, cases);
        Assert.InRange(decoded, 100, cases);
    }

    [Fact]
    public void A_long_text_gives_the_pieces_of_the_reference()
    {
        using JsonDocument lines = Json(Path.Combine(Corpus, "neutral.json"));
        string all = string.Join(' ', lines.RootElement.GetProperty("russian").EnumerateArray().Select(line => line.GetString()));
        SentencePieceModel model = SentencePieceFile.Read(Read("source.spm")!);
        List<TokenPiece> pieces = [];

        new UnigramModel(model).Encode(
            new SentencePieceNormalizer(model).Normalize(string.Concat(Enumerable.Repeat(all, 20))),
            pieces,
            default
        );

        // The scores add up to -436,758, far beyond where 32 bits still tell two pieces apart.
        Assert.Equal(84_541, pieces.Count);
        Assert.Equal(
            "b9a4f15248eab32975b389766cacad359b5b68167136c130cf88c9e3fd0fe47f",
            Hash(string.Join(' ', pieces.Select(piece => piece.Token)))
        );
    }

    [Theory]
    [InlineData("base")]
    [InlineData("markers")]
    public void A_model_gives_the_tokens_of_its_cases(string id)
    {
        using JsonDocument expected = Json(Path.Combine(Family, "expected.json"));
        JsonElement model = expected
            .RootElement.GetProperty("models")
            .EnumerateArray()
            .Single(model => model.GetProperty("id").GetString() == id);
        MarianTokenizer tokenizer = Open(name => Read(name, id));

        Assert.Equal(model.GetProperty("end").GetInt32(), tokenizer.EndToken);
        Assert.Equal(model.GetProperty("unknown").GetInt32(), tokenizer.UnknownToken);
        Assert.Equal(model.GetProperty("pad").GetInt32(), tokenizer.PadToken);
        Assert.Equal(Integers(model.GetProperty("added")), tokenizer.Markers.Values.Order());
        Assert.Equal(Integers(model.GetProperty("targetVocabulary")), tokenizer.TargetTokens);
        int cases = 0;
        foreach (JsonElement form in model.GetProperty("forms").EnumerateArray())
        {
            foreach (JsonElement search in form.GetProperty("searches").EnumerateArray())
            {
                MarianPart[] parts = Parts(search.GetProperty("text").GetString()!, tokenizer);
                int[] tokens = tokenizer.Encode(parts);
                Assert.Equal(Integers(search.GetProperty("source")), tokens);
                Assert.Equal(parts.Where(part => part.IsMarker), tokenizer.Decode(tokens).Where(part => part.IsMarker));
                cases++;
            }
        }

        Assert.InRange(cases, 50, int.MaxValue);
    }

    [Theory]
    [InlineData("⦃V0⦄")]
    [InlineData("Обычный ⦃T1⦄ текст ⦃#dialog⦄")]
    [InlineData("</s> <pad>")]
    public void Text_never_becomes_a_marker_or_a_sign(string text)
    {
        // The longest unknown run and a piece of the file itself are spelled like a marker here.
        byte[] source =
        [
            .. Read("source.spm")!,
            .. SentencePieceFile.Piece("⦃V0⦄", -1),
            .. SentencePieceFile.Piece("▁⦃V0⦄", -1),
            .. SentencePieceFile.Piece("<pad>", -1, SentencePieceType.UserDefined),
        ];
        foreach (
            Func<string, byte[]?> files in new Func<string, byte[]?>[]
            {
                name => Read(name, "markers"),
                name => name == "vocab.json" ? null : Read(name, "markers"),
                name => name == "source.spm" ? source : Read(name, "markers"),
            }
        )
        {
            MarianTokenizer tokenizer = Open(files);
            int[] tokens = tokenizer.Encode(text);

            Assert.Equal(10, tokenizer.Markers.Count);
            Assert.Empty(tokens.Intersect(tokenizer.Markers.Values));
            Assert.DoesNotContain(tokenizer.PadToken ?? -1, tokens);
            Assert.Equal(1, tokens.Count(token => token == tokenizer.EndToken));
        }
    }

    [Fact]
    public void Shared_vocabulary_gives_the_same_tokens()
    {
        MarianTokenizer numbers = Open(name => Read(name, "markers"));
        MarianTokenizer list = Open(name => name == "vocab.json" ? null : Read(name, "markers"));
        const string text = "Поезд на Казань отходит в половине девятого.";

        Assert.Equal(numbers.Encode(text), list.Encode(text));
        Assert.Equal(numbers.TargetTokens, list.TargetTokens);
        Assert.Equal(numbers.Markers, list.Markers);
    }

    [Fact]
    public void Decode_GivesTextAndMarkersInTheirOrder()
    {
        MarianTokenizer tokenizer = Open(name => Read(name, "markers"));
        MarianTokenizer english = Open(name => Read(name == "source.spm" ? "target.spm" : name, "markers"));
        MarianPart first = new("⦃V0⦄", tokenizer.Markers["⦃V0⦄"]);
        MarianPart second = new("⦃T1⦄", tokenizer.Markers["⦃T1⦄"]);

        int[] tokens = english.Encode([first, new("  The cat  "), second, first, new("and the day.")]);

        Assert.Equal([first, new("The cat"), second, first, new("and the day.")], tokenizer.Decode(tokens));
        Assert.Empty(tokenizer.Decode([tokenizer.EndToken, tokenizer.UnknownToken, tokenizer.PadToken!.Value]));
        Assert.Throws<ArgumentOutOfRangeException>(() => tokenizer.Decode([tokenizer.VocabularySize]));
        Assert.Throws<ArgumentOutOfRangeException>(() => tokenizer.Decode([-1]));
    }

    [Fact]
    public void Encode_RefusesAMarkerThatTheModelDoesNotHave()
    {
        Assert.Throws<ArgumentException>(() => Open(Read).Encode([new("⦃V0⦄", 553)]));
        Assert.Throws<ArgumentException>(() => Open(name => Read(name, "markers")).Encode([new("</s>", 0)]));
    }

    [Theory]
    [InlineData("vocab.json", "[]", "not an object of tokens")]
    [InlineData("vocab.json", """{"</s>": 0, "<unk>": 1.5}""", "not an object of tokens")]
    [InlineData("vocab.json", """{"</s>": 0, "<unk>": 1""", "JSON data is damaged")]
    [InlineData("vocab.json", """{"</s>": 0, "<unk>": 1} x""", "JSON data is damaged")]
    [InlineData("vocab.json", """{"</s>": 0, "\ud83d": 1}""", "JSON data is damaged")]
    [InlineData("vocab.json", """{"</s>": 0, "<unk>": 1, "a": 2, "a": 3}""", "the token a twice")]
    [InlineData("vocab.json", """{"</s>": 0, "<unk>": 1, "a": 1}""", "the token a has the number 1")]
    [InlineData("vocab.json", """{"</s>": 0, "<unk>": 1, "a": 2000000000}""", "the number 2000000000")]
    [InlineData("vocab.json", """{"</s>": 0, "<unk>": 1, "a": -1}""", "the number -1")]
    [InlineData("vocab.json", """{"</s>": 0}""", "it has no <unk>")]
    [InlineData("vocab.json", """{"<unk>": 0}""", "it has no </s>")]
    [InlineData("added_tokens.json", """{"⦃V0⦄": 551}""", "the number 551")]
    [InlineData("added_tokens.json", """{"</s>": 5}""", "the numbers 0 and 5")]
    [InlineData("source.spm", "x", "source.spm: ")]
    [InlineData("target.spm", "x", "target.spm: ")]
    public void Open_RefusesADamagedFile(string file, string content, string reason)
    {
        MalformedFileException e = Assert.Throws<MalformedFileException>(() =>
            Open(name => name == file ? Encoding.UTF8.GetBytes(content) : Read(name))
        );

        Assert.Contains(reason, e.Message);
    }

    [Theory]
    [InlineData("""{"</s>": 0}""")]
    [InlineData("""["</s>", 1]""")]
    [InlineData("""["</s>", "<unk>", "a", "a"]""")]
    [InlineData("""["</s>", "<unk>" """)]
    public void Open_RefusesADamagedList(string content) =>
        Assert.Throws<MalformedFileException>(() =>
            Open(name =>
                name switch
                {
                    "vocab.json" => null,
                    "shared_vocabulary.json" => Encoding.UTF8.GetBytes(content),
                    _ => Read(name),
                }
            )
        );

    [Fact]
    public void Open_NamesAMissingFileAndALimit()
    {
        foreach (string missing in new[] { "source.spm", "target.spm", "vocab.json" })
        {
            FileNotFoundException e = Assert.Throws<FileNotFoundException>(() =>
                Open(name => name == missing || name == "shared_vocabulary.json" ? null : Read(name))
            );
            Assert.Contains(missing, e.Message);
        }

        InferenceLimits limits = new() { MaxVocabulary = 548 };
        InferenceLimitExceededException limit = Assert.Throws<InferenceLimitExceededException>(() =>
            MarianTokenizer.Open(Read, limits)
        );
        Assert.Contains("vocab.json", limit.Message);
        Assert.Throws<OperationCanceledException>(() => MarianTokenizer.Open(Read, InferenceLimits.Default, new(canceled: true)));
    }

    [Fact]
    [Trait("Category", "ModelFiles")]
    public void The_trained_model_gives_the_tokens_of_the_reference()
    {
        string? models = Environment.GetEnvironmentVariable(ModelsVariable);
        Assert.SkipUnless(!string.IsNullOrEmpty(models), $"{ModelsVariable} names no folder with models.");
        string folder = Path.Combine(models, "srhd-translation");
        string[] files = ["source.spm", "target.spm", "vocab.json", "shared_vocabulary.json", "added_tokens.json"];
        Assert.All(files, name => Assert.True(File.Exists(Path.Combine(folder, name)), $"{folder} has no {name}"));
        MarianTokenizer tokenizer = Open(name => File.ReadAllBytes(Path.Combine(folder, name)));
        using JsonDocument lines = Json(Path.Combine(Corpus, "neutral.json"));
        string[] texts =
        [
            .. lines
                .RootElement.EnumerateObject()
                .SelectMany(group => group.Value.EnumerateArray())
                .Select(line => line.GetString()!),
        ];

        Assert.Equal(
            [261, 4247, 46, 164, 1087, 6364, 46, 490, 41, 48, 17, 42, 60, 44, 774, 3, 0],
            tokenizer.Encode("Утром мы пьём чай на кухне.")
        );
        Assert.Equal(
            "15a8b2e652a4a1ef67fd9a7cc7a26ffbab52ce4d6264c52b7196a77b497f1d6f",
            Hash(string.Concat(texts.Select(text => string.Join(' ', tokenizer.Encode(text)) + "\n")))
        );
        Assert.Equal(261, tokenizer.Markers.Count);
        Assert.Equal(32_258, tokenizer.TargetTokens.Count);
        Assert.Equal(
            "48420705b3e1a815b5065143a55d0212ccd3a98c636ec10e47c5cb3cf28672b3",
            Hash(string.Join(' ', tokenizer.TargetTokens))
        );

        MarianTokenizer list = Open(name => name == "vocab.json" ? null : File.ReadAllBytes(Path.Combine(folder, name)));
        Assert.All(texts, text => Assert.Equal(tokenizer.Encode(text), list.Encode(text)));

        MarianTokenizer english = Open(name =>
            File.ReadAllBytes(Path.Combine(folder, name == "source.spm" ? "target.spm" : name))
        );
        Assert.Equal(
            "5549b018c520e04a3928cbd824de00ec67545b54f16d7f005580d556f5846d74",
            Hash(
                string.Concat(
                    lines
                        .RootElement.GetProperty("english")
                        .EnumerateArray()
                        .Select(line => Written(tokenizer.Decode(english.Encode(line.GetString()!))) + "\n")
                )
            )
        );
    }

    private static MarianTokenizer Open(Func<string, byte[]?> read) => MarianTokenizer.Open(read, InferenceLimits.Default);

    private static byte[]? Read(string name) => Read(name, "base");

    private static byte[]? Read(string name, string model)
    {
        string[] places = ["tokenizer", model, Path.Combine(model, "int8")];
        string? path = places.Select(place => Path.Combine(Family, place, name)).FirstOrDefault(File.Exists);
        return path is null ? null : File.ReadAllBytes(path);
    }

    private static MarianPart[] Parts(string text, MarianTokenizer tokenizer)
    {
        List<MarianPart> parts = [];
        int done = 0;
        for (int start; (start = text.IndexOf('⦃', done)) >= 0; )
        {
            int end = text.IndexOf('⦄', start) + 1;
            parts.Add(new(text[done..start]));
            parts.Add(new(text[start..end], tokenizer.Markers[text[start..end]]));
            done = end;
        }

        return [.. parts, new(text[done..])];
    }

    private static string Written(List<MarianPart> parts) => string.Concat(parts.Select(part => part.Text));

    private static int[] Integers(JsonElement list) => [.. list.EnumerateArray().Select(number => number.GetInt32())];

    private static JsonDocument Json(string path) => JsonDocument.Parse(File.ReadAllBytes(path));

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
