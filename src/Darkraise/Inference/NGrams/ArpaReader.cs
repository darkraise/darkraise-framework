using System.Buffers;
using System.Globalization;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.NGrams;

/// <summary>Reads an ARPA file, the text form of a model, into the tables of a KenLM file, as KenLM's own program does.</summary>
internal sealed unsafe class ArpaReader
{
    private const NumberStyles NumberStyle =
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

    /// <summary>The logarithm that the unknown word gets from a file that does not name it.</summary>
    private const float UnknownWord = -100;

    private readonly MappedFile _file;
    private readonly InferenceLimits _limits;
    private readonly CancellationToken _cancellationToken;

    // The entries in use of each table. Its size can only be too small for those that no line of the file names.
    private long[] _used = [];
    private long _position;
    private long _line;

    private ArpaReader(MappedFile file, InferenceLimits limits, CancellationToken cancellationToken) =>
        (_file, _limits, _cancellationToken) = (file, limits, cancellationToken);

    /// <exception cref="UnsupportedFormatException">The file does not begin as an ARPA file.</exception>
    internal static NgramStore Read(MappedFile file, InferenceLimits limits, CancellationToken cancellationToken)
    {
        ArpaReader reader = new(file, limits, cancellationToken);
        NgramStore store = new(KenLmFormat.DefaultMultiplier, reader.ReadCounts());
        reader._used = [0, .. store.Counts];
        try
        {
            reader.ReadUnigrams(store);
            for (int length = 2; length <= store.Order; length++)
                reader.ReadSequences(store, length);
            if (!reader.ReadLine("the line \\end\\").SequenceEqual("\\end\\"u8))
                throw reader.Damaged("the line \\end\\ is not here");
            return store;
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    private long[] ReadCounts()
    {
        ReadOnlySpan<byte> start = _file.Slice(0, (int)Math.Min(_file.Length, 1 << 16)).TrimStart(" \t\r\n"u8);
        if (!start.StartsWith("\\data\\"u8))
            throw new UnsupportedFormatException("The file is neither a model in the ARPA format nor a KenLM binary.");
        ReadLine("the line \\data\\");

        List<long> counts = [];
        while (true)
        {
            (long position, long number) = (_position, _line);
            ReadOnlySpan<byte> line = ReadLine("the 1-grams");
            if (!line.StartsWith("ngram "u8))
            {
                (_position, _line) = (position, number);
                break;
            }

            line = line["ngram "u8.Length..];
            int equals = line.IndexOf((byte)'=');
            if (
                equals < 0
                || !TryParseCount(line[..equals], out long length)
                || length != counts.Count + 1
                || !TryParseCount(line[(equals + 1)..], out long count)
            )
                throw Damaged($"it does not say how many {counts.Count + 1}-grams there are");
            if (counts.Count == KenLmFormat.MaxOrder)
                throw WrongOrder($"more than {KenLmFormat.MaxOrder}");
            counts.Add(count);
        }

        if (counts.Count < KenLmFormat.MinOrder)
            throw WrongOrder($"{counts.Count}");
        KenLmReader.CheckLimits([.. counts], _limits);
        long left = _file.Length - _position;
        for (int length = 1; length <= counts.Count; length++)
        {
            // A digit, a tab, words of one byte with a separator after each. The last line may have none.
            long shortest = 2 + (2 * length);
            if (counts[length - 1] > (left + 1) / shortest)
                throw Damaged($"{counts[length - 1]} {length}-grams are declared, and {left} bytes are left");
            left -= counts[length - 1] * shortest;
        }

        return [.. counts];

        static UnsupportedFormatException WrongOrder(string order) =>
            new(
                $"The ARPA file has the order {order}, and orders from {KenLmFormat.MinOrder} to {KenLmFormat.MaxOrder} can be read."
            );
    }

    private void ReadUnigrams(NgramStore store)
    {
        ReadHeading(1);
        store.CreateVocabulary();
        ArrayBufferWriter<byte> words = new();
        words.Write("<unk>\0"u8);
        uint next = 1;
        bool hasUnknown = false;
        for (long i = 0; i < store.Counts[0]; i++)
        {
            Fields fields = new(ReadLine("a 1-gram"));
            float probability = ReadProbability(ref fields);
            ReadOnlySpan<byte> text = fields.Next();
            if (text.IsEmpty || text.Contains((byte)0))
                throw Damaged("the word is missing or has a zero byte");
            uint word = 0;
            if (!NgramWords.IsUnknown(text))
            {
                word = next++;
                if (!store.AddWord(MurmurHash.Compute(text), word))
                    throw Damaged("the word is there twice");
                if (words.WrittenCount + (long)text.Length + 1 > Math.Min(_limits.MaxHeaderBytes, Array.MaxLength))
                    throw new InferenceLimitExceededException(
                        $"The words of the ARPA file have more than the {_limits.MaxHeaderBytes} bytes allowed."
                    );
                words.Write(text);
                words.Write("\0"u8);
            }
            else if (hasUnknown)
                throw Damaged("the word <unk> is there twice");
            else
                hasUnknown = true;

            float* values = store.Find(1, word);
            values[0] = probability;
            values[1] = ReadBackoff(ref fields);
        }

        if (!hasUnknown)
            *store.Find(1, 0) = UnknownWord;
        store.SetWords(words.WrittenSpan, next);
        if (store.FindWord(NgramWords.StartHash) == 0 || store.FindWord(NgramWords.EndHash) == 0)
            throw Damaged("the words <s> and </s> are not among the 1-grams");
    }

    private void ReadSequences(NgramStore store, int length)
    {
        ReadHeading(length);
        store.CreateTable(length);
        Span<uint> words = stackalloc uint[length];
        // Of the last words of the sequence, by their number.
        Span<ulong> keys = stackalloc ulong[length + 1];
        string what = $"a {length}-gram";
        for (long i = 0; i < store.Counts[length - 1]; i++)
        {
            Fields fields = new(ReadLine(what));
            float probability = ReadProbability(ref fields);
            foreach (ref uint word in words)
            {
                ReadOnlySpan<byte> text = fields.Next();
                word = store.FindWord(MurmurHash.Compute(text));
                if (word == 0 && !NgramWords.IsUnknown(text))
                    throw Damaged($"it has fewer than {length} words, or one that is not among the 1-grams");
            }

            float backoff = ReadBackoff(ref fields);
            if (length == store.Order && backoff != 0)
                throw Damaged("a sequence of the greatest length has a backoff");

            keys[1] = words[^1];
            for (int n = 2; n <= length; n++)
                keys[n] = KenLmFormat.Combine(keys[n - 1], words[^n]);
            float* values = store.Add(length, keys[length], out bool isNew);
            if (!isNew)
                throw Damaged("the sequence is there twice");
            values[0] = probability;
            if (length < store.Order)
                values[1] = backoff;

            Extend(FindContext(store, words));
            AddEnds(store, words, keys);
        }
    }

    // A search goes from the last word to longer sequences and ends at the first that is missing, so every end of a sequence is
    // there too: with the probability that the model gives it anyway.
    private void AddEnds(NgramStore store, ReadOnlySpan<uint> words, ReadOnlySpan<ulong> keys)
    {
        float* longest = store.Find(words.Length - 1, keys[words.Length - 1]);
        if (longest is not null)
        {
            longest[0] = MathF.Abs(longest[0]);
            return;
        }

        float* end = store.Find(1, keys[1]);
        for (int length = 2; length < words.Length; length++)
        {
            float probability = -MathF.Abs(end[0]);
            end[0] = -probability;
            end = store.Find(length, keys[length]);
            if (end is not null)
                continue;
            float* context = FindContext(store, words[^length..]);
            Extend(context);
            probability = Math.Min(probability + context[1], 0);
            if (++_used[length] >= store.BucketsOf(length))
            {
                // The room of a table is more than its entries, and only those count.
                KenLmReader.CheckLimits(_used.AsSpan(1), _limits);
                long others = _used.Sum() - _used[length];
                store.Enlarge(length, _limits.MaxNgrams - others, _cancellationToken);
            }

            end = store.Add(length, keys[length], out _);
            end[0] = probability;
            end[1] = KenLmFormat.NoExtension;
        }

        end[0] = MathF.Abs(end[0]);
    }

    // All words but the last.
    private float* FindContext(NgramStore store, ReadOnlySpan<uint> words)
    {
        ulong key = words[^2];
        for (int i = words.Length - 3; i >= 0; i--)
            key = KenLmFormat.Combine(key, words[i]);
        float* values = store.Find(words.Length - 1, key);
        return values is not null ? values : throw Damaged("the words before the last one are no sequence of the model");
    }

    private static void Extend(float* context)
    {
        if (context[1] == 0)
            context[1] = 0;
    }

    private void ReadHeading(int length)
    {
        Span<byte> heading = stackalloc byte[16];
        bool fits = System.Text.Unicode.Utf8.TryWrite(
            heading,
            CultureInfo.InvariantCulture,
            $"\\{length}-grams:",
            out int written
        );
        if (!fits || !ReadLine($"the {length}-grams").SequenceEqual(heading[..written]))
            throw Damaged($"the line \\{length}-grams: is not here");
    }

    private float ReadProbability(ref Fields fields)
    {
        float value = ReadNumber(fields.Next());
        return value <= 0 ? value : throw Damaged("the logarithm of a probability is over 0");
    }

    private float ReadBackoff(ref Fields fields)
    {
        ReadOnlySpan<byte> text = fields.Next();
        float value = text.IsEmpty ? 0 : ReadNumber(text);
        if (!fields.Next().IsEmpty)
            throw Damaged("the line has more than a sequence and its two numbers");
        return value == 0 ? KenLmFormat.NoExtension : value;
    }

    private float ReadNumber(ReadOnlySpan<byte> text) =>
        float.TryParse(text, NumberStyle, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)
            ? value
            : throw Damaged("a number is missing or wrong");

    private static bool TryParseCount(ReadOnlySpan<byte> text, out long value) =>
        long.TryParse(text.Trim(" \t"u8), NumberStyles.None, CultureInfo.InvariantCulture, out value);

    // The next line that is not empty, without the spaces around it.
    private ReadOnlySpan<byte> ReadLine(string what)
    {
        int most = (int)Math.Min(_limits.MaxStringBytes, int.MaxValue - 1);
        while (true)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            long left = _file.Length - _position;
            if (left == 0)
                throw Damaged($"the file ends before {what}");
            ReadOnlySpan<byte> line = _file.Slice(_position, (int)Math.Min(left, most + 1));
            int end = line.IndexOf((byte)'\n');
            if (end < 0 && line.Length > most)
                throw new InferenceLimitExceededException($"A line of the ARPA file is longer than the {most} bytes allowed.");
            _line++;
            _position += end < 0 ? line.Length : end + 1;
            line = (end < 0 ? line : line[..end]).Trim(" \t\r"u8);
            if (!line.IsEmpty)
                return line;
        }
    }

    private MalformedFileException Damaged(string why) => new($"The ARPA file is damaged at line {_line}: {why}.");

    private ref struct Fields(ReadOnlySpan<byte> line)
    {
        private ReadOnlySpan<byte> _left = line;

        /// <summary>The next field, empty after the last.</summary>
        internal ReadOnlySpan<byte> Next()
        {
            _left = _left.TrimStart(" \t"u8);
            int end = _left.IndexOfAny((byte)' ', (byte)'\t');
            ReadOnlySpan<byte> field = end < 0 ? _left : _left[..end];
            _left = _left[field.Length..];
            return field;
        }
    }
}
