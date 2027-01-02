using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference;
using Darkraise.Inference.Files;
using Darkraise.Inference.Tokenization;
using Darkraise.IO;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Tokenization;

/// <summary>Writes the files of small tokenizers, one of each kind, in all the forms that a model can have them in.</summary>
internal static class TokenizerFiles
{
    public const string Qwen2Pattern =
        @"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+";

    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // и is "Ð ¸", й is "Ð ¹", the space is Ġ and the end of a line is Ċ.
    public static readonly string[] ByteMerges =
    [
        "Ð ¸",
        "Ð ¹",
        "h e",
        "l l",
        "he ll",
        "hell o",
        "o r",
        "Ġ w",
        "Ġw or",
        "l d",
        "Ġwor ld",
        "Ġ Ġ",
        "Ċ Ċ",
        "| Ċ",
        "' s",
        "1 2",
    ];

    public const int ImStart = 272,
        ImEnd = 273,
        Think = 274;

    /// <summary>The character that stands for each byte in the files of GPT-2, written by its definition.</summary>
    private static readonly string[] Alphabet = CreateAlphabet();

    /// <summary>A token for each byte but the carriage return, by its value, and what the merges give from 256 on.</summary>
    public static Dictionary<string, int> ByteTokens
    {
        get
        {
            Dictionary<string, int> tokens = [];
            for (int value = 0; value < 256; value++)
                tokens.Add(value == '\r' ? "unused" : Alphabet[value], value);
            foreach (string merge in ByteMerges)
                tokens.Add(merge.Replace(" ", ""), tokens.Count);
            return tokens;
        }
    }

    /// <summary>Like Qwen's.</summary>
    public static JsonObject ByteLevel() =>
        new()
        {
            ["added_tokens"] = new JsonArray(
                Added(ImStart, "<|im_start|>"),
                Added(ImEnd, "<|im_end|>"),
                Added(Think, "<think>", isSpecial: false)
            ),
            ["normalizer"] = Part("NFC"),
            ["pre_tokenizer"] = Sequence("pretokenizers", Split(Qwen2Pattern), ByteLevelPart()),
            ["post_processor"] = ByteLevelPart(),
            ["decoder"] = ByteLevelPart(),
            ["model"] = BytePairs(ByteTokens, ByteMerges),
        };

    /// <summary>The files of <see cref="ByteLevel"/> from before <c>tokenizer.json</c>.</summary>
    public static Dictionary<string, byte[]> VocabularyFiles()
    {
        JsonObject added = [];
        foreach (JsonNode? token in ByteLevel()["added_tokens"]!.AsArray())
            added[token!["id"]!.ToString()] = token.DeepClone();
        return new()
        {
            ["vocab.json"] = Write(ByteLevel()["model"]!["vocab"]!),
            ["merges.txt"] = Encoding.UTF8.GetBytes("#version: 0.2\n" + string.Join('\n', ByteMerges) + "\n"),
            ["tokenizer_config.json"] = Write(
                new JsonObject { ["tokenizer_class"] = "Qwen2Tokenizer", ["added_tokens_decoder"] = added }
            ),
        };
    }

    public static readonly string[] SpaceMerges = ["▁ a", "a b", "▁ b", "▁a b", "ab a", "й й"];

    /// <summary>Three signs, a token for each byte, and then pieces.</summary>
    public static Dictionary<string, int> SpaceTokens
    {
        get
        {
            string[] tokens =
            [
                "<unk>",
                "<s>",
                "</s>",
                .. Enumerable.Range(0, 256).Select(value => $"<0x{value:X2}>"),
                .. new[] { "▁", "a", "b", "й", "[INST]" },
                .. SpaceMerges.Select(merge => merge.Replace(" ", "")),
            ];
            return tokens.Select((token, number) => (token, number)).ToDictionary(item => item.token, item => item.number);
        }
    }

    public static int Inst => SpaceTokens["[INST]"];

