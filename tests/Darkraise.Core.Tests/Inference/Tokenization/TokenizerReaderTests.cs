using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Tokenization;
using Darkraise.Tests.Inference.Files;
using static Darkraise.Tests.Inference.Tokenization.TokenizerFiles;

namespace Darkraise.Tests.Inference.Tokenization;

/// <summary>What the readers of a tokenizer's files accept, and what they refuse and why.</summary>
public sealed class TokenizerReaderTests
{
    public static TheoryData<string, Action<JsonObject>> UnsupportedParts =>
        new()
        {
            { "'NFKC'", json => json["normalizer"] = Part("NFKC") },
            { "'Nmt'", json => json["normalizer"] = Sequence("normalizers", Part("NFC"), Part("Nmt")) },
            {
                "pattern of Replace",
                json => json["normalizer"] = Part("Replace", ("pattern", new JsonObject { ["Regex"] = "a+" }), ("content", ""))
            },
            { "'Punctuation'", json => json["pre_tokenizer"] = Part("Punctuation") },
            { "\\\\w+", json => json["pre_tokenizer"] = Split(@"\w+") },
            {
                "behavior of Split",
                json =>
                {
                    json["pre_tokenizer"] = Split(Qwen2Pattern);
                    json["pre_tokenizer"]!["behavior"] = "Removed";
                }
            },
            {
                // It is a splitter that does nothing only where no space is left.
                "behavior of Split",
                json =>
                    json["pre_tokenizer"] = Part(
                        "Split",
                        ("pattern", Plainly(" ")),
                        ("behavior", "MergedWithPrevious"),
                        ("invert", false)
                    )
            },
            {
                "behind ByteLevel",
                json => json["pre_tokenizer"] = Sequence("pretokenizers", ByteLevelPart(), Split(Qwen2Pattern))
            },
            { "replacement of Metaspace", json => json["pre_tokenizer"] = Part("Metaspace", ("replacement", "_")) },
            {
                "pattern of Split",
                json =>
                    json["pre_tokenizer"] = Part(
                        "Split",
                        ("behavior", "Isolated"),
                        ("pattern", new JsonObject { ["Regex"] = null })
                    )
            },
            { "'often'", json => json["pre_tokenizer"] = Metaspace("often") },
            { "post_processor", json => json["post_processor"] = Part("Other") },
            { "decoder 'CTC'", json => json["decoder"] = Part("CTC") },
            { "decoder 'null'", json => json["decoder"] = null },
            {
                "decoder",
                json => json["decoder"] = Sequence("decoders", Part("Strip", ("content", "_"), ("start", 1), ("stop", 0)))
            },
            { "'WordLevel'", json => json["model"]!["type"] = "WordLevel" },
            { "end_of_word_suffix", json => json["model"]!["end_of_word_suffix"] = "</w>" },
            { "dropout", json => json["model"]!["dropout"] = 0.1 },
            { "single_word", json => json["added_tokens"]![0]!["single_word"] = true },
        };

    [Theory]
    [MemberData(nameof(UnsupportedParts))]
    public void Open_NamesThePartThatIsNotSupported(string name, Action<JsonObject> change)
    {
        string message = Refuse<UnsupportedFormatException>(ByteLevel(), change);

        Assert.StartsWith("tokenizer.json: ", message);
        Assert.Contains(name, message);
    }

