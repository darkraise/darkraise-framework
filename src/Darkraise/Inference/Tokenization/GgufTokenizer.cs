using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Tokenization;

/// <summary>Reads the tokenizer that the notes of a GGUF file describe.</summary>
internal static class GgufTokenizer
{
    private const string Keys = "tokenizer.ggml.";

    /// <summary>What the file says that a token is for.</summary>
    private enum TokenType
    {
        Normal = 1,
        Unknown = 2,
        Control = 3,
        UserDefined = 4,
        Unused = 5,
        Byte = 6,
    }

    /// <exception cref="FileFormatException">The notes are damaged, over a limit, or name what is not supported.</exception>
    internal static TokenizerParts Read(GgufMetadata metadata, InferenceLimits limits, CancellationToken cancellationToken)
    {
        string model = metadata.Text(Keys + "model") ?? throw new MalformedFileException("The GGUF file has no tokenizer.");
        if (model is not ("gpt2" or "llama"))
            throw new UnsupportedFormatException(
                $"The tokenizer of the GGUF file is of the kind {FileCursor.Quote(model)}, which is not supported; gpt2 and llama are."
            );

        string[] texts = metadata.Texts(Keys + "tokens", limits.MaxVocabulary, cancellationToken)
            ?? throw new MalformedFileException("The tokenizer of the GGUF file has no tokens.");
        TokenVocabulary vocabulary = ReadTokens(metadata, texts, limits, cancellationToken);
        return model == "gpt2"
            ? ReadBytePairs(metadata, vocabulary, limits, cancellationToken)
            : ReadSentencePieces(metadata, vocabulary, texts.Length, limits, cancellationToken);
    }

    private static TokenVocabulary ReadTokens(
        GgufMetadata metadata,
        string[] texts,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        double[]? types = metadata.Numbers(Keys + "token_type", limits.MaxVocabulary, cancellationToken);
        RequireOneForEach(types, texts.Length, "types");
        TokenVocabulary vocabulary = new(limits, cancellationToken);
        for (int i = 0; i < texts.Length; i++)
        {
            switch (types is null ? TokenType.Normal : (TokenType)types[i])
            {
                case TokenType.Normal or TokenType.Byte:
                    vocabulary.Add(texts[i], i);
                    break;
                case TokenType.Unknown or TokenType.Control:
                    if (TokenVocabulary.IsVisibleCharacter(texts[i]))
                        vocabulary.Add(texts[i], i);
                    vocabulary.Add(new SpecialToken(texts[i], i, IsControl: true));
                    break;
                case TokenType.UserDefined:
                    vocabulary.Add(new SpecialToken(texts[i], i, IsControl: false));
                    break;
                case TokenType.Unused:
                    break;
                default:
                    throw new MalformedFileException($"The token {i} of the GGUF file has the type {types![i]}.");
            }
        }

        return vocabulary;
    }

    private static TokenizerParts ReadBytePairs(
        GgufMetadata metadata,
        TokenVocabulary vocabulary,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        // The names are those of llama.cpp. There the pattern says also what the file itself has no note for.
        string? pattern = metadata.Text(Keys + "pre");
        bool isLlama3 = pattern is "llama-bpe" or "llama3" or "llama-v3";
        IReadOnlyList<WordPattern> patterns = pattern switch
        {
            "gpt-2" => [WordPatterns.Gpt2],
            "qwen2" => [WordPatterns.Qwen2],
            "qwen35" => [WordPatterns.Qwen35],
            "smollm" => [WordPatterns.Numbers(1), WordPatterns.Gpt2],
            "hunyuan-dense" => WordPatterns.Hunyuan,
            _ when isLlama3 => [WordPatterns.Llama3],
            _ => throw new UnsupportedFormatException(
                $"The tokenizer of the GGUF file cuts texts by the pattern {FileCursor.Quote(pattern ?? "null")}, which is not supported."
            ),
        };

        string[] list = metadata.Texts(Keys + "merges", limits.MaxMerges, cancellationToken)
            ?? throw new MalformedFileException("The tokenizer of the GGUF file has no merges.");
        MergeTable merges = new(vocabulary, limits);
        foreach (string merge in list)
            merges.Add(merge);
        (int[] before, int[] after) = ReadFrame(metadata, vocabulary, beginsByDefault: isLlama3);
        return new TokenizerParts
        {
            Special = vocabulary.Special,
            Normalizers = pattern is "qwen2" or "qwen35" ? [new CanonicalNormalizer(composes: true)] : [],
            Splitters = [.. patterns.Select(known => new PatternSplitter(known))],
            Model = new BytePairModel(
                new BytePairVocabulary
                {
                    Bytes = vocabulary.NumbersOfBytes(),
                    Merges = merges.Merges,
                    Tokens = isLlama3 ? vocabulary.Index(ByteAlphabet.Read) : null,
                    TakesWholeWords = isLlama3,
                }
            ),
            Before = before,
            After = after,
            Texts = vocabulary.Texts(text => ByteAlphabet.Read(text) ?? TokenVocabulary.Utf8(text), TokenVocabulary.Utf8),
        };
    }

