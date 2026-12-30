namespace Darkraise.Audio.Vorbis;

/// <summary>
/// Writes the values of a window over its floor (a residue of type 1). Each 16 of them have a class, which tells the codes that suit how
/// great they are.
/// </summary>
internal sealed class VorbisResidueWriter
{
    /// <summary>The greatest value that can be told.</summary>
    internal const int Most = 4 * Large + 8 * Middle + 7;

    private const int PartLength = 16,
        PartsPerCode = 2,
        MostPasses = 3,
        Middle = 15,
        Large = 15 * Middle;

    // The values of the last codes are told in several passes: how many times 225, how many times 15, and what is left.
    private static readonly int[][] s_classes =
    [
        [],
        [0],
        [1],
        [2],
        [3],
        [4],
        [5],
        [6, 7],
        [8, 6, 7],
    ];

    // By class the greatest value of it.
    private static readonly int[] s_greatest = [0, 1, 1, 2, 4, 7, 12, 8 * Middle + 7, Most];

    // How often each amount comes, as counted in music.
    private static readonly EncoderBook[] s_books =
    [
        Book(4, 1, [.88, .06]),
        Book(4, 1, [.62, .19]),
        Book(4, 2, [.52, .19, .053]),
        Book(2, 4, [.37, .18, .082, .04, .012]),
        Book(2, 7, [.24, .14, .1, .06, .035, .024, .012, .006]),
        Book(2, 12, [.15, .097, .076, .063, .049, .039, .029, .021, .017, .013, .009, .006, .004]),
        Book(2, 8, [.71, .13, .013, .003, .001, .0005, .0003, .0002, .0001], Middle),
        Book(2, 7, [.13, .091, .075, .062, .056, .052, .049, .048]),
        Book(2, 4, [.88, .06, .002, .001, .001], Large),
    ];

    // How often a class follows another one.
    // csharpier-ignore
    private static ReadOnlySpan<ushort> Followers =>
    [
        12104, 385, 65, 51, 18, 4, 1, 1, 1,
        491, 654, 219, 130, 58, 15, 5, 1, 1,
        66, 305, 359, 224, 74, 22, 7, 2, 1,
        49, 134, 286, 419, 244, 76, 26, 8, 1,
        25, 42, 82, 282, 468, 225, 72, 27, 1,
        10, 14, 17, 64, 241, 325, 161, 52, 2,
        3, 3, 6, 16, 54, 185, 352, 181, 5,
        1, 2, 3, 8, 20, 47, 171, 335, 10,
        1, 1, 1, 1, 1, 2, 5, 10, 20,
    ];

    private static EncoderBook ClassBook { get; } =
        EncoderBook.WithNumbers(PartsPerCode, Followers.ToArray().Select(count => (double)count));

    private readonly int _length;
    private readonly int[][] _values;
    private readonly byte[][] _kinds;
    private readonly bool[] _isUsed;

    /// <param name="length">How many frequencies the window has.</param>
    /// <param name="channels">How many channels.</param>
    internal VorbisResidueWriter(int length, int channels)
    {
        _length = length;
        _values = [.. Enumerable.Range(0, channels).Select(_ => new int[length])];
        _kinds = [.. Enumerable.Range(0, channels).Select(_ => new byte[length / PartLength])];
        _isUsed = new bool[channels];
    }

    /// <summary>The codes, which <see cref="WriteHeader"/> names.</summary>
    internal static EncoderBook[] Books { get; } = [ClassBook, .. s_books];

    private static EncoderBook Book(int dimensions, int greatest, double[] weights, int step = 1) =>
        EncoderBook.WithValues(dimensions, 2 * greatest + 1, -greatest * step, step, i => weights[Math.Abs(i - greatest)]);

