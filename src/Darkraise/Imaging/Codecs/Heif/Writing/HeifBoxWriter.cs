// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/stream.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heif.Writing;

// A growable big-endian buffer of ISOBMFF boxes. A box is opened with its size unknown and closed once its content is
// written, which patches the 32-bit size in place, as libavif's avifRWStreamWriteBox and avifRWStreamFinishBox do.
internal sealed class HeifBoxWriter
{
    private byte[] _buffer = new byte[1024];

    internal int Offset { get; private set; }

    internal ReadOnlySpan<byte> Written => _buffer.AsSpan(0, Offset);

    internal int BeginBox(string type)
    {
        int start = Offset;
        WriteU32(0);
        WriteFourCc(type);
        return start;
    }

    internal int BeginFullBox(string type, byte version, uint flags)
    {
        int start = BeginBox(type);
        WriteU32(((uint)version << 24) | (flags & 0x00FF_FFFF));
        return start;
    }

    internal void FinishBox(int start)
    {
        long size = Offset - start;
        if (size > uint.MaxValue)
            throw new ArgumentException($"A box of {size} bytes is past the 4 GiB its size field holds.");
        BinaryPrimitives.WriteUInt32BigEndian(_buffer.AsSpan(start), (uint)size);
    }

    internal void WriteU8(int value) => Reserve(1)[0] = (byte)value;

    internal void WriteU16(int value) => BinaryPrimitives.WriteUInt16BigEndian(Reserve(2), (ushort)value);

    internal void WriteU32(uint value) => BinaryPrimitives.WriteUInt32BigEndian(Reserve(4), value);

    internal void WriteU64(ulong value) => BinaryPrimitives.WriteUInt64BigEndian(Reserve(8), value);

    internal void PatchU64(int offset, ulong value) => BinaryPrimitives.WriteUInt64BigEndian(_buffer.AsSpan(offset), value);

    internal void WriteBytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Reserve(bytes.Length));

    internal void WriteFourCc(string type)
    {
        Span<byte> target = Reserve(4);
        for (int i = 0; i < 4; i++)
            target[i] = (byte)type[i];
    }

    // A utf8string with its terminating zero.
    internal void WriteString(string text)
    {
        Span<byte> target = Reserve(text.Length + 1);
        for (int i = 0; i < text.Length; i++)
            target[i] = (byte)text[i];
        target[^1] = 0;
    }

    internal void PatchU32(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(_buffer.AsSpan(offset), value);

    internal void CopyTo(Stream output) => output.Write(_buffer, 0, Offset);

    internal byte[] ToArray() => _buffer.AsSpan(0, Offset).ToArray();

    private Span<byte> Reserve(int count)
    {
        if (count > _buffer.Length - Offset)
        {
            long needed = (long)Offset + count;
            if (needed > Array.MaxLength)
                throw new ArgumentException($"A file of {needed} bytes is past the largest array.");
            byte[] larger = AllocationHook.Allocate<byte>(Math.Min(Array.MaxLength, Math.Max(needed, (long)_buffer.Length * 2)));
            Written.CopyTo(larger);
            _buffer = larger;
        }

        Span<byte> span = _buffer.AsSpan(Offset, count);
        Offset += count;
        return span;
    }
}
