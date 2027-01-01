// Ported from djvu-rs 0.43.0 (crate djvu-bzz), MIT License, Copyright (c) 2026 Lev Matyushkin.

using Darkraise.Imaging;

namespace Darkraise.Documents.Djvu.Coding;

/// <summary>
/// Unpacks text and lists, which are sorted by what follows each byte (Burrows and Wheeler) and then told as places in a
/// list of the last bytes (DjVu 3 specification, appendix 4).
/// </summary>
internal static class BzzDecoder
{
    private const int MaxBlock = 4 << 20;
    private const int Counted = 4;
    private const int Marker = 256;

    /// <summary>Unpacks a part of a file.</summary>
    /// <param name="data">The part.</param>
    /// <param name="maxBytes">The most it may give.</param>
    /// <param name="enough">How many bytes the caller needs; blocks after them are not read.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal static byte[] Decode(
        ReadOnlySpan<byte> data,
        long maxBytes,
        long enough = long.MaxValue,
        CancellationToken cancellationToken = default
    )
    {
        var decoder = new ZpDecoder(data);
        Span<byte> states = stackalloc byte[300];
        states.Clear();
        var output = new MemoryStream();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int size = 1;
            while (size < 1 << 24)
                size = (size << 1) | (decoder.ReadEven() ? 1 : 0);
            size -= 1 << 24;
            if (size == 0 || output.Length >= enough)
                return output.ToArray();
            if (size > MaxBlock)
                throw DjvuFile.Damaged("a block of text is too large");
            if (output.Length + size > maxBytes)
                throw new ImageLimitExceededException($"A text of the file has more than {maxBytes} bytes.");
            output.Write(ReadBlock(ref decoder, states, size));
        }
    }

    private static byte[] ReadBlock(ref ZpDecoder decoder, scoped Span<byte> states, int size)
    {
        int shift =
            !decoder.ReadEven() ? 0
            : decoder.ReadEven() ? 2
            : 1;
        Span<byte> order = stackalloc byte[256];
        for (int i = 0; i < order.Length; i++)
            order[i] = (byte)i;
        Span<uint> counts = stackalloc uint[Counted];
        counts.Clear();
        uint step = 4;
        int place = 3,
            marker = -1;
        byte[] sorted = new byte[size];
        for (int i = 0; i < size; i++)
        {
            if (i % 4096 == 0 && decoder.IsPastEnd)
                throw DjvuFile.Damaged("a block of text ends too early");
            place = ReadPlace(ref decoder, states, Math.Min(place, 2));
            if (place == Marker)
            {
                marker = i;
                continue;
            }

            byte value = order[place];
            sorted[i] = value;
            step += step >> shift;
            if (step > 0x10000000)
            {
                step >>= 24;
                foreach (ref uint one in counts)
                    one >>= 24;
            }

            // A byte moves ahead of those that came less often of late.
            uint count = step + (place < Counted ? counts[place] : 0);
            int to = place;
            if (to >= Counted)
            {
                order[(Counted - 1)..to].CopyTo(order[Counted..]);
                to = Counted - 1;
            }

            for (; to > 0 && count >= counts[to - 1]; to--)
                (order[to], counts[to]) = (order[to - 1], counts[to - 1]);
            (order[to], counts[to]) = (value, count);
        }

        return marker < 0 ? throw DjvuFile.Damaged("a block of text has no end") : Unsort(sorted, marker);
    }

    private static int ReadPlace(ref ZpDecoder decoder, scoped Span<byte> states, int last)
    {
        if (decoder.Read(ref states[last]))
            return 0;
        if (decoder.Read(ref states[3 + last]))
            return 1;
        int at = 6;
        for (int bits = 1; bits < 8; bits++)
        {
            int count = 1 << bits;
            if (decoder.Read(ref states[at]))
            {
                int value = 1;
                while (value < count)
                    value = (value << 1) | (decoder.Read(ref states[at + value]) ? 1 : 0);
                return value;
            }

            at += count;
        }

        return Marker;
    }

    private static byte[] Unsort(byte[] sorted, int marker)
    {
        Span<int> starts = stackalloc int[256];
        starts.Clear();
        int[] ranks = new int[sorted.Length];
        for (int i = 0; i < sorted.Length; i++)
        {
            if (i != marker)
                ranks[i] = starts[sorted[i]]++;
        }

        int next = 1;
        foreach (ref int start in starts)
            (start, next) = (next, next + start);
        byte[] text = new byte[sorted.Length - 1];
        int at = 0;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            byte value = text[i] = sorted[at];
            at = starts[value] + ranks[at];
        }

        return text;
    }
}