    public static TheoryData<string, Action<JsonObject>> DamagedParts =>
        new()
        {
            { "has no model", json => json.Remove("model") },
            { "no vocabulary", json => json["model"]!.AsObject().Remove("vocab") },
            { "no merges", json => json["model"]!.AsObject().Remove("merges") },
            { "not an object of tokens", json => json["model"]!["vocab"] = new JsonObject { ["a"] = "1" } },
            { "not an object of tokens", json => json["model"]!["vocab"] = new JsonArray() },
            { "has the number -1", json => json["model"]!["vocab"] = new JsonObject { ["a"] = -1 } },
            { "has the number 1, which is taken", json => json["model"]!["vocab"]!["zz"] = 1 },
            { "no token 'xy'", json => Append(json["model"]!["merges"]!, "x y") },
            { "is not of two tokens", json => Append(json["model"]!["merges"]!, "a b c") },
            { "is not of two tokens", json => Append(json["model"]!["merges"]!, "ab") },
            { "not a list of merges", json => Append(json["model"]!["merges"]!, new JsonArray("a")) },
            { "no token '[UNK]'", json => json["model"]!["unk_token"] = "[UNK]" },
            { "has the number 400, and the vocabulary says 261", json => Append(json["added_tokens"]!, Added(400, "hello")) },
            { "or its number is there twice", json => Append(json["added_tokens"]!, Added(400, "<think>")) },
            { "or its number is there twice", json => Append(json["added_tokens"]!, Added(Think, "<end>")) },
            { "has no text", json => Append(json["added_tokens"]!, Added(400, "")) },
            { "The JSON data is damaged", json => json["added_tokens"]![0]!.AsObject().Remove("id") },
            { "The JSON data is damaged", json => json["normalizer"] = "NFC" },
            { "The JSON data is damaged", json => json["pre_tokenizer"] = new JsonObject() },
            {
                "names the token 999",
                json =>
                    json["post_processor"] = Part(
                        "BertProcessing",
                        ("sep", new JsonArray("s", 999)),
                        ("cls", new JsonArray("c", 1))
                    )
            },
            {
                "no token and its number",
                json =>
                    json["post_processor"] = Part("BertProcessing", ("sep", new JsonArray("s", 1)), ("cls", new JsonArray("c")))
            },
            {
                "leaves out the text",
                json =>
                    json["post_processor"] = Part(
                        "TemplateProcessing",
                        ("single", new JsonArray()),
                        ("special_tokens", new JsonObject())
                    )
            },
        };

    [Theory]
    [MemberData(nameof(DamagedParts))]
    public void Open_RefusesADamagedFile(string reason, Action<JsonObject> change)
    {
        string message = Refuse<MalformedFileException>(ByteLevel(), change);

        Assert.StartsWith("tokenizer.json: ", message);
        Assert.Contains(reason, message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"model\": {\"vocab\": {\"a\": 0}}")]
    [InlineData("{\"model\": {\"vocab\": {\"a\": 0}}} {}")]
    [InlineData("{\"model\": {}, \"model\": {}}")]
    [InlineData("{\"model\": {\"vocab\": {\"a\": 0, \"a\": 1}, \"merges\": []}}")]
    [InlineData("{\"model\": {\"type\": \"Unigram\", \"vocab\": [[\"a\", 1e999]]}}")]
    [InlineData("{\"model\": {\"type\": \"Unigram\", \"unk_id\": 1, \"vocab\": [[\"a\", 1]]}}")]
    [InlineData("{\"model\": {\"vocab\": {\"\\uD800\": 0}, \"merges\": []}}")]
    public void Open_RefusesWhatIsNoTokenizer(string json) =>
        Assert.Throws<MalformedFileException>(() =>
            Open(new Dictionary<string, byte[]> { ["tokenizer.json"] = Encoding.UTF8.GetBytes(json) })
        );

    [Fact]
    public void Open_RefusesMoreThanTheLimits()
    {
        int tokens = Think + 1;
        Assert.Equal(tokens, Open(ByteLevel(), new InferenceLimits { MaxVocabulary = tokens }).VocabularySize);
        Open(ByteLevel(), new InferenceLimits { MaxMerges = ByteMerges.Length });
        foreach (
            InferenceLimits limits in new InferenceLimits[]
            {
                new() { MaxVocabulary = tokens - 1 },
                new() { MaxMerges = ByteMerges.Length - 1 },
            }
        )
        {
            Assert.Throws<InferenceLimitExceededException>(() => Open(ByteLevel(), limits));
            Assert.Throws<InferenceLimitExceededException>(() => Open([.. ByteLevelNotes().Values], limits));
            Assert.Throws<InferenceLimitExceededException>(() => Open(VocabularyFiles(), limits));
        }

        Refuse<InferenceLimitExceededException>(ByteLevel(), json =>
            json["normalizer"] = Part("Prepend", ("prepend", new string('a', 257)))
        );
    }

    [Fact]
    public void Open_ReadsOlderForms()
    {
        JsonObject unigram = Unigram();
        unigram["model"]!.AsObject().Remove("type");
        unigram["pre_tokenizer"] = Part("Metaspace", ("replacement", "▁"), ("add_prefix_space", true));
        Assert.Equal(Open(Unigram()).Encode("ab a"), Open(unigram).Encode("ab a"));

        JsonObject words = WordPieces();
        words.Remove("added_tokens");
        words["model"]!.AsObject().Remove("type");
        Assert.Equal([5, 6], Open(words).Encode("playing"));
    }

