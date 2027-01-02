using System.Buffers;

namespace Darkraise.Inference.NGrams;

/// <summary>
/// Counts sentences and estimates a model with modified Kneser-Ney smoothing. Everything is held in memory. For one thread at a
/// time.
/// </summary>
public sealed class NgramModelBuilder
{
    private const uint Unknown = 0;
    private const uint Start = 1;
    private const uint End = 2;

    private readonly NgramOptions _options;
    private readonly ArrayBufferWriter<byte> _words = new();
    private readonly Dictionary<ulong, uint> _vocabulary = [];

    // The number of a word is that of its sequence.
    private NgramCounts[] _counts;

    // The sequences that end with the last word, by their length.
    private readonly int[] _last;
    private long _total;

    /// <summary>Starts without a sentence.</summary>
    /// <param name="options">What is counted.</param>
    /// <exception cref="ArgumentException">An option is out of its range.</exception>
    public NgramModelBuilder(NgramOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Order is < KenLmFormat.MinOrder or > KenLmFormat.MaxOrder)
            throw new ArgumentException(
                $"The order is {options.Order}, and it must be from {KenLmFormat.MinOrder} to {KenLmFormat.MaxOrder}.",
                nameof(options)
            );
        if (!Enum.IsDefined(options.Unit))
            throw new ArgumentException($"There is no unit {options.Unit}.", nameof(options));
        if (options.MaxNgrams is < 1 or > NgramCounts.Most)
            throw new ArgumentException(
                $"The most n-grams are {options.MaxNgrams}, and they must be from 1 to {NgramCounts.Most}.",
                nameof(options)
            );
        ArgumentNullException.ThrowIfNull(options.MinimumCounts, nameof(options));
        int least = 0;
        foreach (int count in options.MinimumCounts)
        {
            if (count < least)
                throw new ArgumentException("The minimum counts are negative or become smaller.", nameof(options));
            least = count;
        }

        if (options.MinimumCounts.Count > options.Order)
            throw new ArgumentException("There are more minimum counts than lengths of sequences.", nameof(options));

        _options = options;
        _last = new int[options.Order];
        _counts = CreateCounts();
        for (uint word = Unknown; word <= End; word++)
            _counts[0].Add(0, word, 0);
        _words.Write("<unk>\0<s>\0</s>\0"u8);
    }

    /// <summary>
    /// Counts a sentence. One without a word does not count, and the texts <c>&lt;s&gt;</c>, <c>&lt;/s&gt;</c> and
    /// <c>&lt;unk&gt;</c> are passed over.
    /// </summary>
    /// <param name="sentence">The sentence, without marks for its start and end.</param>
    /// <returns>This builder.</returns>
    public NgramModelBuilder Add(string sentence)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        NgramWords words = new(sentence, _options.Unit);
        int known = 0;
        while (_total <= _options.MaxNgrams && words.Read())
        {
            ulong hash = words.Hash();
            if (NgramWords.IsSpecial(hash))
                continue;
            if (!_vocabulary.TryGetValue(hash, out uint word))
            {
                word = (uint)_counts[0].Count;
                _vocabulary.Add(hash, word);
                words.Hash(_words);
            }

            if (known == 0)
                _last[known++] = _counts[0].Add(0, Start, 0);
            Count(word, ref known);
        }

        if (known > 0)
            Count(End, ref known);
        if (_total > _options.MaxNgrams)
            _counts = CreateCounts();
        return this;
    }

    /// <summary>
    /// Estimates the model of all sentences so far. Fails, with the reason, when the text is too small or has more different
    /// sequences than <see cref="NgramOptions.MaxNgrams"/>.
    /// </summary>
    /// <param name="cancellationToken">Ends the work.</param>
    public OperationResult<NgramModel> Build(CancellationToken cancellationToken = default)
    {
        if (_total > _options.MaxNgrams)
            return OperationResult.Fail<NgramModel>(
                $"The text has more than {_options.MaxNgrams} different sequences of up to {_options.Order} units, the most that are counted. A smaller Order gives fewer, and a larger MaxNgrams allows more."
            );
        if (_total == 0)
            return OperationResult.Fail<NgramModel>("There is no sentence to count.");
        OperationResult<NgramStore> store = NgramEstimator.Run(_counts, _words.WrittenSpan, _options, cancellationToken);
        return store.Success
            ? OperationResult.Ok(new NgramModel(store.Data!, _options.Unit))
            : OperationResult.Fail<NgramModel>(store.Message!);
    }

    private NgramCounts[] CreateCounts() => [.. Enumerable.Range(0, _options.Order).Select(_ => new NgramCounts())];

    // Every sequence that ends with the word, of which the last known ones are what stands before it.
    private void Count(uint word, ref int known)
    {
        int context = 0;
        int end = 0;
        int lengths = Math.Min(known + 1, _options.Order);
        for (int i = 0; i < lengths; i++)
        {
            int before = _counts[i].Count;
            int sequence = _counts[i].Add(context, word, end);
            _total += _counts[i].Count - before;
            context = _last[i];
            _last[i] = end = sequence;
        }

        known = lengths;
    }
}
