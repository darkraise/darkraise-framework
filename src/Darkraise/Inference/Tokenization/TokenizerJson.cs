using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Files;
using Darkraise.IO;

namespace Darkraise.Inference.Tokenization;

/// <summary>
/// Reads the file <c>tokenizer.json</c> of the library <c>tokenizers</c>. Its parts are chosen by their names; one that is not
/// known is refused with its name, because a tokenizer that only comes close makes a model worse without a sign of it.
/// </summary>
internal sealed class TokenizerJson
{
    internal const string FileName = "tokenizer.json";

    private const int LongestReplacement = 256;

    private readonly InferenceLimits _limits;
    private readonly CancellationToken _cancellationToken;
    private readonly TokenVocabulary _vocabulary;
    private readonly List<TextNormalizer> _normalizers = [];
    private readonly List<WordSplitter> _splitters = [];
    private readonly List<int> _before = [];
    private readonly List<int> _after = [];
    private readonly Dictionary<string, double> _scores = new(StringComparer.Ordinal);
    private bool _writesBytes;
    private bool _isGemma;

    private TokenizerJson(InferenceLimits limits, CancellationToken cancellationToken)
    {
        _limits = limits;
        _cancellationToken = cancellationToken;
        _vocabulary = new TokenVocabulary(limits, cancellationToken);
    }

    /// <summary>Reads the file.</summary>
    /// <exception cref="FileFormatException">The file is damaged, over a limit, or needs what is not supported.</exception>
    internal static TokenizerParts Read(ReadOnlyMemory<byte> file, InferenceLimits limits, CancellationToken cancellationToken)
    {
        Dictionary<string, ReadOnlyMemory<byte>> parts = Split(file);
        // Without a type it is still told apart by what only one kind has.
        Dictionary<string, ReadOnlyMemory<byte>> model = parts.TryGetValue("model", out ReadOnlyMemory<byte> json)
            ? Split(json)
            : throw new MalformedFileException("The file has no model.");
        string type =
            model.TryGetValue("type", out json) ? Parse(json).GetString() ?? ""
            : model.ContainsKey("merges") ? "BPE"
            : model.ContainsKey("unk_id") ? "Unigram"
            : "WordPiece";
        return new TokenizerJson(limits, cancellationToken).Read(parts, model, type);
    }

    private TokenizerParts Read(
        Dictionary<string, ReadOnlyMemory<byte>> parts,
        Dictionary<string, ReadOnlyMemory<byte>> model,
        string type
    )
    {
        if (!model.TryGetValue("vocab", out ReadOnlyMemory<byte> tokens))
            throw new MalformedFileException("The model has no vocabulary.");
        if (type == "Unigram")
            ReadScoredTokens(tokens.Span);
        else
            TokenizerFile.ReadNumbers(tokens.Span, _vocabulary.Add);

        foreach (JsonElement token in Part("added_tokens") is { } list ? list.EnumerateArray() : default)
            AddSpecialToken(_vocabulary, token, token.GetProperty("id").GetInt32());
        ReadNormalizer(Part("normalizer"));
        ReadSplitter(Part("pre_tokenizer"));
        ReadFrame(Part("post_processor"));
        Settings settings = new(model);
        TokenModel cutter = type switch
        {
            "BPE" => ReadBytePairs(settings, model),
            "Unigram" => ReadUnigram(settings),
            "WordPiece" => ReadWordPiece(settings),
            _ => throw Unsupported("model", type),
        };
        (byte[]?[] texts, LeadingSpaces leading) = ReadDecoder(Part("decoder"));
        foreach (int token in _before.Concat(_after))
        {
            if ((uint)token >= (uint)texts.Length)
                throw new MalformedFileException($"The post_processor names the token {token}, which there is not.");
        }

        return new TokenizerParts
        {
            Special = _isGemma ? ContentTokens.Mark(_vocabulary.Special) : _vocabulary.Special,
            Normalizers = _normalizers,
            Splitters = _splitters,
            Model = cutter,
            Before = _before,
            After = _after,
            Texts = texts,
            LeadingSpaces = leading,
        };

        JsonElement? Part(string name) =>
            parts.TryGetValue(name, out ReadOnlyMemory<byte> json) && Parse(json) is { ValueKind: not JsonValueKind.Null } part
                ? part
                : null;
    }