    [Theory]
    [InlineData("always", true, "a a<mask>a", "4 5 4 5 14 4 5")]
    [InlineData("first", true, "a a<mask>a", "4 5 4 5 14 5")]
    [InlineData("never", true, "a a<mask>a", "5 4 5 14 5")]
    [InlineData("never", false, "a ab", "5 8")]
    public void Metaspace_PutsASignWhereItsSchemeSays(string scheme, bool splits, string text, string tokens)
    {
        JsonObject json = Unigram();
        json["pre_tokenizer"] = Metaspace(scheme, splits);

        Assert.Equal(tokens, string.Join(' ', Open(json).Encode(text, [Range.All]).Select(token => token.Token)));
    }

    [Fact]
    public void ByteLevel_CanPutASpaceBeforeAndHaveThePatternOfGpt2()
    {
        JsonObject json = ByteLevel();
        json["pre_tokenizer"] = ByteLevelPart(addsSpace: true, usesPattern: true);

        // "'S" is no ending for GPT-2, and a number keeps the space before it.
        Assert.Equal([266, 39, 83, 32, 271], Open(json).Encode("world'S 12"));
    }

    [Fact]
    public void Model_CanTakeWholeWordsWithoutMerges()
    {
        JsonObject json = ByteLevel();
        json["model"]!["ignore_merges"] = true;
        json["model"]!["vocab"]!["abc"] = Think + 1;

        TextTokenizer tokenizer = Open(json);
        Assert.Equal([Think + 1], tokenizer.Encode("abc"));
        Assert.Equal([97, 98], tokenizer.Encode("ab"));
    }

    public static TheoryData<string, string, byte[]?> UnsupportedNotes =>
        new()
        {
            { "'bert'", "model", Note("model", "bert") },
            { "'t5'", "model", Note("model", "t5") },
            { "'tekken'", "pre", Note("pre", "tekken") },
            { "'null'", "pre", null },
        };

    [Theory]
    [MemberData(nameof(UnsupportedNotes))]
    public void Gguf_NamesWhatIsNotSupported(string name, string key, byte[]? note) =>
        Assert.Contains(name, Assert.Throws<UnsupportedFormatException>(() => Open(Change(ByteLevelNotes(), key, note))).Message);

    public static TheoryData<string, string, byte[]?> DamagedNotes =>
        new()
        {
            { "has no tokenizer", "model", null },
            { "has no tokens", "tokens", null },
            { "has no merges", "merges", null },
            { "1 types", "token_type", Notes("token_type", 1) },
            { "has the type 7", "token_type", Notes("token_type", [.. Enumerable.Repeat(7, Think + 1)]) },
            { "no token 'xy'", "merges", Notes("merges", "x y") },
            { "which is no token", "eos", GgufFile.Item("tokenizer.ggml.eos_token_id", 100_000) },
        };

    [Theory]
    [MemberData(nameof(DamagedNotes))]
    public void Gguf_RefusesDamagedNotes(string reason, string key, byte[]? note)
    {
        Dictionary<string, byte[]> notes = ByteLevelNotes();
        if (key == "eos")
            (key, notes["add"]) = ("eos_token_id", Note("add_eos_token", true));

        Assert.Contains(reason, Assert.Throws<MalformedFileException>(() => Open(Change(notes, key, note))).Message);
    }

    [Fact]
    public void Gguf_RefusesScoresThatDoNotFit()
    {
        Assert.Contains(
            "no scores",
            Assert.Throws<MalformedFileException>(() => Open(Change(SpaceNotes(), "scores", null))).Message
        );
        Assert.Contains(
            "1 scores",
            Assert.Throws<MalformedFileException>(() => Open(Change(SpaceNotes(), "scores", Scores(1, 0)))).Message
        );
        Assert.Contains(
            "no number",
            Assert
                .Throws<MalformedFileException>(() => Open(Change(SpaceNotes(), "scores", Scores(SpaceTokens.Count, float.NaN))))
                .Message
        );

        static byte[] Scores(int count, float score) =>
            GgufFile.List(
                "tokenizer.ggml.scores",
                GgufFile.Fp32,
                (ulong)count,
                [.. Enumerable.Repeat(BitConverter.GetBytes(score), count)]
            );
    }

