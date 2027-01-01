using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Tokenization;

/// <summary>
/// Reads the files of a tokenizer from before <c>tokenizer.json</c>: the <c>vocab.txt</c> of BERT, or <c>vocab.json</c> with
/// <c>merges.txt</c>. They do not say how a text is cut; that is known by the class of the tokenizer or the kind of the model.
/// </summary>
internal static class VocabularyFiles
{
    private const string ListFile = "vocab.txt";
    private const string NumbersFile = "vocab.json";
    private const string MergesFile = "merges.txt";
    private const string SettingsFile = "tokenizer_config.json";
    private const string AddedTokens = "added_tokens_decoder";
    private const string AddedFile = "added_tokens.json";
    private const string SignsFile = "special_tokens_map.json";
    private const string ModelFile = "config.json";

    private enum Kind
    {
        Gpt2,
        Roberta,
        Qwen,
    }

    /// <exception cref="FileFormatException">A file is damaged, over a limit, or needs what is not supported.</exception>
    /// <exception cref="FileNotFoundException">There are no such files.</exception>
    internal static TokenizerParts Read(Func<string, byte[]?> read, InferenceLimits limits, CancellationToken cancellationToken)
    {
        TokenVocabulary vocabulary = new(limits, cancellationToken);
        if (read(ListFile) is { } list)
        {
            TokenizerFile.Named(ListFile, () => ReadList(list, vocabulary));
            JsonElement words = TokenizerFile.Named(SettingsFile, () => ReadObject(read(SettingsFile)));
            ReadAddedTokens(read, words, [], vocabulary);
            return TokenizerFile.Named(SettingsFile, () => CreateWordPieces(words, vocabulary));
        }

        byte[] numbers = read(NumbersFile)
            ?? throw new FileNotFoundException(
                $"The model has no {TokenizerJson.FileName}, {ListFile} or {NumbersFile}.",
                TokenizerJson.FileName
            );
        byte[] lines = read(MergesFile) ?? throw new FileNotFoundException($"The model has no {MergesFile}.", MergesFile);
        TokenizerFile.Named(NumbersFile, () => TokenizerFile.ReadNumbers(numbers, vocabulary.Add));
        JsonElement model = TokenizerFile.Named(ModelFile, () => ReadObject(read(ModelFile)));
        (JsonElement settings, Kind kind, bool addsSpace) = TokenizerFile.Named(SettingsFile, () =>
        {
            JsonElement found = ReadObject(read(SettingsFile));
            return (
                found,
                KindOf(Text(found, "tokenizer_class") ?? Text(model, "model_type")),
                Flag(found, "add_prefix_space") ?? false
            );
        });
        string[] signs = kind switch
        {
            Kind.Gpt2 => ["<|endoftext|>"],
            Kind.Roberta => ["<s>", "<pad>", "</s>", "<unk>", "<mask>"],
            _ => [],
        };
        ReadAddedTokens(read, settings, signs, vocabulary);
        if (!settings.TryGetProperty(AddedTokens, out _))
            TokenizerFile.Named(SettingsFile, () => AddSigns(signs, vocabulary));
        MergeTable merges = new(vocabulary, limits);
        TokenizerFile.Named(MergesFile, () => ReadMerges(lines, merges));
        PatternSplitter pattern = new(kind == Kind.Qwen ? WordPatterns.Qwen2 : WordPatterns.Gpt2);
        return new TokenizerParts
        {
            Special = vocabulary.Special,
            Normalizers = kind == Kind.Qwen ? [new CanonicalNormalizer(composes: true)] : [],
            Splitters = addsSpace ? [new LeadingSpaceSplitter(), pattern] : [pattern],
            Model = new BytePairModel(new BytePairVocabulary { Bytes = vocabulary.NumbersOfBytes(), Merges = merges.Merges }),
            Before = kind == Kind.Roberta ? [vocabulary.Required("<s>")] : [],
            After = kind == Kind.Roberta ? [vocabulary.Required("</s>")] : [],
            Texts = vocabulary.Texts(text => ByteAlphabet.Read(text) ?? TokenVocabulary.Utf8(text), TokenVocabulary.Utf8),
        };
    }

    private static void ReadList(byte[] file, TokenVocabulary vocabulary)
    {
        int token = 0;
        foreach (string line in ReadLines(file))
            vocabulary.Add(line, token++);
        foreach (string sign in new[] { "[PAD]", "[UNK]", "[CLS]", "[SEP]", "[MASK]" })
        {
            if (sign is not ("[PAD]" or "[MASK]") || vocabulary.Has(sign))
                vocabulary.Add(new SpecialToken(sign, vocabulary.Required(sign), IsControl: true));
        }
    }

    private static TokenizerParts CreateWordPieces(JsonElement settings, TokenVocabulary vocabulary)
    {
        List<TextNormalizer> normalizers = [];
        TokenizerJson.AddBertNormalizer(
            normalizers,
            cleans: true,
            Flag(settings, "tokenize_chinese_chars") ?? true,
            Flag(settings, "strip_accents"),
            Flag(settings, "do_lower_case") ?? true
        );
        return new TokenizerParts
        {
            Special = vocabulary.Special,
            Normalizers = normalizers,
            Splitters = [new SpaceSplitter(isolatesPunctuation: true)],
            Model = TokenizerJson.CreateWordPiece(
                vocabulary,
                TokenizerJson.ContinuationSign,
                "[UNK]",
                TokenizerJson.LongestBertWord
            ),
            Before = [vocabulary.Required("[CLS]")],
            After = [vocabulary.Required("[SEP]")],
            Texts = TokenizerJson.WordPieceTexts(vocabulary, TokenizerJson.ContinuationSign, joinsPunctuation: true),
            LeadingSpaces = LeadingSpaces.OneIsDropped,
        };
    }

