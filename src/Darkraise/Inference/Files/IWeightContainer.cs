using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>A weight of a file. Names that share one weight have entries with the same <paramref name="Offset"/>.</summary>
/// <param name="Type">The number format.</param>
/// <param name="Shape">The dimensions. The numbers of the last one lie side by side; a scalar has none.</param>
/// <param name="Offset">The first byte in the container, which is not aligned to anything.</param>
/// <param name="Length">The bytes, without the scales.</param>
/// <param name="Scales">The F32 scales of <see cref="TensorType.I8Row"/>, one for each row; null for every other type.</param>
internal sealed record WeightEntry(
    TensorType Type,
    IReadOnlyList<int> Shape,
    long Offset,
    long Length,
    WeightEntry? Scales = null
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

/// <summary>A container that lies in one file. It owns the file once it is made; a constructor that throws leaves it to its caller.</summary>
internal abstract class MappedContainer : IWeightContainer
{
    private readonly MappedFile _file;

    protected MappedContainer(MappedFile file, InferenceLimits limits)
    {
        if (file.Length > limits.MaxFileBytes)
            throw new InferenceLimitExceededException(
                $"The model's file has {file.Length} bytes, and {limits.MaxFileBytes} are allowed."
            );
        _file = file;
    }

    public abstract IReadOnlyDictionary<string, WeightEntry> Weights { get; }

    public ReadOnlySpan<byte> Slice(WeightEntry entry, long offset, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, entry.Length - offset);
        return _file.Slice(entry.Offset + offset, length);
    }

    public void Dispose() => _file.Dispose();
}
