using Darkraise.Imaging;

namespace Darkraise.Archives.Rar;

/// <summary>A prefix code of at most 15 bits, given by the lengths of its symbols.</summary>
internal sealed class RarCode
{
    private const int QuickBits = 10;
    private const int MaxBits = 15;

    private readonly ushort[] _quick = new ushort[1 << QuickBits];
    private readonly int[] _limits = new int[MaxBits + 1];
    private readonly int[] _first = new int[MaxBits + 1];
    private ushort[] _symbols = [];

    internal void Build(ReadOnlySpan<byte> lengths)
    {
        Span<int> counts = stackalloc int[MaxBits + 1];
        foreach (byte length in lengths)
            counts[length]++;
        counts[0] = 0;
        if (_symbols.Length < lengths.Length)
            _symbols = new ushort[lengths.Length];
        Span<int> next = stackalloc int[MaxBits + 1];
        int code = 0,
            symbols = 0;
        for (int length = 1; length <= MaxBits; length++)
        {
            next[length] = symbols;
            // What a code of this length, moved to 16 bits, has to be added to for its place in the list of the symbols.
            _first[length] = symbols - code;
            code += counts[length];
            symbols += counts[length];
            _limits[length] = code << (16 - length);
            if (_limits[length] > 1 << 16)
                throw new MalformedFileException("The RAR data has a prefix code that is not possible.");
            code <<= 1;
        }

        for (int symbol = 0; symbol < lengths.Length; symbol++)
        {
            if (lengths[symbol] != 0)
                _symbols[next[lengths[symbol]]++] = (ushort)symbol;
        }

        Array.Clear(_quick);
        for (int length = 1, at = 0; length <= QuickBits; length++)
        {
            for (int end = _limits[length] >> (16 - QuickBits); at < end; at++)
                _quick[at] = (ushort)((_symbols[(at >> (QuickBits - length)) + _first[length]] << 4) | length);
        }
    }

    /// <summary>The symbol at the start of the bits; moves the place behind it.</summary>
    internal int Decode(ulong bits, ref int at)
    {
        int quick = _quick[(int)(bits >> (64 - QuickBits))];
        if (quick != 0)
        {
            at += quick & 15;
            return quick >> 4;
        }

        int code = (int)(bits >> 48);
        for (int length = QuickBits + 1; length <= MaxBits; length++)
        {
            if (code < _limits[length])
            {
                at += length;
                return _symbols[(code >> (16 - length)) + _first[length]];
            }
        }

        throw new MalformedFileException("The RAR data has a symbol that is not known.");
    }
}
