using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

internal sealed partial class TiffReader
{
    private const int ValueChunkBytes = 4096;

    private delegate T ElementDecoder<T>(ReadOnlySpan<byte> element, ushort type, bool little);

    public ulong[] ReadUInt64s(TiffEntry entry)
    {
        ulong[] values = Allocate<ulong>(entry, IsUnsigned, nameof(ReadUInt64s));
        Fill(entry, values, DecodeUnsigned);
        return values;
    }

    public int ReadUInt64s(TiffEntry entry, Span<ulong> destination) =>
        FillSpan(entry, destination, IsUnsigned, nameof(ReadUInt64s), DecodeUnsigned);

    public long[] ReadInt64s(TiffEntry entry)
    {
        long[] values = Allocate<long>(entry, IsInteger, nameof(ReadInt64s));
        Fill(entry, values, DecodeSigned);
        return values;
    }

    public int ReadInt64s(TiffEntry entry, Span<long> destination) =>
        FillSpan(entry, destination, IsInteger, nameof(ReadInt64s), DecodeSigned);

    public (long Numerator, long Denominator)[] ReadRationals(TiffEntry entry)
    {
        (long, long)[] values = Allocate<(long, long)>(entry, IsRational, nameof(ReadRationals));
        Fill(entry, values, DecodeRational);
        return values;
    }

    public int ReadRationals(TiffEntry entry, Span<(long Numerator, long Denominator)> destination) =>
        FillSpan(entry, destination, IsRational, nameof(ReadRationals), DecodeRational);

    public double[] ReadDoubles(TiffEntry entry)
    {
        double[] values = Allocate<double>(entry, IsNumeric, nameof(ReadDoubles));
        Fill(entry, values, DecodeDouble);
        return values;
    }

    public int ReadDoubles(TiffEntry entry, Span<double> destination) =>
        FillSpan(entry, destination, IsNumeric, nameof(ReadDoubles), DecodeDouble);

    public byte[] ReadBytes(TiffEntry entry)
    {
        long stored = CheckValue(entry, IsKnown, nameof(ReadBytes));
        byte[] bytes = _budget.Allocate<byte>(stored, $"tag 0x{entry.Tag:X4}", entry.EntryOffset);
        CopyStored(entry, 0, bytes);
        return bytes;
    }

    public int ReadBytes(TiffEntry entry, Span<byte> destination)
    {
        long stored = CheckValue(entry, IsKnown, nameof(ReadBytes));
        int n = (int)Math.Min(stored, destination.Length);
        CopyStored(entry, 0, destination[..n]);
        return n;
    }

    public string ReadAscii(TiffEntry entry)
    {
        long stored = CheckValue(entry, static type => type == 2, nameof(ReadAscii));
        byte[] text = _budget.Allocate<byte>(stored, $"tag 0x{entry.Tag:X4}", entry.EntryOffset);
        CopyStored(entry, 0, text);
        int nul = Array.IndexOf(text, (byte)0);
        return Encoding.ASCII.GetString(text, 0, nul < 0 ? text.Length : nul);
    }

    private static bool IsKnown(ushort type) => TiffEntry.TypeSize(type) > 0;

    private static bool IsUnsigned(ushort type) => type is 1 or 3 or 4 or 13 or 16 or 18;

    private static bool IsInteger(ushort type) => IsUnsigned(type) || type is 6 or 8 or 9 or 17;

    private static bool IsRational(ushort type) => type is 5 or 10;

    private static bool IsNumeric(ushort type) => IsInteger(type) || IsRational(type) || type is 11 or 12;

    private T[] Allocate<T>(TiffEntry entry, Func<ushort, bool> accepts, string read)
        where T : unmanaged
    {
        CheckValue(entry, accepts, read);
        return _budget.Allocate<T>((long)entry.Count, $"tag 0x{entry.Tag:X4}", entry.EntryOffset);
    }

    private int FillSpan<T>(
        TiffEntry entry,
        Span<T> destination,
        Func<ushort, bool> accepts,
        string read,
        ElementDecoder<T> decode
    )
    {
        CheckValue(entry, accepts, read);
        int n = (int)Math.Min(entry.Count, (ulong)destination.Length);
        Fill(entry, destination[..n], decode);
        return n;
    }

