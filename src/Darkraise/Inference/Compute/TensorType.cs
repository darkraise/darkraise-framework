namespace Darkraise.Inference.Compute;

/// <summary>The number format of a value's rows.</summary>
internal enum TensorType
{
    F32,
    F16,
    BF16,
    I32,

    /// <summary>Signed bytes with one F32 scale a row: the real number is the byte divided by the scale.</summary>
    I8Row,
    Q4_0,
    Q5_0,
    Q5_1,
    Q8_0,
    Q4_K,
    Q5_K,
    Q6_K,
}

internal static class TensorTypes
{
    /// <summary>The columns that are stored together; a row is a whole number of these blocks.</summary>
    internal static int BlockColumns(this TensorType type) =>
        type switch
        {
            TensorType.Q4_0 or TensorType.Q5_0 or TensorType.Q5_1 or TensorType.Q8_0 => 32,
            TensorType.Q4_K or TensorType.Q5_K or TensorType.Q6_K => 256,
            _ => 1,
        };

    /// <summary>The bytes of one block in a file.</summary>
    internal static int BlockBytes(this TensorType type) =>
        type switch
        {
            TensorType.F32 or TensorType.I32 => 4,
            TensorType.F16 or TensorType.BF16 => 2,
            TensorType.I8Row => 1,
            TensorType.Q4_0 => 18,
            TensorType.Q5_0 => 22,
            TensorType.Q5_1 => 24,
            TensorType.Q8_0 => 34,
            TensorType.Q4_K => 144,
            TensorType.Q5_K => 176,
            TensorType.Q6_K => 210,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown tensor type."),
        };

    /// <summary>The bytes of one row in a file, without the scale of <see cref="TensorType.I8Row"/>.</summary>
    internal static long RowBytes(this TensorType type, int columns) => (long)(columns / type.BlockColumns()) * type.BlockBytes();
}
