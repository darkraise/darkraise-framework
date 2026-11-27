using System.Buffers.Binary;
using CoreCrc32 = Darkraise.IO.Crc32;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// Rewrites every PNG chunk frame's CRC over its type and data, so a mutation inside a critical chunk reaches the
/// decoder past its CRC check. It walks the frames as <c>PngChunkReader</c> does and stops where the reader would.
/// </summary>
public static class PngCrcRepair
{
    private const int SignatureBytes = 8;
    private const int FrameOverhead = 12;

    /// <summary>A copy of <paramref name="file"/> with each whole frame's CRC rewritten; never throws.</summary>
    public static byte[] Repair(ReadOnlySpan<byte> file)
    {
        byte[] output = file.ToArray();
        long pos = SignatureBytes;
        while (output.Length - pos >= FrameOverhead)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(output.AsSpan((int)pos));
            if (length > output.Length - pos - FrameOverhead)
                break;
            int start = (int)pos;
            int dataLength = (int)length;
            uint crc = CoreCrc32.Compute(output.AsSpan(start + 4, 4), output.AsSpan(start + 8, dataLength));
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(start + 8 + dataLength), crc);
            pos += FrameOverhead + (long)dataLength;
        }
        return output;
    }
}