    private static TokenizerParts ReadSentencePieces(
        GgufMetadata metadata,
        TokenVocabulary vocabulary,
        int count,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        double[] scores = metadata.Numbers(Keys + "scores", limits.MaxVocabulary, cancellationToken)
            ?? throw new MalformedFileException("The tokenizer of the GGUF file has no scores.");
        RequireOneForEach(scores, count, "scores");
        if (Array.Exists(scores, double.IsNaN))
            throw new MalformedFileException("The tokenizer of the GGUF file has a score that is no number.");
        bool addsSpace = metadata.Flag(Keys + "add_space_prefix") ?? true;
        (int[] before, int[] after) = ReadFrame(metadata, vocabulary, beginsByDefault: true);
        string space = SentencePieceModel.Space.ToString();
        ReplacingNormalizer writesSigns = new(" ", space);
        bool isGemma = metadata.Text("general.architecture") is "gemma3" or "gemma-embedding";
        return new TokenizerParts
        {
            Special = isGemma ? ContentTokens.Mark(vocabulary.Special) : vocabulary.Special,
            Normalizers = addsSpace ? [new PrefixNormalizer(space), writesSigns] : [writesSigns],
            Model = new BytePairModel(
                new BytePairVocabulary
                {
                    SpareBytes = vocabulary.NumbersOfSpareBytes(),
                    Tokens = vocabulary.Index(text => TokenVocabulary.ByteOf(text) < 0 ? TokenVocabulary.Utf8(text) : null),
                    Scores = scores,
                    Unknown = ReadToken(metadata, vocabulary, "unknown_token_id") ?? -1,
                }
            ),
            Before = before,
            After = after,
            Texts = vocabulary.Texts(
                text => TokenVocabulary.ByteOf(text) is >= 0 and int value ? [(byte)value] : TokenizerJson.WriteSpaces(text),
                TokenVocabulary.Utf8
            ),
            LeadingSpaces = addsSpace ? LeadingSpaces.OneIsDropped : LeadingSpaces.AreKept,
        };
    }

    private static (int[] Before, int[] After) ReadFrame(GgufMetadata metadata, TokenVocabulary vocabulary, bool beginsByDefault)
    {
        return (
            Frame("add_bos_token", beginsByDefault, "bos_token_id"),
            Frame("add_eos_token", isAddedByDefault: false, "eos_token_id")
        );

        int[] Frame(string flag, bool isAddedByDefault, string token) =>
            (metadata.Flag(Keys + flag) ?? isAddedByDefault) && ReadToken(metadata, vocabulary, token) is { } number
                ? [number]
                : [];
    }

    private static int? ReadToken(GgufMetadata metadata, TokenVocabulary vocabulary, string name) =>
        metadata.Number(Keys + name) switch
        {
            null => null,
            >= 0 and var number when number < vocabulary.Size => (int)number,
            var number => throw new MalformedFileException($"The {name} of the GGUF file is {number}, which is no token."),
        };

    private static void RequireOneForEach(double[]? values, int tokens, string what)
    {
        if (values is not null && values.Length != tokens)
            throw new MalformedFileException(
                $"The tokenizer of the GGUF file has {tokens} tokens and {values.Length} {what} for them."
            );
    }
}