    /// <summary>Describes the residue in the head of the sound.</summary>
    /// <param name="bits">Where to.</param>
    /// <param name="books">The number of the first of <see cref="Books"/>.</param>
    internal void WriteHeader(VorbisBitWriter bits, int books)
    {
        bits.Write(1, 16);
        bits.Write(0, 24);
        bits.Write((uint)_length, 24);
        bits.Write(PartLength - 1, 24);
        bits.Write((uint)s_classes.Length - 1, 6);
        bits.Write((uint)books, 8);
        foreach (int[] passes in s_classes)
        {
            bits.Write((1u << passes.Length) - 1, 3);
            bits.WriteFlag(false);
        }

        foreach (int[] passes in s_classes)
        {
            foreach (int book in passes)
                bits.Write((uint)(books + 1 + book), 8);
        }
    }

    /// <summary>The values of a channel, which are set before <see cref="Choose"/>.</summary>
    internal int[] Values(int channel) => _values[channel];

    /// <summary>Sets the values of a channel to others, and gives back what they were.</summary>
    internal int[] Trade(int channel, int[] values)
    {
        int[] before = _values[channel];
        _values[channel] = values;
        return before;
    }

    /// <summary>Finds the classes of a channel.</summary>
    /// <returns>How many bits its values take.</returns>
    internal int Choose(int channel)
    {
        int sum = 0;
        _isUsed[channel] = true;
        for (int part = 0; part < _length / PartLength; part++)
        {
            ReadOnlySpan<int> values = _values[channel].AsSpan(part * PartLength, PartLength);
            int greatest = 0;
            foreach (int value in values)
                greatest = Math.Max(greatest, Math.Abs(value));
            int kind = 0;
            while (s_greatest[kind] < greatest)
                kind++;
            int least = Count(values, kind);
            // A class for greater values can suit them better.
            for (int next = kind + 1; kind > 0 && next < Math.Min(kind + 3, s_classes.Length - 2); next++)
            {
                int bits = Count(values, next);
                if (bits < least)
                    (least, kind) = (bits, next);
            }

            _kinds[channel][part] = (byte)kind;
            sum += least + 2;
        }

        return sum;
    }

    /// <summary>Leaves a channel out.</summary>
    internal void Skip(int channel) => _isUsed[channel] = false;

    private static int Count(ReadOnlySpan<int> values, int kind)
    {
        Span<int> own = stackalloc int[PartLength];
        values.CopyTo(own);
        int sum = 0;
        foreach (int number in s_classes[kind])
        {
            EncoderBook book = s_books[number];
            for (int i = 0; i < PartLength; i += book.Dimensions)
                sum += book.Length(Take(book, own.Slice(i, book.Dimensions)));
        }

        return sum;
    }

    // Finds the code nearest to some values, and leaves what it does not tell of them.
    private static int Take(EncoderBook book, Span<int> values)
    {
        int entry = 0;
        for (int i = values.Length - 1; i >= 0; i--)
        {
            int number = values[i];
            if (book.Delta > 1)
                number = Math.Min((Math.Abs(number) + book.Delta / 2) / book.Delta, book.Values / 2) * Math.Sign(number);
            values[i] -= number * book.Delta;
            entry = entry * book.Values + number + book.Values / 2;
        }

        return entry;
    }

    /// <summary>Writes the channels that were chosen.</summary>
    internal void Write(VorbisBitWriter bits)
    {
        int parts = _length / PartLength;
        for (int pass = 0; pass < MostPasses; pass++)
        {
            for (int first = 0; first < parts; first += PartsPerCode)
            {
                for (int c = 0; c < _values.Length && pass == 0; c++)
                {
                    if (_isUsed[c])
                        ClassBook.WriteEntry(bits, _kinds[c][first] * s_classes.Length + _kinds[c][first + 1]);
                }

                for (int part = first; part < first + PartsPerCode; part++)
                {
                    for (int c = 0; c < _values.Length; c++)
                    {
                        if (!_isUsed[c] || s_classes[_kinds[c][part]].Length <= pass)
                            continue;
                        EncoderBook book = s_books[s_classes[_kinds[c][part]][pass]];
                        Span<int> values = _values[c].AsSpan(part * PartLength, PartLength);
                        for (int i = 0; i < PartLength; i += book.Dimensions)
                            book.WriteEntry(bits, Take(book, values.Slice(i, book.Dimensions)));
                    }
                }
            }
        }
    }
}
