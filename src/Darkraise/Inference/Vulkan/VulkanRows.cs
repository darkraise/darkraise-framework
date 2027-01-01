using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Vulkan;

/// <summary>
/// How rows lie on the card: as a file has them, one after the other, each filled up so that a shader can read four words at once.
/// </summary>
internal static class VulkanRows
{
    internal const int WordBytes = sizeof(uint);
    private const int WordsPerRead = 4;

    /// <summary>The 32-bit words from one row to the next.</summary>
    internal static uint WordsOf(TensorType type, int columns) =>
        (uint)((type.RowBytes(columns) + WordsPerRead * WordBytes - 1) / (WordsPerRead * WordBytes) * WordsPerRead);

    internal static Int128 BytesOf(TensorType type, int rows, int columns) => (Int128)rows * WordsOf(type, columns) * WordBytes;
}