    [Fact]
    public void Gguf_KnowsThePatternsOfTheModels()
    {
        foreach (
            (string pattern, string text, int[] tokens) in new[]
            {
                ("gpt-2", " 12'S", new[] { 32, 271, 39, 83 }),
                ("qwen2", "12'S", [49, 50, 39, 83]),
                ("qwen35", "1e\u0301", [49, 195, 169]),
                ("smollm", "12'S", [49, 50, 39, 83]),
                ("hunyuan-dense", "12и\u0306", [271, 256, 204, 134]),
                ("llama-bpe", "12hello", [271, 261]),
            }
        )
            Assert.Equal(tokens, Open(Change(ByteLevelNotes(), "pre", Note("pre", pattern))).Encode(text));
    }

    [Fact]
    public void Gguf_PutsTheTokensAroundThatItSays()
    {
        Dictionary<string, byte[]> notes = ByteLevelNotes();
        Assert.Empty(Open([.. notes.Values]).Before);

        notes["bos_token_id"] = GgufFile.Item("tokenizer.ggml.bos_token_id", ImStart);
        notes["add_bos_token"] = Note("add_bos_token", true);
        notes["add_eos_token"] = Note("add_eos_token", true);
        TextTokenizer tokenizer = Open([.. notes.Values]);
        Assert.Equal([ImStart], tokenizer.Before);
        Assert.Equal([ImEnd], tokenizer.After);

        // Llama 3 begins every text with its token even where the file does not say it.
        notes.Remove("add_bos_token");
        notes["pre"] = Note("pre", "llama-bpe");
        Assert.Equal([ImStart], Open([.. notes.Values]).Before);
    }

    [Fact]
    public void Files_AreNamedWithWhatIsWrong()
    {
        Assert.Throws<FileNotFoundException>(() => Open(new Dictionary<string, byte[]>()));
        Dictionary<string, byte[]> files = VocabularyFiles();
        files.Remove("merges.txt");
        Assert.Contains("merges.txt", Assert.Throws<FileNotFoundException>(() => Open(files)).Message);

        files["merges.txt"] = "x y\n"u8.ToArray();
        Assert.StartsWith("merges.txt: ", Assert.Throws<MalformedFileException>(() => Open(files)).Message);
        files = VocabularyFiles();
        files["vocab.json"] = "{"u8.ToArray();
        Assert.StartsWith("vocab.json: ", Assert.Throws<MalformedFileException>(() => Open(files)).Message);
        files["vocab.txt"] = "[UNK]\n[CLS]\nplay"u8.ToArray();
        Assert.Contains(
            "vocab.txt: The vocabulary has no token '[SEP]'",
            Assert.Throws<MalformedFileException>(() => Open(files)).Message
        );
        files["vocab.txt"] = "a\na"u8.ToArray();
        Assert.Contains("twice", Assert.Throws<MalformedFileException>(() => Open(files)).Message);
    }

    [Fact]
    public void Files_NeedAKnownKindOfModel()
    {
        Dictionary<string, byte[]> files = VocabularyFiles();
        files["tokenizer_config.json"] = """{"tokenizer_class": "WhisperTokenizer"}"""u8.ToArray();
        string message = Assert.Throws<UnsupportedFormatException>(() => Open(files)).Message;
        Assert.Contains("'WhisperTokenizer'", message);

        files.Remove("tokenizer_config.json");
        Assert.Throws<UnsupportedFormatException>(() => Open(files));

        // The older files of RoBERTa name its special tokens nowhere.
        files["config.json"] = """{"model_type": "roberta"}"""u8.ToArray();
        JsonNode vocabulary = JsonNode.Parse(files["vocab.json"])!;
        foreach (
            (string sign, int number) in new[] { ("<s>", 300), ("<pad>", 301), ("</s>", 302), ("<unk>", 303), ("<mask>", 304) }
        )
            vocabulary[sign] = number;
        files["vocab.json"] = Write(vocabulary);
        TextTokenizer tokenizer = Open(files);
        Assert.Equal(
            "300 32 271 302",
            string.Join(' ', tokenizer.Encode(" 12", [], isFramed: true).Select(token => token.Token))
        );
        Assert.Equal([261, 304], tokenizer.Encode("hello <mask>", [Range.All]).Select(token => token.Token));

        vocabulary.AsObject().Remove("<mask>");
        files["vocab.json"] = Write(vocabulary);
        files["added_tokens.json"] = """{"<mask>": 304, "covid": 305}"""u8.ToArray();
        tokenizer = Open(files);
        Assert.Equal([261, 304], tokenizer.Encode("hello <mask>", [Range.All]).Select(token => token.Token));
        Assert.Equal([261, 305], tokenizer.EncodeWithAddedWords("hellocovid").Select(token => token.Token));
        Assert.DoesNotContain(tokenizer.EncodeWithAddedWords("<mask><s>"), token => token.Token >= 300);
    }