    /// <summary>Like Mistral's, with the merges in their newer form.</summary>
    public static JsonObject SpaceBytePairs()
    {
        JsonObject model = BytePairs(SpaceTokens, SpaceMerges);
        model["merges"] = new JsonArray([
            .. SpaceMerges.Select(merge => new JsonArray([.. merge.Split(' ').Select(part => (JsonNode)part)])),
        ]);
        model["unk_token"] = "<unk>";
        model["fuse_unk"] = true;
        model["byte_fallback"] = true;
        return new()
        {
            ["added_tokens"] = new JsonArray(Added(0, "<unk>"), Added(1, "<s>"), Added(2, "</s>"), Added(Inst, "[INST]")),
            ["normalizer"] = Sequence(
                "normalizers",
                Part("Prepend", ("prepend", "▁")),
                Part("Replace", ("pattern", Plainly(" ")), ("content", "▁"))
            ),
            ["pre_tokenizer"] = null,
            ["post_processor"] = Template("<s>", 1),
            ["decoder"] = Sequence(
                "decoders",
                Part("Replace", ("pattern", Plainly("▁")), ("content", " ")),
                Part("ByteFallback"),
                Part("Fuse"),
                Part("Strip", ("content", " "), ("start", 1), ("stop", 0))
            ),
            ["model"] = model,
        };
    }

    /// <summary>The tokens that Gemma's vocabulary has beside its ordinary ones. The last seven are pieces of plain text.</summary>
    private static readonly string[] GemmaSigns =
    [
        "<pad>",
        "<eos>",
        "<bos>",
        "<unk>",
        "<mask>",
        "[multimodal]",
        "<unused5>",
        "<start_of_turn>",
        "\n",
        "\n\n",
        "\n\n\n",
        "▁▁",
        "▁▁▁",
        "\t",
        "<table>",
    ];

    private static readonly string[] GemmaMerges = ["▁ a", "a b", "▁a b"];

    private static string[] GemmaTokens =>
        [
            .. GemmaSigns,
            .. Enumerable.Range(0, 256).Select(value => $"<0x{value:X2}>"),
            .. new[] { "▁", "a", "b" },
            .. GemmaMerges.Select(merge => merge.Replace(" ", "")),
        ];

    /// <summary>The tokens of <see cref="GemmaPairs"/>.</summary>
    public static int GemmaCount => GemmaTokens.Length;

    /// <summary>Like Gemma's, whose splitter looks for spaces that are no longer there.</summary>
    public static JsonObject GemmaPairs()
    {
        JsonObject model = BytePairs(
            GemmaTokens.Select((token, number) => (token, number)).ToDictionary(item => item.token, item => item.number),
            GemmaMerges
        );
        model["unk_token"] = "<unk>";
        model["fuse_unk"] = true;
        model["byte_fallback"] = true;
        return new()
        {
            ["added_tokens"] = new JsonArray([
                .. GemmaSigns.Select((text, number) => Added(number, text, isSpecial: number < 4 || text == "<start_of_turn>")),
            ]),
            ["normalizer"] = Part("Replace", ("pattern", Plainly(" ")), ("content", "▁")),
            ["pre_tokenizer"] = Part("Split", ("pattern", Plainly(" ")), ("behavior", "MergedWithPrevious"), ("invert", false)),
            ["post_processor"] = Template("<bos>", 2),
            ["decoder"] = Sequence(
                "decoders",
                Part("Replace", ("pattern", Plainly("▁")), ("content", " ")),
                Part("ByteFallback"),
                Part("Fuse")
            ),
            ["model"] = model,
        };
    }

