using System.Buffers.Binary;

namespace Darkraise.Inference.NGrams;

/// <summary>MurmurHash64A with the seed 0, by which a KenLM file finds a word.</summary>
internal static class MurmurHash
{
    private const ulong Factor = 0xC6A4A7935BD1E995;
    private const int Shift = 47;

    internal static ulong Compute(ReadOnlySpan<byte> data)
    {
        ulong hash = (ulong)data.Length * Factor;
        for (; data.Length >= sizeof(ulong); data = data[sizeof(ulong)..])
        {
            ulong part = BinaryPrimitives.ReadUInt64LittleEndian(data) * Factor;
            hash = (hash ^ ((part ^ (part >> Shift)) * Factor)) * Factor;
        }

        if (data.Length > 0)
        {
            ulong rest = 0;
            for (int i = data.Length - 1; i >= 0; i--)
                rest = (rest << 8) | data[i];
            hash = (hash ^ rest) * Factor;
        }

        hash = (hash ^ (hash >> Shift)) * Factor;
        return hash ^ (hash >> Shift);
    }
}
