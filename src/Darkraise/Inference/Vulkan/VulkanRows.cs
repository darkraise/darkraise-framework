using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Vulkan;

/// <summary>
/// How rows lie on the card: as a file has them, one after the other, each filled up so that a shader can read four words at once.
/// In the types whose blocks are no whole number of four words, and in Q6_K, each row has first the numbers of all blocks, then
/// their fifth bits, and last their scales and offsets.
/// </summary>
internal static class VulkanRows
{
    internal const int WordBytes = sizeof(uint);
    private const int WordsPerRead = 4;

    /// <summary>The 32-bit words from one row to the next.</summary>
    internal static uint WordsOf(TensorType type, int columns) =>
        (uint)((type.RowBytes(columns) + WordsPerRead * WordBytes - 1) / (WordsPerRead * WordBytes) * WordsPerRead);

    internal static Int128 BytesOf(TensorType type, int rows, int columns) => (Int128)rows * WordsOf(type, columns) * WordBytes;

    /// <summary>Whether a shader knows the blocks of a type.</summary>
    internal static bool IsGrouped(TensorType type) => type.BlockColumns() > 1;

    /// <summary>The number of a block type in <c>blocks.glsl</c>.</summary>
    internal static uint FormatOf(TensorType type) =>
        type switch
        {
            TensorType.Q4_0 => 0,
            TensorType.Q5_0 => 1,
            TensorType.Q5_1 => 2,
            TensorType.Q8_0 => 3,
            TensorType.Q4_K => 4,
            TensorType.Q5_K => 5,
            TensorType.Q6_K => 6,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "The type has no blocks."),
        };

    /// <summary>Brings a row into its form on the card.</summary>
    /// <param name="type">The type.</param>
    /// <param name="row">The row as a file has it.</param>
    /// <param name="target">Its place on the card, with what fills it up.</param>
    /// <returns>For a block type, whether every scale and offset is finite; otherwise true.</returns>
    internal static bool Arrange(TensorType type, ReadOnlySpan<byte> row, Span<byte> target)
    {
        target[row.Length..].Clear();
        if (!IsGrouped(type))
        {
            row.CopyTo(target);
            return true;
        }

        int blockBytes = type.BlockBytes(),
            blocks = row.Length / blockBytes;
        bool areFinite = true;
        if (type is TensorType.Q4_K or TensorType.Q5_K)
        {
            row.CopyTo(target);
            for (int i = 0; i < row.Length; i += blockBytes)
                areFinite &= AreFinite(row.Slice(i, 2 * sizeof(ushort)));
            return areFinite;
        }

        // Where the factors, the fifth bits and the numbers of a block start in the file, and how many there are.
        (int factorsAt, int factorBytes, int bitBytes, int numbersAt, int numberBytes) = type switch
        {
            TensorType.Q4_0 => (0, 2, 0, 2, 16),
            TensorType.Q5_0 => (0, 2, 4, 6, 16),
            TensorType.Q5_1 => (0, 4, 4, 8, 16),
            TensorType.Q8_0 => (0, 2, 0, 2, 32),
            _ => (208, 2, 0, 0, 208),
        };
        int bitsStart = blocks * numberBytes,
            factorsStart = bitsStart + blocks * bitBytes;
        for (int b = 0; b < blocks; b++)
        {
            ReadOnlySpan<byte> block = row.Slice(b * blockBytes, blockBytes),
                factors = block.Slice(factorsAt, factorBytes);
            block.Slice(numbersAt, numberBytes).CopyTo(target[(b * numberBytes)..]);
            block.Slice(factorsAt + factorBytes, bitBytes).CopyTo(target[(bitsStart + b * bitBytes)..]);
            factors.CopyTo(target[(factorsStart + b * factorBytes)..]);
            areFinite &= AreFinite(factors);
        }

        return areFinite;
    }

    private static bool AreFinite(ReadOnlySpan<byte> factors)
    {
        foreach (Half factor in MemoryMarshal.Cast<byte, Half>(factors))
        {
            if (!Half.IsFinite(factor))
                return false;
        }

        return true;
    }
}