    // Refuses a type the read does not accept and a value that runs past the source; returns the stored size.
    private long CheckValue(TiffEntry entry, Func<ushort, bool> accepts, string read)
    {
        if (!accepts(entry.Type))
        {
            throw new MalformedFileException(
                $"tag 0x{entry.Tag:X4} at {entry.EntryOffset} has type {entry.Type}, which {read} does not accept."
            );
        }

        UInt128 stored = entry.StoredSize;
        if (entry.IsInline)
        {
            return (long)stored;
        }

        long length = InputLength;
        ulong available = entry.ValueOrOffset >= (ulong)length ? 0 : (ulong)length - entry.ValueOrOffset;
        if (stored > available)
        {
            throw new MalformedFileException(
                $"tag 0x{entry.Tag:X4} value at {entry.ValueOrOffset} declares {stored} bytes, {available} available."
            );
        }

        return (long)stored;
    }

    private void Fill<T>(TiffEntry entry, Span<T> destination, ElementDecoder<T> decode)
    {
        int size = TiffEntry.TypeSize(entry.Type);
        int perChunk = ValueChunkBytes / size;
        Span<byte> chunk = stackalloc byte[ValueChunkBytes];
        for (int start = 0; start < destination.Length; start += perChunk)
        {
            int n = Math.Min(perChunk, destination.Length - start);
            Span<byte> raw = chunk[..(n * size)];
            CopyStored(entry, (long)start * size, raw);
            for (int i = 0; i < n; i++)
            {
                destination[start + i] = decode(raw.Slice(i * size, size), entry.Type, LittleEndian);
            }
        }
    }

    // Copies stored bytes from a byte position inside the value, in chunks with a cancellation check each.
    private void CopyStored(TiffEntry entry, long position, Span<byte> destination)
    {
        if (entry.IsInline)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            Span<byte> field = stackalloc byte[8];
            if (LittleEndian)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(field, entry.ValueOrOffset);
            }
            else if (IsBigTiff)
            {
                BinaryPrimitives.WriteUInt64BigEndian(field, entry.ValueOrOffset);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(field, (uint)entry.ValueOrOffset);
            }

            field.Slice((int)position, destination.Length).CopyTo(destination);
            return;
        }

        for (int done = 0; done < destination.Length; done += ValueChunkBytes)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            int n = Math.Min(ValueChunkBytes, destination.Length - done);
            ReadExactly((long)entry.ValueOrOffset + position + done, destination.Slice(done, n));
        }
    }

    private static ulong DecodeUnsigned(ReadOnlySpan<byte> e, ushort type, bool little) =>
        type switch
        {
            1 => e[0],
            3 => Read16(e, little),
            4 or 13 => Read32(e, little),
            _ => Read64(e, little),
        };

    // A LONG8 or IFD8 above long.MaxValue is clamped, as the reader clamps BigTIFF offsets.
    private static long DecodeSigned(ReadOnlySpan<byte> e, ushort type, bool little) =>
        type switch
        {
            6 => (sbyte)e[0],
            8 => (short)Read16(e, little),
            9 => (int)Read32(e, little),
            17 => (long)Read64(e, little),
            _ => Clamp(DecodeUnsigned(e, type, little)),
        };

    private static (long, long) DecodeRational(ReadOnlySpan<byte> e, ushort type, bool little) =>
        type == 5
            ? ((long)Read32(e, little), (long)Read32(e[4..], little))
            : ((long)(int)Read32(e, little), (long)(int)Read32(e[4..], little));

    private static double DecodeDouble(ReadOnlySpan<byte> e, ushort type, bool little)
    {
        switch (type)
        {
            case 5 or 10:
                (long numerator, long denominator) = DecodeRational(e, type, little);
                return numerator / (double)denominator;
            case 11:
                return BitConverter.Int32BitsToSingle((int)Read32(e, little));
            case 12:
                return BitConverter.Int64BitsToDouble((long)Read64(e, little));
            case 6 or 8 or 9 or 17:
                return DecodeSigned(e, type, little);
            default:
                return DecodeUnsigned(e, type, little);
        }
    }
}
