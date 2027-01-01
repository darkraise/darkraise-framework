using System.Text;
using Darkraise.Inference;
using Darkraise.Inference.NGrams;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>What the targets <c>inference-files</c> and <c>inference-text</c> share.</summary>
internal static class InferenceInput
{
    // A lone half of a surrogate pair, which UTF-8 cannot say and the text of a caller can have.
    private const char StandsForHigh = '\uE001';
    private const char StandsForLow = '\uE002';

    // In no vocabulary.
    private const string Unknown = "\u27E1";

    /// <summary>The largest buffer: a table of n-grams has several times the bytes of its file.</summary>
    internal const long MaxRequest = 1L << 26;

    /// <summary>All buffers of one input.</summary>
    internal const long BufferBudget = 1L << 28;

    /// <summary>Small enough that a whole model of each kind is read often.</summary>
    internal static InferenceLimits Limits { get; } =
        new()
        {
            MaxTensors = 4096,
            MaxMetadataItems = 4096,
            MaxVocabulary = 65_536,
            MaxMerges = 65_536,
            MaxLayers = 16,
            MaxWidth = 4096,
            MaxNgrams = 262_144,
        };

    /// <summary>Takes what stands before the next zero byte, or all that is left.</summary>
    internal static ReadOnlyMemory<byte> Take(ref ReadOnlyMemory<byte> rest)
    {
        int end = rest.Span.IndexOf((byte)0);
        ReadOnlyMemory<byte> part = end < 0 ? rest : rest[..end];
        rest = end < 0 ? default : rest[(end + 1)..];
        return part;
    }

    /// <summary>Puts a zero byte between the parts of an input.</summary>
    internal static byte[] Join(params byte[][] parts)
    {
        List<byte> joined = [.. parts[0]];
        foreach (byte[] part in parts.Skip(1))
        {
            joined.Add(0);
            joined.AddRange(part);
        }

        return [.. joined];
    }

    internal static string Text(ReadOnlyMemory<byte> utf8) =>
        Encoding.UTF8.GetString(utf8.Span).Replace(StandsForHigh, '\uD83D').Replace(StandsForLow, '\uDE00');

    /// <summary>Cuts a text with a tokenizer in each way there is, and holds the tokens to the text.</summary>
    internal static void Encode(TextTokenizer tokenizer, string text, CancellationToken cancellation)
    {
        List<TextToken> plain = tokenizer.Encode(text, [], isFramed: false, cancellation);
        foreach (
            List<TextToken> tokens in new[]
            {
                plain,
                tokenizer.Encode(text, [Range.All], isFramed: true, cancellation),
                tokenizer.EncodeWithAddedWords(text, cancellation),
            }
        )
        {
            foreach (TextToken token in tokens)
            {
                if (token.Start < 0 || token.Start > token.End || token.End > text.Length)
                    throw new InvalidOperationException($"{token} lies outside of a text of {text.Length} characters.");
            }

            int[] numbers = [.. tokens.Select(token => token.Token)];
            tokenizer.Decode(numbers);
            tokenizer.Decode(numbers, skipSpecial: false);
        }

        // The sign for what a model does not know can steer it as well. It stands for any text, its own among them.
        HashSet<int> unknown = [.. tokenizer.Encode(Unknown, [], isFramed: false, cancellation).Select(token => token.Token)];
        if (plain.Find(IsSign) is { End: > 0 } sign)
            throw new InvalidOperationException($"{sign} steers the model, and it came from the text of a caller.");

        bool IsSign(TextToken token) =>
            tokenizer.IsControl(token.Token)
            && tokenizer.SpecialTokens.TryGetValue(text[token.Start..token.End].Trim(), out int known)
            && known == token.Token
            && !unknown.Contains(known);
    }

    /// <summary>Scores a sentence with what a file of n-grams says.</summary>
    internal static void Score(ReadOnlyMemory<byte> file, string sentence, CancellationToken cancellation)
    {
        using NgramModel model = NgramModel.Load(file, Limits, cancellation);
        NgramScore score = model.Score(sentence, cancellation);
        IReadOnlyList<NgramUnitScore> units = model.ScoreUnits(sentence, cancellation);
        if (units.Count != score.Units)
            throw new InvalidOperationException($"{score.Units} units were scored, and {units.Count} are listed.");
        int end = 0;
        foreach (NgramUnitScore unit in units)
        {
            if (unit.Start < end || unit.Length < 1 || unit.Length > sentence.Length - unit.Start)
                throw new InvalidOperationException($"{unit} has a wrong place in a sentence of {sentence.Length} characters.");
            end = unit.Start + unit.Length;
        }
    }
}
