namespace Darkraise.Inference.Cpu;

/// <summary>
/// Some neighbouring columns of one value head, over the rows of one text. The matrix has a row for each column of a key, one
/// after the other without gaps. No pointer has to be aligned.
/// </summary>
internal unsafe struct DeltaRows
{
    /// <summary>The columns that a kernel works on at once. Only the last ones of a head can be fewer.</summary>
    internal const int MostColumns = 16;

    /// <summary>The matrix before the first row, which is only read.</summary>
    internal float* Source;

    /// <summary>Where the matrix after the last row goes; the source itself, or a place that has nothing of it.</summary>
    internal float* Target;

    /// <summary>The rows of the text, at least one.</summary>
    internal int Rows;

    /// <summary>The columns of a key, which are the rows of the matrix.</summary>
    internal int Width;

    /// <summary>The columns of the matrix, at most <see cref="MostColumns"/>.</summary>
    internal int Columns;

    /// <summary>The queries of the first row, at the first column of the head.</summary>
    internal float* Queries;

    internal int QueryStride;

    /// <summary>The keys of the first row, at the first column of the head.</summary>
    internal float* Keys;

    internal int KeyStride;

    /// <summary>The values of the first row, at the first column that is worked on.</summary>
    internal float* Values;

    internal int ValueStride;

    /// <summary>How much of the first row is learned.</summary>
    internal float* Writes;

    internal int WriteStride;

    /// <summary>What the matrix is multiplied with before the first row is learned.</summary>
    internal float* Factors;

    internal int FactorStride;

    /// <summary>Where the first row of the result goes, at the first column that is worked on.</summary>
    internal float* Result;

    internal int ResultStride;
}
