using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>
/// A weight of a file. Names that share one weight have entries with the same <paramref name="Offset"/>, which a weight without
/// bytes can have too.
/// </summary>
/// <param name="Type">The number format.</param>
/// <param name="Shape">The dimensions. The numbers of the last one lie side by side; a scalar has none.</param>
/// <param name="Offset">The first byte in the container, which is not aligned to anything.</param>
/// <param name="Length">The bytes, without the scales.</param>
/// <param name="Scales">The F32 scales of <see cref="TensorType.I8Row"/>, one for each row; null for every other type.</param>
/// <param name="IsTransposed">
/// Whether the numbers of a column lie side by side instead of those of a row. Only matrices of F32, F16 and BF16 can.
/// </param>
internal sealed record WeightEntry(
    TensorType Type,
    IReadOnlyList<int> Shape,
    long Offset,
    long Length,
    WeightEntry? Scales = null,
    bool IsTransposed = false
)
{
    /// <summary>The most dimensions that a file may give a weight.</summary>
    internal const int MaxRank = 8;

    /// <summary>The numbers of a shape, or -1 when they are more than any file holds.</summary>
    internal static long CountOf(ReadOnlySpan<int> shape)
    {
        long count = 1;
        foreach (int dimension in shape)
        {
            if (dimension != 0 && count > long.MaxValue / sizeof(double) / dimension)
                return -1;
            count *= dimension;
        }

        return count;
    }
}

/// <summary>The weights of a model's file, by the names that the file gives them.</summary>
internal interface IWeightContainer : IDisposable
{
    IReadOnlyDictionary<string, WeightEntry> Weights { get; }

    /// <summary>Bytes of a weight, or of its scales, little-endian and without a copy. They live as long as the container.</summary>
    ReadOnlySpan<byte> Slice(WeightEntry entry, long offset, int length);
}

/// <summary>
/// A container that lies in one file, or in several whose bytes are counted as if they followed one another. It owns the files
/// once it is made; a constructor that throws leaves them to its caller.
/// </summary>
internal abstract class MappedContainer : IWeightContainer
{
    private readonly MappedFile[] _files;
    private readonly long[] _starts;

    protected MappedContainer(MappedFile file, InferenceLimits limits)
        : this([file], limits) { }

    protected MappedContainer(IReadOnlyList<MappedFile> files, InferenceLimits limits)
    {
        _files = [.. files];
        _starts = new long[_files.Length];
        long start = 0;
        for (int i = 0; i < _files.Length; i++)
        {
            if (_files[i].Length > limits.MaxFileBytes)
                throw new InferenceLimitExceededException(
                    $"The model's file has {_files[i].Length} bytes, and {limits.MaxFileBytes} are allowed."
                );
            _starts[i] = start;
            start += _files[i].Length;
        }
    }

    public abstract IReadOnlyDictionary<string, WeightEntry> Weights { get; }

    public ReadOnlySpan<byte> Slice(WeightEntry entry, long offset, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, entry.Length - offset);
        int file = Array.BinarySearch(_starts, entry.Offset);
        if (file < 0)
            file = ~file - 1;
        return _files[file].Slice(entry.Offset - _starts[file] + offset, length);
    }

    public void Dispose()
    {
        foreach (MappedFile file in _files)
            file.Dispose();
    }

    /// <summary>The place of a file's first byte in the container.</summary>
    protected long StartOf(int file) => _starts[file];

    /// <summary>What a file is, for the errors.</summary>
    protected string KindOf(string format, int file) =>
        _files.Length == 1 ? format : $"{format} {file + 1} of {_files.Length} of the model";
}