    private static Kind KindOf(string? name) =>
        name switch
        {
            "GPT2Tokenizer" or "GPT2TokenizerFast" or "gpt2" => Kind.Gpt2,
            "RobertaTokenizer" or "RobertaTokenizerFast" or "roberta" => Kind.Roberta,
            "Qwen2Tokenizer" or "Qwen2TokenizerFast" or "qwen2" or "qwen3" => Kind.Qwen,
            _ => throw new UnsupportedFormatException(
                $"How a text is cut for {NumbersFile} is known for GPT-2, RoBERTa and Qwen, and not for {FileCursor.Quote(name ?? "null")}."
            ),
        };

    /// <summary>Reads the tokens that were added to the vocabulary: from the settings, or else from a file of their own.</summary>
    private static void ReadAddedTokens(
        Func<string, byte[]?> read,
        JsonElement settings,
        string[] known,
        TokenVocabulary vocabulary
    )
    {
        if (settings.TryGetProperty(AddedTokens, out JsonElement added))
        {
            TokenizerFile.Named(SettingsFile, () =>
            {
                foreach (JsonProperty item in added.EnumerateObject())
                {
                    if (!int.TryParse(item.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int token))
                        throw new MalformedFileException($"The special token {FileCursor.Quote(item.Name)} has no number.");
                    if (!vocabulary.IsSpecial(item.Value.GetProperty("content").GetString() ?? "", token))
                        TokenizerJson.AddSpecialToken(vocabulary, item.Value, token);
                }
            });
        }
        else if (read(AddedFile) is { } file)
        {
            // This file does not say which of its tokens steer the model.
            HashSet<string> signs = new(known, StringComparer.Ordinal);
            TokenizerFile.Named(SettingsFile, () => FindSigns(settings, signs));
            TokenizerFile.Named(SignsFile, () => FindSigns(ReadObject(read(SignsFile)), signs));
            TokenizerFile.Named(AddedFile, () =>
                TokenizerFile.ReadNumbers(file, (text, token) =>
                {
                    if (!vocabulary.IsSpecial(text, token))
                        vocabulary.Add(
                            signs.Contains(text)
                                ? Sign(text, token)
                                : new SpecialToken(text, token, IsControl: false) { IsWord = true, IsNormalized = true }
                        );
                })
            );
        }
    }

    private static void FindSigns(JsonElement settings, HashSet<string> signs)
    {
        foreach (JsonProperty item in settings.EnumerateObject())
        {
            if (item.Name == "additional_special_tokens" && item.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement sign in item.Value.EnumerateArray())
                    Add(sign);
            }
            else if (item.Name.EndsWith("_token", StringComparison.Ordinal))
                Add(item.Value);
        }

        void Add(JsonElement sign)
        {
            if (sign.ValueKind == JsonValueKind.Object && sign.TryGetProperty("content", out JsonElement content))
                sign = content;
            if (sign.ValueKind == JsonValueKind.String)
                signs.Add(sign.GetString()!);
        }
    }

    /// <summary>Adds the special tokens that files without a list of them leave to the class of the tokenizer.</summary>
    private static void AddSigns(string[] signs, TokenVocabulary vocabulary)
    {
        foreach (string sign in signs)
        {
            int token = vocabulary.Required(sign);
            if (!vocabulary.IsSpecial(sign, token))
                vocabulary.Add(Sign(sign, token));
        }

        if (vocabulary.Special.Count == 0)
            throw new MalformedFileException("The file names no special tokens.");
    }

    private static SpecialToken Sign(string text, int token) =>
        new(text, token, IsControl: true) { TakesSpaceBefore = text == "<mask>" };

    private static void ReadMerges(byte[] file, MergeTable merges)
    {
        bool isFirst = true;
        foreach (string line in ReadLines(file))
        {
            if (line.Length > 0 && !(isFirst && line.StartsWith("#version", StringComparison.Ordinal)))
                merges.Add(line);
            isFirst = false;
        }
    }

    private static IEnumerable<string> ReadLines(byte[] file)
    {
        for (int start = 0; start < file.Length; )
        {
            int length = file.AsSpan(start).IndexOf((byte)'\n');
            int end = length < 0 ? file.Length : start + length;
            int next = end + 1;
            if (end > start && file[end - 1] == '\r')
                end--;
            yield return Encoding.UTF8.GetString(file, start, end - start);
            start = next;
        }
    }

    private static JsonElement ReadObject(byte[]? file)
    {
        using JsonDocument document = JsonDocument.Parse(file ?? "{}"u8.ToArray());
        TokenizerFile.Expect(document.RootElement.ValueKind == JsonValueKind.Object, "an object");
        return document.RootElement.Clone();
    }

    private static string? Text(JsonElement settings, string name) =>
        settings.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;

    private static bool? Flag(JsonElement settings, string name) =>
        settings.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value.GetBoolean() : null;
}
