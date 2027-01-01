using System.Buffers;
using Darkraise.IO;

namespace Darkraise.Inference.NGrams;

/// <summary>
/// Modified Kneser-Ney smoothing: every count is lowered by a discount, and what that sets free goes to the probabilities after
/// one word less.
/// </summary>
internal static unsafe class NgramEstimator
{
    // The words that every model has, by their number.
    private const int Unknown = 0;
    private const int Start = 1;
    private const int End = 2;

    // A sentence is never asked how likely its start is; other programs write this number.
    private const float StartProbability = -99;

    /// <param name="counts">The sequences of each length. A word has the same number as its sequence.</param>
    /// <param name="words">The words in the order of their numbers, a zero byte after each.</param>
    /// <param name="options">What is kept, and what happens without discounts.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal static OperationResult<NgramStore> Run(
        NgramCounts[] counts,
        ReadOnlySpan<byte> words,
        NgramOptions options,
        CancellationToken cancellationToken
    )
    {
        Level[] levels = new Level[counts.Length];
        long[] kept = new long[counts.Length];
        for (int i = levels.Length - 1; i >= 0; i--)
        {
            levels[i] = new Level(
                counts[i],
                i + 1 < counts.Length ? counts[i + 1] : null,
                options.MinimumCounts.Count == 0 ? 0 : options.MinimumCounts[Math.Min(i, options.MinimumCounts.Count - 1)],
                firstCounted: i == 0 ? End : 0,
                cancellationToken
            );
            if (!levels[i].HasDiscounts)
            {
                if (!options.AllowFallbackDiscounts)
                    return OperationResult.Fail<NgramStore>(
                        $"The text is too small, or has too few different units, to estimate a discount for sequences of the length {i + 1}. Add text, choose a smaller Order, or set AllowFallbackDiscounts."
                    );
                levels[i].UseFallback();
            }

            kept[i] = levels[i].Kept;
        }

        // A sequence of a dropped word is dropped too: it occurs no more often than the word, and needs at least as many.
        uint[] numbers = AllocationHook.Allocate<uint>(counts[0].Count);
        NgramStore store = new(KenLmFormat.DefaultMultiplier, kept);
        try
        {
            AddWords(store, levels[0], words, numbers);
            Estimate(store, levels, numbers, cancellationToken);
            return OperationResult.Ok(store);
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    private static void AddWords(NgramStore store, Level unigrams, ReadOnlySpan<byte> words, uint[] numbers)
    {
        store.CreateVocabulary();
        ArrayBufferWriter<byte> list = new(words.Length);
        uint next = 0;
        for (int word = 0; word < numbers.Length; word++)
        {
            ReadOnlySpan<byte> text = words[..words.IndexOf((byte)0)];
            if (unigrams.Keeps(word))
            {
                numbers[word] = next++;
                if (word != Unknown)
                    store.AddWord(MurmurHash.Compute(text), numbers[word]);
                list.Write(words[..(text.Length + 1)]);
            }

            words = words[(text.Length + 1)..];
        }

        store.SetWords(list.WrittenSpan, next);
    }

    private static void Estimate(NgramStore store, Level[] levels, uint[] numbers, CancellationToken cancellationToken)
    {
        double[] probabilities = EstimateUnigrams(levels[0]);
        for (int i = 1; i < levels.Length; i++)
        {
            Level level = levels[i];
            Contexts contexts = new(levels[i - 1].Counts.Count);
            for (int sequence = 0; sequence < level.Counts.Count; sequence++)
            {
                Check(sequence);
                contexts.Add(level, sequence);
            }

            Write(i - 1, probabilities, contexts);
            double[] longer = AllocationHook.Allocate<double>(level.Counts.Count);
            for (int sequence = 0; sequence < longer.Length; sequence++)
            {
                Check(sequence);
                if (!level.Keeps(sequence))
                    continue;
                int context = level.Counts.ContextOf(sequence);
                longer[sequence] =
                    (level.DiscountedCountOf(sequence) / contexts.Sums[context])
                    + (contexts.FreeShareOf(context) * probabilities[level.Counts.EndOf(sequence)]);
            }

            probabilities = longer;
        }

        Write(levels.Length - 1, probabilities, null);

        void Write(int index, double[] values, Contexts? contexts)
        {
            if (index > 0)
                store.CreateTable(index + 1);
            for (int sequence = 0; sequence < values.Length; sequence++)
            {
                Check(sequence);
                if (!levels[index].Keeps(sequence))
                    continue;
                ulong key = numbers[levels[index].Counts.WordOf(sequence)];
                for (int i = index - 1, context = levels[index].Counts.ContextOf(sequence); i >= 0; i--)
                {
                    key = KenLmFormat.Combine(key, numbers[levels[i].Counts.WordOf(context)]);
                    context = levels[i].Counts.ContextOf(context);
                }

                float* entry = index == 0 ? store.Find(1, key) : store.Add(index + 1, key, out _);
                float probability =
                    index == 0 && sequence == Start ? StartProbability : (float)Math.Min(Math.Log10(values[sequence]), 0);
                entry[0] = contexts?.IsEnd(sequence) == true ? MathF.Abs(probability) : -MathF.Abs(probability);
                if (contexts is not null)
                    entry[1] = contexts.BackoffOf(sequence);
            }
        }

        void Check(int sequence)
        {
            if ((sequence & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
        }
    }

    // What the discounts set free is shared equally by all words, the unknown one included and the start of a sentence not.
    private static double[] EstimateUnigrams(Level level)
    {
        double sum = 0,
            free = 0;
        double[] probabilities = AllocationHook.Allocate<double>(level.Counts.Count);
        for (int word = End; word < probabilities.Length; word++)
        {
            sum += level.CountOf(word);
            free += level.FreedCountOf(word);
        }

        double share = free / sum / (level.Kept - 1);
        probabilities[Unknown] = share;
        for (int word = End; word < probabilities.Length; word++)
        {
            if (level.Keeps(word))
                probabilities[word] = (level.DiscountedCountOf(word) / sum) + share;
        }

        return probabilities;
    }

    /// <summary>The sequences of one length with their adjusted counts and discounts.</summary>
    private sealed class Level
    {
        private readonly double[] _discounts = [0, 0, 0, 0];
        private readonly int[] _preceding;
        private readonly long _minimum;
        private readonly int _firstCounted;

        internal Level(
            NgramCounts counts,
            NgramCounts? longer,
            long minimum,
            int firstCounted,
            CancellationToken cancellationToken
        )
        {
            Counts = counts;
            _minimum = minimum;
            _firstCounted = firstCounted;
            _preceding = longer is null ? [] : AllocationHook.Allocate<int>(counts.Count);
            for (int i = 0; i < longer?.Count; i++)
            {
                if ((i & 0xFFFF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                _preceding[longer.EndOf(i)]++;
            }

            Span<long> having = stackalloc long[5];
            for (int i = 0; i < counts.Count; i++)
            {
                if ((i & 0xFFFF) == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                if (Keeps(i))
                    Kept++;
                if (i >= firstCounted && CountOf(i) is < 5 and var count)
                    having[(int)count]++;
            }

            double share = having[1] / (having[1] + (2.0 * having[2]));
            HasDiscounts = true;
            for (int i = 1; i <= 3; i++)
            {
                double discount = i - ((i + 1) * share * having[i + 1] / having[i]);
                HasDiscounts &= having[i] > 0 && discount > 0;
                _discounts[i] = discount;
            }
        }

        internal NgramCounts Counts { get; }

        internal int Kept { get; }

        internal bool HasDiscounts { get; }

        internal void UseFallback() => (_discounts[1], _discounts[2], _discounts[3]) = (0.5, 1, 1.5);

        /// <summary>The start, the end and the unknown word are always kept.</summary>
        internal bool Keeps(int sequence) => Counts.OccurrencesOf(sequence) >= _minimum || (_firstCounted > 0 && sequence <= End);

        /// <summary>
        /// How many different words stand before the sequence. The longest ones, and those that begin a sentence and have nothing
        /// before them, count as often as they occur.
        /// </summary>
        internal long CountOf(int sequence) =>
            _preceding.Length > 0 && _preceding[sequence] > 0 ? _preceding[sequence] : Counts.OccurrencesOf(sequence);

        internal double DiscountedCountOf(int sequence)
        {
            long count = CountOf(sequence);
            return count - _discounts[Math.Min(count, 3)];
        }

        internal double FreedCountOf(int sequence) =>
            Keeps(sequence) ? _discounts[Math.Min(CountOf(sequence), 3)] : CountOf(sequence);
    }

    /// <summary>What is known of the sequences of one length from those that are one word longer.</summary>
    private sealed class Contexts(int count)
    {
        private readonly double[] _free = AllocationHook.Allocate<double>(count);
        private readonly bool[] _isContext = AllocationHook.Allocate<bool>(count);
        private readonly bool[] _isEnd = AllocationHook.Allocate<bool>(count);

        /// <summary>The counts of all sequences that begin with this one.</summary>
        internal double[] Sums { get; } = AllocationHook.Allocate<double>(count);

        internal void Add(Level longer, int sequence)
        {
            int context = longer.Counts.ContextOf(sequence);
            Sums[context] += longer.CountOf(sequence);
            _free[context] += longer.FreedCountOf(sequence);
            if (!longer.Keeps(sequence))
                return;
            _isContext[context] = true;
            _isEnd[longer.Counts.EndOf(sequence)] = true;
        }

        internal double FreeShareOf(int sequence) => _free[sequence] / Sums[sequence];

        internal bool IsEnd(int sequence) => _isEnd[sequence];

        internal float BackoffOf(int sequence) =>
            _isContext[sequence] ? (float)Math.Log10(FreeShareOf(sequence)) + 0f : KenLmFormat.NoExtension;
    }
}
