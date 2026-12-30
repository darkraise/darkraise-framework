using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Ocr.Models;

/// <summary>What the words of a graph are.</summary>
internal enum WordGraphKind
{
    Punctuation,
    Words,
    Numbers,
}

/// <summary>Words as paths through a graph whose edges are characters, after <c>SquishedDawg</c> of Tesseract 5.5.0.</summary>
internal sealed class WordGraph
{
    internal const long None = -1;

    /// <summary>Stands for a whole word in the graph of punctuation, and for any digit in that of numbers.</summary>
    internal const int Pattern = 0;

    private const int Magic = 42;

    private readonly long[] _edges;
    private readonly int _flagBit;
    private readonly long _letterMask;
    private readonly int _rootEdges;
    private readonly int _mostEdges;

    internal WordGraph(ReadOnlySpan<byte> part, WordGraphKind kind)
    {
        Kind = kind;
        var reader = new ModelReader(part);
        if (reader.ReadInt16() != Magic)
            throw new MalformedFileException("The OCR model is damaged: a list of words cannot be read.");
        int characters = reader.ReadInt32();
        int count = reader.ReadCount(8);
        if (characters is <= 0 or > 1 << 24 || count == 0)
            throw new MalformedFileException("The OCR model is damaged: a list of words is empty.");
        _mostEdges = characters + 1;
        // As many bits as the number of characters needs.
        _flagBit = 32 - BitOperations.LeadingZeroCount((uint)characters);
        _letterMask = (1L << _flagBit) - 1;
        _edges = new long[count];
        ReadOnlySpan<byte> edges = reader.Take(8L * count);
        for (int i = 0; i < count; i++)
            _edges[i] = BinaryPrimitives.ReadInt64LittleEndian(edges[(8 * i)..]);
        while (_rootEdges < count && !IsLast(_rootEdges++)) { }
    }

    internal WordGraphKind Kind { get; }

    internal bool IsEndOfWord(long edge) => (_edges[edge] >> _flagBit & 4) != 0;

    /// <summary>The place whose edges follow an edge; <see cref="None"/> behind the last character of all words.</summary>
    internal long After(long edge)
    {
        if (edge == None)
            return 0;
        long node = (long)((ulong)_edges[edge] >> _flagBit + 3);
        return node == 0 || node >= _edges.Length ? None : node;
    }

    /// <summary>Finds the edge of a character among those of a place; <see cref="None"/> when there is none.</summary>
    internal long Find(long node, int character)
    {
        if (node == None)
            return None;
        if (node != 0)
        {
            long end = Math.Min(node + _mostEdges, _edges.Length);
            for (long edge = node; edge < end; edge++)
            {
                if ((_edges[edge] & _letterMask) == character)
                    return edge;
                if (IsLast(edge))
                    break;
            }

            return None;
        }

        // The edges of the first place are in the order of their characters.
        int low = 0,
            high = _rootEdges - 1;
        while (low <= high)
        {
            int middle = low + high >> 1;
            long found = _edges[middle] & _letterMask;
            if (found == character)
                return middle;
            if (found < character)
                low = middle + 1;
            else
                high = middle - 1;
        }

        return None;
    }

    private bool IsLast(long edge) => (_edges[edge] >> _flagBit & 1) != 0;
}
