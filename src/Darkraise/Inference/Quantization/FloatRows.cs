using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Quantization;

/// <summary>Reads the little-endian numbers of a file as F32.</summary>
internal static class FloatRows
{
    internal static bool CanRead(TensorType type) => type is TensorType.F32 or TensorType.F16 or TensorType.BF16;

    /// <summary>Turns numbers of 16 or 32 bits into F32, which holds each of them exactly.</summary>
    /// <param name="type">F32, F16 or BF16.</param>
    /// <param name="source">As many numbers as <paramref name="target"/> has.</param>
    /// <param name="target">Where they go.</param>
    internal static void Read(TensorType type, ReadOnlySpan<byte> source, Span<float> target)
    {
        if (source.Length != type.RowBytes(target.Length))
            throw new ArgumentException($"{source.Length} bytes are not {target.Length} numbers of {type}.", nameof(source));
        switch (type)
        {
            case TensorType.F32 when BitConverter.IsLittleEndian:
                source.CopyTo(MemoryMarshal.AsBytes(target));
                break;
            case TensorType.F32:
                for (int i = 0; i < target.Length; i++)
                    target[i] = BinaryPrimitives.ReadSingleLittleEndian(source[(i * 4)..]);
                break;
            case TensorType.F16:
                for (int i = 0; i < target.Length; i++)
                    target[i] = (float)BinaryPrimitives.ReadHalfLittleEndian(source[(i * 2)..]);
                break;
            case TensorType.BF16:
                for (int i = 0; i < target.Length; i++)
                    target[i] = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadUInt16LittleEndian(source[(i * 2)..]) << 16);
                break;
            default:
                throw new ArgumentException($"{type} has no numbers of 16 or 32 bits.", nameof(type));
        }
    }
}