    [Fact]
    public void Files_OfACasedModelKeepItsLetters()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["vocab.txt"] = "[UNK]\n[CLS]\n[SEP]\nЙ\nй"u8.ToArray(),
            ["tokenizer_config.json"] = """{"do_lower_case": false}"""u8.ToArray(),
        };
        Assert.Equal([3, 4], Open(files).Encode("Й й"));

        // An accent is a part of a letter only as long as it is kept.
        files["tokenizer_config.json"] = """{"do_lower_case": true, "strip_accents": false}"""u8.ToArray();
        Assert.Equal([4, 4], Open(files).Encode("Й й"));
        files.Remove("tokenizer_config.json");
        Assert.Equal([0, 0], Open(files).Encode("Й й"));
    }

    [Fact]
    public void StripAccents_DropsEveryKindOfMark()
    {
        JsonObject json = Unigram();
        json["normalizer"] = Sequence("normalizers", Part("NFD"), Part("StripAccents"));

        Assert.Equal(Open(Unigram()).Encode("ab a"), Open(json).Encode("a\u093Eb a\u20DD\u0301"));
        Assert.Empty(Open(json).Encode("\u093E"));
    }

    [Fact]
    public void Files_OfBertHaveAddedTokens()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["vocab.txt"] = "[PAD]\n[UNK]\n[CLS]\n[SEP]\n[MASK]\nthe\ntest"u8.ToArray(),
            ["tokenizer_config.json"] =
                """
                {"added_tokens_decoder": {
                  "1": {"content": "[UNK]", "special": true},
                  "7": {"content": "covid19", "normalized": true, "special": false},
                  "8": {"content": "[NAME]", "special": true}}}
                """u8.ToArray(),
        };
        Check();

        files["tokenizer_config.json"] = """{"do_lower_case": true}"""u8.ToArray();
        files["added_tokens.json"] = """{"[NAME]": 8, "covid19": 7}"""u8.ToArray();
        files["special_tokens_map.json"] =
            """{"unk_token": "[UNK]", "additional_special_tokens": [{"content": "[NAME]"}]}"""u8.ToArray();
        Check();

        files["added_tokens.json"] = "[]"u8.ToArray();
        Assert.StartsWith("added_tokens.json: ", Assert.Throws<MalformedFileException>(() => Open(files)).Message);

        void Check()
        {
            TextTokenizer tokenizer = Open(files);
            Assert.Equal(9, tokenizer.VocabularySize);
            Assert.Equal([5, 7, 6], tokenizer.EncodeWithAddedWords("the COVID19 test").Select(token => token.Token));
            Assert.DoesNotContain(tokenizer.EncodeWithAddedWords("[NAME]"), token => token.Token == 8);
            Assert.Equal("covid19", tokenizer.Decode([7, 8]));
        }
    }

    [Fact]
    public void Files_OfQwenHaveAddedTokensInAFileOfTheirOwn()
    {
        Dictionary<string, byte[]> files = VocabularyFiles();
        files["tokenizer_config.json"] = """{"tokenizer_class": "Qwen2Tokenizer", "eos_token": "<|im_end|>"}"""u8.ToArray();
        files["added_tokens.json"] = """{"<|im_start|>": 272, "<|im_end|>": 273, "<think>": 274}"""u8.ToArray();
        files["special_tokens_map.json"] = """{"additional_special_tokens": ["<|im_start|>"]}"""u8.ToArray();

        TextTokenizer tokenizer = Open(files);
        Assert.Equal(Think + 1, tokenizer.VocabularySize);
        Assert.Equal("<think>", tokenizer.Decode([ImStart, Think, ImEnd]));
    }

    private static byte[][] Change(Dictionary<string, byte[]> notes, string key, byte[]? note)
    {
        notes.Remove(key);
        if (note is not null)
            notes[key] = note;
        return [.. notes.Values];
    }

    private static string Refuse<T>(JsonObject json, Action<JsonObject> change)
        where T : Exception
    {
        change(json);
        return Assert.Throws<T>(() => Open(json)).Message;
    }
}