    /// <summary>The values of an object as they are written. The lists with every token are too large for a document.</summary>
    private static Dictionary<string, ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> json)
    {
        Dictionary<string, ReadOnlyMemory<byte>> parts = new(StringComparer.Ordinal);
        Utf8JsonReader reader = new(json.Span);
        TokenizerFile.Expect(reader.Read() && reader.TokenType == JsonTokenType.StartObject, "an object");
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string name = reader.GetString()!;
            reader.Read();
            int start = (int)reader.TokenStartIndex;
            reader.Skip();
            if (!parts.TryAdd(name, json[start..(int)reader.BytesConsumed]))
                throw new MalformedFileException($"The part {FileCursor.Quote(name)} is there twice.");
        }

        TokenizerFile.ExpectEnd(ref reader);
        return parts;
    }

    private static JsonElement Parse(ReadOnlyMemory<byte> json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private void ReadScoredTokens(ReadOnlySpan<byte> json)
    {
        const string wanted = "a list of tokens and their scores";
        Utf8JsonReader reader = new(json);
        TokenizerFile.Expect(reader.Read() && reader.TokenType == JsonTokenType.StartArray, wanted);
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            TokenizerFile.Expect(reader.Read() && reader.TokenType == JsonTokenType.String, wanted);
            string text = reader.GetString()!;
            double score = 0;
            TokenizerFile.Expect(
                reader.Read()
                    && reader.TokenType == JsonTokenType.Number
                    && reader.TryGetDouble(out score)
                    && double.IsFinite(score)
                    && reader.Read()
                    && reader.TokenType == JsonTokenType.EndArray,
                wanted
            );
            _vocabulary.Add(text, _scores.Count);
            _scores.Add(text, score);
        }

        TokenizerFile.Expect(reader.TokenType == JsonTokenType.EndArray, wanted);
        TokenizerFile.ExpectEnd(ref reader);
    }

    /// <summary>Adds a token by its description, which other files write in the same way.</summary>
    internal static void AddSpecialToken(TokenVocabulary vocabulary, JsonElement token, int number)
    {
        string text = Text(token, "content");
        bool isSpecial = Flag(token, "special", false);
        if (Flag(token, "single_word", false))
            throw new UnsupportedFormatException(
                $"The special token {FileCursor.Quote(text)} uses single_word, which is not supported."
            );
        vocabulary.Add(
            new SpecialToken(text, number, isSpecial)
            {
                TakesSpaceBefore = Flag(token, "lstrip", false),
                TakesSpaceAfter = Flag(token, "rstrip", false),
                IsWord = !isSpecial,
                IsNormalized = Flag(token, "normalized", !isSpecial),
            }
        );
    }

    // ---- the text before it is cut

    private void ReadNormalizer(JsonElement? part)
    {
        if (part is not { } normalizer)
            return;
        switch (TypeOf(normalizer))
        {
            case "Sequence":
                foreach (JsonElement item in normalizer.GetProperty("normalizers").EnumerateArray())
                    ReadNormalizer(item);
                break;
            case "NFC":
                _normalizers.Add(new CanonicalNormalizer(composes: true));
                break;
            case "NFD":
                _normalizers.Add(new CanonicalNormalizer(composes: false));
                break;
            case "Lowercase":
                _normalizers.Add(new LowercaseNormalizer());
                break;
            case "StripAccents":
                _normalizers.Add(new MarkRemover(removesAll: true));
                break;
            case "Prepend":
                _normalizers.Add(new PrefixNormalizer(Short(Text(normalizer, "prepend"))));
                break;
            case "Strip":
                _normalizers.Add(
                    new TrimmingNormalizer(Flag(normalizer, "strip_left", false), Flag(normalizer, "strip_right", false))
                );
                break;
            case "Replace":
                JsonElement pattern = normalizer.GetProperty("pattern");
                string content = Short(Text(normalizer, "content"));
                if (pattern.TryGetProperty("String", out JsonElement text) && text.GetString() is { Length: > 0 } plain)
                    _normalizers.Add(new ReplacingNormalizer(Short(plain), content));
                else if (pattern.TryGetProperty("Regex", out JsonElement regex) && regex.GetString() == " {2,}")
                    _normalizers.Add(new ReplacingNormalizer(" ", content, replacesRuns: true));
                else
                    throw Unsupported("pattern of Replace", pattern.GetRawText());
                break;
            case "BertNormalizer":
                AddBertNormalizer(
                    _normalizers,
                    Flag(normalizer, "clean_text", true),
                    Flag(normalizer, "handle_chinese_chars", true),
                    normalizer.TryGetProperty("strip_accents", out JsonElement strips) && strips.ValueKind != JsonValueKind.Null
                        ? strips.GetBoolean()
                        : null,
                    Flag(normalizer, "lowercase", true)
                );
                break;
            case "Precompiled":
                byte[] map = normalizer.GetProperty("precompiled_charsmap").GetBytesFromBase64();
                if (map.Length > 0)
                    _normalizers.Add(new CharacterMapNormalizer(CharacterMap.Read(map)));
                break;
            case var type:
                throw Unsupported("normalizer", type);
        }
    }

    /// <param name="normalizers">Gets the parts of the normalizer of BERT.</param>
    /// <param name="cleans">Whether characters that cannot be seen are dropped.</param>
    /// <param name="isolatesIdeographs">Whether each ideograph is a word.</param>
    /// <param name="stripsAccents">Whether accents are dropped; null when they are for small letters alone.</param>
    /// <param name="lowercases">Whether everything is written in small letters.</param>
    internal static void AddBertNormalizer(
        List<TextNormalizer> normalizers,
        bool cleans,
        bool isolatesIdeographs,
        bool? stripsAccents,
        bool lowercases
    )
    {
        normalizers.Add(new BertNormalizer(cleans, isolatesIdeographs));
        if (stripsAccents ?? lowercases)
            normalizers.AddRange([new CanonicalNormalizer(composes: false), new MarkRemover()]);
        if (lowercases)
            normalizers.Add(new LowercaseNormalizer());
    }

    private void ReadSplitter(JsonElement? part)
    {
        if (part is not { } splitter)
            return;
        string type = TypeOf(splitter);
        if (_writesBytes)
            throw Unsupported("pre_tokenizer behind ByteLevel", type);
        switch (type)
        {
            case "Sequence":
                foreach (JsonElement item in splitter.GetProperty("pretokenizers").EnumerateArray())
                    ReadSplitter(item);
                break;
            case "Split":
                string behavior = Text(splitter, "behavior");
                JsonElement pattern = splitter.GetProperty("pattern");
                if (
                    behavior == "MergedWithPrevious"
                    && !Flag(splitter, "invert", false)
                    && pattern.TryGetProperty("String", out JsonElement space)
                    && space.GetString() == " "
                    && _normalizers is [.., ReplacingNormalizer { RemovesSpaces: true }]
                )
                {
                    // The files of Gemma alone have it, and it finds no space to cut at.
                    _isGemma = true;
                    break;
                }

                if (behavior != "Isolated" || Flag(splitter, "invert", false))
                    throw Unsupported("behavior of Split", behavior);
                _splitters.Add(
                    pattern.TryGetProperty("Regex", out JsonElement regex)
                    && regex.GetString() is { } text
                    && WordPatterns.Find(text) is { } known
                        ? new PatternSplitter(known)
                        : throw Unsupported("pattern of Split", pattern.GetRawText())
                );
                break;
            case "Digits":
                _splitters.Add(
                    new PatternSplitter(WordPatterns.Numbers(Flag(splitter, "individual_digits", false) ? 1 : int.MaxValue))
                );
                break;
            case "ByteLevel":
                _writesBytes = true;
                if (Flag(splitter, "add_prefix_space", true))
                    _splitters.Add(new LeadingSpaceSplitter());
                if (Flag(splitter, "use_regex", true))
                    _splitters.Add(new PatternSplitter(WordPatterns.Gpt2));
                break;
            case "BertPreTokenizer":
                _splitters.Add(new SpaceSplitter(isolatesPunctuation: true));
                break;
            case "WhitespaceSplit":
                _splitters.Add(new SpaceSplitter(isolatesPunctuation: false));
                break;
            case "Metaspace":
                _splitters.Add(new SpaceSignSplitter(ReadLeadingSign(splitter), Flag(splitter, "split", true)));
                break;
            default:
                throw Unsupported("pre_tokenizer", type);
        }
    }

    private static LeadingSign ReadLeadingSign(JsonElement part)
    {
        if (Text(part, "replacement") is not "▁" and var sign)
            throw Unsupported("replacement of Metaspace", sign);
        // Older files have only the flag.
        if (!part.TryGetProperty("prepend_scheme", out JsonElement scheme))
            return Flag(part, "add_prefix_space", true) ? LeadingSign.Always : LeadingSign.Never;
        return scheme.GetString() switch
        {
            "always" => LeadingSign.Always,
            "first" => LeadingSign.First,
            "never" => LeadingSign.Never,
            var other => throw Unsupported("prepend_scheme", other),
        };
    }

    // ---- the model

    private BytePairModel ReadBytePairs(Settings settings, Dictionary<string, ReadOnlyMemory<byte>> model)
    {
        foreach (string name in new[] { "continuing_subword_prefix", "end_of_word_suffix" })
        {
            if (settings.Text(name) is { Length: > 0 })
                throw Unsupported("setting of the model", name);
        }

        if (settings.Number("dropout") is not null and not 0)
            throw Unsupported("setting of the model", "dropout");
        MergeTable merges = new(_vocabulary, _limits);
        if (!model.TryGetValue("merges", out ReadOnlyMemory<byte> list))
            throw new MalformedFileException("The model has no merges.");
        ReadMerges(list.Span, merges);
        bool takesWholeWords = settings.Flag("ignore_merges");
        return new BytePairModel(
            new BytePairVocabulary
            {
                Bytes = _writesBytes ? _vocabulary.NumbersOfBytes() : null,
                SpareBytes = settings.Flag("byte_fallback") ? _vocabulary.NumbersOfSpareBytes() : null,
                Tokens =
                    !_writesBytes ? _vocabulary.Index(TokenVocabulary.Utf8)
                    : takesWholeWords ? _vocabulary.Index(ByteAlphabet.Read)
                    : null,
                Merges = merges.Merges,
                TakesWholeWords = takesWholeWords,
                Unknown = settings.Text("unk_token") is { } unknown ? _vocabulary.Required(unknown) : -1,
                FusesUnknown = settings.Flag("fuse_unk"),
            }
        );
    }

    private static void ReadMerges(ReadOnlySpan<byte> json, MergeTable merges)
    {
        const string wanted = "a list of merges";
        Utf8JsonReader reader = new(json);
        TokenizerFile.Expect(reader.Read() && reader.TokenType == JsonTokenType.StartArray, wanted);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                merges.Add(reader.GetString()!);
                continue;
            }

            TokenizerFile.Expect(reader.TokenType == JsonTokenType.StartArray, wanted);
            TokenizerFile.Expect(reader.Read() && reader.TokenType == JsonTokenType.String, wanted);
            string left = reader.GetString()!;
            TokenizerFile.Expect(reader.Read() && reader.TokenType == JsonTokenType.String, wanted);
            merges.Add(left, reader.GetString()!);
            TokenizerFile.Expect(reader.Read() && reader.TokenType == JsonTokenType.EndArray, wanted);
        }

        TokenizerFile.ExpectEnd(ref reader);
    }

    private UnigramModel ReadUnigram(Settings settings)
    {
        RefuseBytes("Unigram");
        if (settings.Flag("byte_fallback"))
            throw Unsupported("setting of the model", "byte_fallback");
        double[] scores = [.. _scores.Values];
        return settings.Number("unk_id") is >= 0 and var unknown && unknown < scores.Length
            ? new UnigramModel(_vocabulary.Index(TokenVocabulary.Utf8), scores, (int)unknown)
            : throw new MalformedFileException("The model has no token for what is unknown.");
    }

    private WordPieceModel ReadWordPiece(Settings settings)
    {
        RefuseBytes("WordPiece");
        return CreateWordPiece(
            _vocabulary,
            settings.Text("continuing_subword_prefix") ?? ContinuationSign,
            settings.Text("unk_token") ?? "[UNK]",
            (int)Math.Clamp(settings.Number("max_input_chars_per_word") ?? LongestBertWord, 0, int.MaxValue)
        );
    }

    /// <summary>What stands before a token that continues a word.</summary>
    internal const string ContinuationSign = "##";

    internal const int LongestBertWord = 100;

    internal static WordPieceModel CreateWordPiece(TokenVocabulary vocabulary, string sign, string unknown, int longestWord) =>
        sign.Length > 0
            ? new WordPieceModel(
                vocabulary.Index(TokenVocabulary.Utf8),
                vocabulary.Index(text =>
                    text.StartsWith(sign, StringComparison.Ordinal) ? TokenVocabulary.Utf8(text[sign.Length..]) : null
                ),
                vocabulary.Required(unknown),
                longestWord
            )
            : throw Unsupported("setting of the model", "an empty continuing_subword_prefix");

    private void RefuseBytes(string model)
    {
        if (_writesBytes)
            throw Unsupported("pre_tokenizer for the model " + model, "ByteLevel");
    }

    // ---- what is around a text, and the way back

    private void ReadFrame(JsonElement? part)
    {
        if (part is not { } frame)
            return;
        switch (TypeOf(frame))
        {
            case "Sequence":
                foreach (JsonElement item in frame.GetProperty("processors").EnumerateArray())
                    ReadFrame(item);
                break;
            // It only makes the places of tokens shorter.
            case "ByteLevel":
                break;
            case "BertProcessing" or "RobertaProcessing":
                AddFrame([NumberOf(frame.GetProperty("cls"))], [NumberOf(frame.GetProperty("sep"))]);
                break;
            case "TemplateProcessing":
                ReadTemplate(frame);
                break;
            case var type:
                throw Unsupported("post_processor", type);
        }
    }

    private static int NumberOf(JsonElement token) =>
        token.GetArrayLength() == 2
            ? token[1].GetInt32()
            : throw new MalformedFileException("The post_processor has a part that is no token and its number.");

    private void ReadTemplate(JsonElement template)
    {
        List<int> before = [];
        List<int> after = [];
        bool hasText = false;
        JsonElement tokens = template.GetProperty("special_tokens");
        foreach (JsonElement item in template.GetProperty("single").EnumerateArray())
        {
            if (item.TryGetProperty("SpecialToken", out JsonElement token))
            {
                foreach (JsonElement number in tokens.GetProperty(Text(token, "id")).GetProperty("ids").EnumerateArray())
                    (hasText ? after : before).Add(number.GetInt32());
            }
            else if (!hasText && item.TryGetProperty("Sequence", out _))
                hasText = true;
            else
                throw Unsupported("part of TemplateProcessing", item.GetRawText());
        }

        if (!hasText)
            throw new MalformedFileException("The post_processor leaves out the text.");
        AddFrame(before, after);
    }

    // A later one is put around what an earlier one made.
    private void AddFrame(List<int> before, List<int> after)
    {
        _before.InsertRange(0, before);
        _after.AddRange(after);
    }

    private (byte[]?[] Texts, LeadingSpaces Leading) ReadDecoder(JsonElement? part)
    {
        if (part is not { } decoder)
            throw Unsupported("decoder", null);
        switch (TypeOf(decoder))
        {
            case "ByteLevel":
                return (
                    _vocabulary.Texts(text => ByteAlphabet.Read(text) ?? TokenVocabulary.Utf8(text), TokenVocabulary.Utf8),
                    LeadingSpaces.AreKept
                );
            case "Metaspace":
                return (
                    _vocabulary.Texts(WriteSpaces, WriteSpaces),
                    ReadLeadingSign(decoder) == LeadingSign.Never
                        ? LeadingSpaces.AreKept
                        : LeadingSpaces.AllOfFirstTokenAreDropped
                );
            case "WordPiece":
                return (
                    WordPieceTexts(_vocabulary, Text(decoder, "prefix"), Flag(decoder, "cleanup", true)),
                    LeadingSpaces.OneIsDropped
                );
            case "Sequence":
                return ReadDecoders(decoder.GetProperty("decoders"));
            case var type:
                throw Unsupported("decoder", type);
        }
    }

    /// <summary>The steps that undo a <c>▁</c> for each space and a <c>&lt;0x0A&gt;</c> for each byte.</summary>
    private (byte[]?[] Texts, LeadingSpaces Leading) ReadDecoders(JsonElement decoders)
    {
        bool writesSpaces = false;
        bool writesBytes = false;
        LeadingSpaces leading = LeadingSpaces.AreKept;
        foreach (JsonElement decoder in decoders.EnumerateArray())
        {
            switch (TypeOf(decoder))
            {
                case "Replace"
                    when decoder.GetProperty("pattern").TryGetProperty("String", out JsonElement sign)
                        && sign.GetString() == "▁"
                        && Text(decoder, "content") == " ":
                    writesSpaces = true;
                    break;
                case "ByteFallback":
                    writesBytes = true;
                    break;
                case "Fuse":
                    break;
                case "Strip"
                    when Text(decoder, "content") == " "
                        && decoder.GetProperty("start").GetInt32() == 1
                        && decoder.GetProperty("stop").GetInt32() == 0:
                    leading = LeadingSpaces.OneIsDropped;
                    break;
                default:
                    throw Unsupported("decoder", decoder.GetRawText());
            }
        }

        Func<string, byte[]> write = writesSpaces ? WriteSpaces : TokenVocabulary.Utf8;
        return (
            _vocabulary.Texts(
                text => writesBytes && TokenVocabulary.ByteOf(text) is >= 0 and int value ? [(byte)value] : write(text),
                write
            ),
            leading
        );
    }

    internal static byte[] WriteSpaces(string text) => TokenVocabulary.Utf8(text.Replace(SentencePieceModel.Space, ' '));

    /// <summary>What the tokens of BERT write: a space before each that begins a word.</summary>
    /// <param name="vocabulary">The tokens.</param>
    /// <param name="sign">What stands before a token that continues a word.</param>
    /// <param name="joinsPunctuation">Whether some marks and English endings follow the word before them without a space.</param>
    internal static byte[]?[] WordPieceTexts(TokenVocabulary vocabulary, string sign, bool joinsPunctuation)
    {
        return vocabulary.Texts(Write, Write);

        byte[] Write(string text) =>
            TokenVocabulary.Utf8(
                text.StartsWith(sign, StringComparison.Ordinal) ? text[sign.Length..]
                : joinsPunctuation && text is "." or "?" or "!" or "," or "n't" or "'m" or "'s" or "'ve" or "'re" ? text
                : " " + text
            );
    }

    // ---- values

    private static string TypeOf(JsonElement part) => Text(part, "type");

    private static string Text(JsonElement part, string name) =>
        part.GetProperty(name).GetString() ?? throw new MalformedFileException($"The value of {name} is null.");

    private static bool Flag(JsonElement part, string name, bool fallback) =>
        part.TryGetProperty(name, out JsonElement value) ? value.GetBoolean() : fallback;

    private static string Short(string text) =>
        text.Length <= LongestReplacement
            ? text
            : throw new InferenceLimitExceededException(
                $"A text of the normalizer has {text.Length} characters, and {LongestReplacement} are allowed."
            );

    private static UnsupportedFormatException Unsupported(string part, string? name) =>
        new($"The {part} {FileCursor.Quote(name ?? "null")} is not supported.");

    /// <summary>The single values of the model.</summary>
    private sealed class Settings(Dictionary<string, ReadOnlyMemory<byte>> model)
    {
        internal string? Text(string name) => Find(name)?.GetString();

        internal double? Number(string name) => Find(name)?.GetDouble();

        internal bool Flag(string name) => Find(name)?.GetBoolean() ?? false;

        private JsonElement? Find(string name) =>
            model.TryGetValue(name, out ReadOnlyMemory<byte> json) && Parse(json) is { ValueKind: not JsonValueKind.Null } value
                ? value
                : null;
    }
}