    /// <summary>The notes of a GGUF file for <see cref="GemmaPairs"/>, which write spaces as they are in such signs.</summary>
    public static byte[][] GemmaNotes()
    {
        string[] tokens = GemmaTokens;
        int firstMerge = tokens.Length - GemmaMerges.Length;
        return
        [
            GgufFile.Item("general.architecture", "gemma3"),
            Note("model", "llama"),
            Note("add_space_prefix", false),
            Notes("tokens", [.. tokens.Select((token, number) => number < 15 ? token.Replace('▁', ' ') : token)]),
            GgufFile.List(
                "tokenizer.ggml.scores",
                GgufFile.Fp32,
                (ulong)tokens.Length,
                [.. tokens.Select((_, number) => BitConverter.GetBytes(number < firstMerge ? 0f : firstMerge - 1 - number))]
            ),
            Notes(
                "token_type",
                [
                    .. tokens.Select(
                        (token, number) =>
                            number >= 8 && number < 15 || token == "[multimodal]" ? 4
                            : number < 8 ? 3
                            : number < 271 ? 6
                            : 1
                    ),
                ]
            ),
            GgufFile.Item("tokenizer.ggml.bos_token_id", 2),
            GgufFile.Item("tokenizer.ggml.unknown_token_id", 3),
        ];
    }

    /// <summary>Like that of XLM-R.</summary>
    public static JsonObject Unigram() =>
        new()
        {
            ["added_tokens"] = new JsonArray(
                Added(0, "<s>"),
                Added(1, "<pad>"),
                Added(2, "</s>"),
                Added(3, "<unk>"),
                Added(14, "<mask>", takesSpaceBefore: true)
            ),
            ["normalizer"] = Sequence(
                "normalizers",
                Part("Precompiled", ("precompiled_charsmap", Convert.ToBase64String(SentencePieceFile.CharacterMap))),
                Part("Replace", ("pattern", new JsonObject { ["Regex"] = " {2,}" }), ("content", " "))
            ),
            ["pre_tokenizer"] = Metaspace(),
            ["post_processor"] = Template("<s>", 0, "</s>", 2),
            ["decoder"] = Metaspace(),
            ["model"] = new JsonObject
            {
                ["type"] = "Unigram",
                ["unk_id"] = 3,
                ["vocab"] = new JsonArray(
                    Scored("<s>", 0),
                    Scored("<pad>", 0),
                    Scored("</s>", 0),
                    Scored("<unk>", 0),
                    Scored("▁", -3),
                    Scored("a", -2),
                    Scored("b", -2.5),
                    Scored("ab", -4),
                    Scored("▁ab", -6),
                    Scored("aba", -6.5),
                    Scored("bb", -5),
                    Scored("z", -3),
                    Scored("q", -3),
                    Scored("й", -4)
                ),
            },
        };

    public static readonly string[] Words =
    [
        "[PAD]",
        "[UNK]",
        "[CLS]",
        "[SEP]",
        "[MASK]",
        "play",
        "##ing",
        "##s",
        "+",
        ",",
        ".",
        "и",
        "##и",
        "strasse",
        "中",
        "e",
        "don",
        "'",
        "t",
    ];

    /// <summary>Like that of an uncased BERT.</summary>
    public static JsonObject WordPieces() =>
        new()
        {
            ["added_tokens"] = new JsonArray([.. Words[..5].Select((word, number) => Added(number, word))]),
            ["normalizer"] = Part(
                "BertNormalizer",
                ("clean_text", true),
                ("handle_chinese_chars", true),
                ("strip_accents", null),
                ("lowercase", true)
            ),
            ["pre_tokenizer"] = Part("BertPreTokenizer"),
            ["post_processor"] = Part("BertProcessing", ("sep", new JsonArray("[SEP]", 3)), ("cls", new JsonArray("[CLS]", 2))),
            ["decoder"] = Part("WordPiece", ("prefix", "##"), ("cleanup", true)),
            ["model"] = new JsonObject
            {
                ["type"] = "WordPiece",
                ["unk_token"] = "[UNK]",
                ["continuing_subword_prefix"] = "##",
                ["max_input_chars_per_word"] = 12,
                ["vocab"] = Numbers(Words.Select((word, number) => (word, number))),
            },
        };

    public static byte[] Write(JsonNode json) => Encoding.UTF8.GetBytes(json.ToJsonString(Plain));

