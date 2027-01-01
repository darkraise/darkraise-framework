namespace Darkraise.Inference.Cpu;

/// <summary>
/// Neighbouring heads of some query rows that look at the same number of keys. No pointer has to be aligned but that of the
/// scores.
/// </summary>
internal unsafe struct AttentionRows
{
    /// <summary>The queries of the first row, at the columns of the first head.</summary>
    internal float* Queries;

    /// <summary>The columns from one query row to the next.</summary>
    internal int QueryStride;

    /// <summary>The number of query rows.</summary>
    internal int Rows;

    /// <summary>The key rows, F32 or F16, at the columns of the first head.</summary>
    internal void* Keys;

    /// <summary>The value rows, of the same type.</summary>
    internal void* Values;

    /// <summary>The columns from one key row to the next.</summary>
    internal int KeyStride;

    /// <summary>The columns from one value row to the next.</summary>
    internal int ValueStride;

    /// <summary>For each query row the first key and the number of keys, which is the same for all.</summary>
    internal int* Ranges;

    /// <summary>The numbers of the key rows, into which the ranges point; null when they are those numbers themselves.</summary>
    internal int* Table;

    /// <summary>The number of heads.</summary>
    internal int Heads;

    /// <summary>How many heads share the columns of a key, from the first one on.</summary>
    internal int HeadsPerKey;

    /// <summary>The columns of a head.</summary>
    internal int Width;

    /// <summary>What a score is multiplied with.</summary>
    internal float Scale;

    /// <summary>Room for <see cref="ScoreNumbers"/> numbers.</summary>
    internal float* Scores;

    /// <summary>Where the first head of the first row goes.</summary>
    internal float* Result;

    /// <summary>The columns from one row of the result to the next.</summary>
    internal int ResultStride;

    /// <summary>The keys that each row looks at.</summary>
    internal readonly int Count => Ranges[1];

    /// <summary>The scores of a head, filled up to whole vectors of any width.</summary>
    internal static long ScoreStride(long count) => (count + 15) & -16;

    /// <summary>What a kernel needs for its scores, and for one number more for each head and row.</summary>
    internal static long ScoreNumbers(long rows, long heads, long count) => ScoreStride(rows * heads * (ScoreStride(count) + 1));

    /// <summary>The first column of the keys and values of a head.</summary>
    internal readonly int KeyColumn(int head) => (HeadsPerKey == 1 ? head : head / HeadsPerKey) * Width;

    /// <summary>The number of a key row.</summary>
    internal readonly long KeyRow(int row, int key)
    {
        int place = Ranges[2 * row] + key;
        return Table is null ? place : Table[place];
    }
}