    public static TextTokenizer Open(
        JsonObject json,
        InferenceLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Open(new Dictionary<string, byte[]> { ["tokenizer.json"] = Write(json) }, limits, cancellationToken);

    public static TextTokenizer Open(
        IReadOnlyDictionary<string, byte[]> files,
        InferenceLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => TextTokenizer.Open(files.GetValueOrDefault, limits ?? InferenceLimits.Default, cancellationToken);

    public static TextTokenizer Open(
        byte[][] notes,
        InferenceLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, GgufFile.Write(notes));
            using MappedFile file = MappedFile.Open(path);
            using GgufContainer model = new([file], InferenceLimits.Default, default);
            return TextTokenizer.Open(model.Metadata, limits ?? InferenceLimits.Default, cancellationToken);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The notes of a GGUF file for <see cref="ByteLevel"/>.</summary>
    public static Dictionary<string, byte[]> ByteLevelNotes()
    {
        string[] tokens = new string[Think + 1];
        int[] types = [.. Enumerable.Repeat(5, tokens.Length)];
        for (int i = 0; i < tokens.Length; i++)
            tokens[i] = $"[PAD{i}]";
        foreach ((string token, int number) in ByteTokens)
            (tokens[number], types[number]) = (token, 1);
        foreach (
            (string token, int number, int type) in new[]
            {
                ("<|im_start|>", ImStart, 3),
                ("<|im_end|>", ImEnd, 3),
                ("<think>", Think, 4),
            }
        )
            (tokens[number], types[number]) = (token, type);
        return new()
        {
            ["model"] = Note("model", "gpt2"),
            ["pre"] = Note("pre", "qwen2"),
            ["tokens"] = Notes("tokens", tokens),
            ["token_type"] = Notes("token_type", types),
            ["merges"] = Notes("merges", ByteMerges),
            ["eos_token_id"] = GgufFile.Item("tokenizer.ggml.eos_token_id", ImEnd),
        };
    }

    /// <summary>The notes of a GGUF file for <see cref="SpaceBytePairs"/>.</summary>
    public static Dictionary<string, byte[]> SpaceNotes()
    {
        string[] tokens = [.. SpaceTokens.Keys];
        int firstMerge = SpaceTokens[SpaceMerges[0].Replace(" ", "")];
        return new()
        {
            ["model"] = Note("model", "llama"),
            ["tokens"] = Notes("tokens", tokens),
            ["scores"] = GgufFile.List(
                "tokenizer.ggml.scores",
                GgufFile.Fp32,
                (ulong)tokens.Length,
                [.. tokens.Select((_, number) => BitConverter.GetBytes(number < firstMerge ? 0f : firstMerge - 1 - number))]
            ),
            ["token_type"] = Notes(
                "token_type",
                [
                    .. tokens.Select(
                        (token, number) =>
                            number == 0 ? 2
                            : number < 3 || token == "[INST]" ? 3
                            : number < 259 ? 6
                            : 1
                    ),
                ]
            ),
            ["bos_token_id"] = GgufFile.Item("tokenizer.ggml.bos_token_id", 1),
            ["eos_token_id"] = GgufFile.Item("tokenizer.ggml.eos_token_id", 2),
            ["unknown_token_id"] = GgufFile.Item("tokenizer.ggml.unknown_token_id", 0),
        };
    }

    public static byte[] Note(string key, string value) => GgufFile.Item("tokenizer.ggml." + key, value);

    public static byte[] Note(string key, bool value) =>
        GgufFile.Item("tokenizer.ggml." + key, GgufFile.Bool, [value ? (byte)1 : (byte)0]);

    public static byte[] Notes(string key, params string[] values) =>
        GgufFile.List("tokenizer.ggml." + key, GgufFile.Str, (ulong)values.Length, [.. values.Select(GgufFile.Name)]);

    public static byte[] Notes(string key, params int[] values) =>
        GgufFile.List("tokenizer.ggml." + key, GgufFile.I32, (ulong)values.Length, [.. values.Select(BitConverter.GetBytes)]);

    public static JsonObject Part(string type, params (string Name, JsonNode? Value)[] settings)
    {
        JsonObject part = new() { ["type"] = type };
        foreach ((string name, JsonNode? value) in settings)
            part[name] = value;
        return part;
    }

    public static JsonObject Sequence(string name, params JsonNode[] parts) => Part("Sequence", (name, new JsonArray(parts)));

    public static JsonObject Split(string pattern) =>
        Part("Split", ("pattern", new JsonObject { ["Regex"] = pattern }), ("behavior", "Isolated"), ("invert", false));

    public static JsonObject ByteLevelPart(bool addsSpace = false, bool usesPattern = false) =>
        Part("ByteLevel", ("add_prefix_space", addsSpace), ("trim_offsets", false), ("use_regex", usesPattern));

    public static JsonObject Metaspace(string scheme = "always", bool splits = true) =>
        Part("Metaspace", ("replacement", "▁"), ("prepend_scheme", scheme), ("split", splits));

    public static JsonObject Plainly(string text) => new() { ["String"] = text };

    public static JsonObject Added(
        int number,
        string text,
        bool isSpecial = true,
        bool takesSpaceBefore = false,
        bool isNormalized = false
    ) =>
        new()
        {
            ["id"] = number,
            ["content"] = text,
            ["single_word"] = false,
            ["lstrip"] = takesSpaceBefore,
            ["rstrip"] = false,
            ["normalized"] = isNormalized,
            ["special"] = isSpecial,
        };

    public static JsonObject Numbers(IEnumerable<(string Text, int Number)> tokens)
    {
        JsonObject numbers = [];
        foreach ((string text, int number) in tokens)
            numbers[text] = number;
        return numbers;
    }

    private static JsonObject BytePairs(Dictionary<string, int> tokens, string[] merges) =>
        new()
        {
            ["type"] = "BPE",
            ["dropout"] = null,
            ["unk_token"] = null,
            ["continuing_subword_prefix"] = null,
            ["end_of_word_suffix"] = null,
            ["fuse_unk"] = false,
            ["byte_fallback"] = false,
            ["ignore_merges"] = false,
            ["vocab"] = Numbers(tokens.Select(token => (token.Key, token.Value))),
            ["merges"] = new JsonArray([.. merges.Select(merge => (JsonNode)merge)]),
        };

    /// <summary>Adds to a list. The list's own method with the type of the item would need reflection.</summary>
    public static void Append(JsonNode list, JsonNode item) => list.AsArray().Add(item);

    private static JsonArray Scored(string text, double score) => new(text, score);

    private static JsonObject Template(string before, int first, string? after = null, int last = 0)
    {
        JsonArray single = new(Sign("SpecialToken", before), Sign("Sequence", "A"));
        JsonObject tokens = new() { [before] = Numbered(before, first) };
        if (after is not null)
        {
            Append(single, Sign("SpecialToken", after));
            tokens[after] = Numbered(after, last);
        }

        return Part("TemplateProcessing", ("single", single), ("pair", single.DeepClone()), ("special_tokens", tokens));

        static JsonObject Sign(string kind, string id) =>
            new()
            {
                [kind] = new JsonObject { ["id"] = id, ["type_id"] = 0 },
            };

        static JsonObject Numbered(string text, int number) =>
            new()
            {
                ["id"] = text,
                ["ids"] = new JsonArray(number),
                ["tokens"] = new JsonArray(text),
            };
    }

    private static string[] CreateAlphabet()
    {
        string[] alphabet = new string[256];
        int next = 256;
        for (int value = 0; value < 256; value++)
        {
            bool isPrintable = value is (>= '!' and <= '~') or (>= 0xA1 and <= 0xAC) or >= 0xAE;
            alphabet[value] = ((char)(isPrintable ? value : next++)).ToString();
        }

        return alphabet;
    }
}
