using System.Buffers.Binary;
using System.Text;
using System.Text.Unicode;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata;

/// <summary>
/// One entry of an EXIF directory: its tag, TIFF type, count and value bytes in the block's byte order. A large value
/// is left in the source (<see cref="IsDeferred"/>) and read with <see cref="ReadValue"/>. An entry of a type with no
/// known size keeps its stored value field verbatim in <see cref="Value"/>.
/// </summary>
public sealed class ExifEntry
{
    private ExifEntry(
        ushort tag,
        ushort type,
        ulong count,
        ReadOnlyMemory<byte> value,
        bool littleEndian,
        bool isDeferred,
        long valueOffset
    )
    {
        Tag = tag;
        Type = type;
        Count = count;
        Value = value;
        LittleEndian = littleEndian;
        IsDeferred = isDeferred;
        ValueOffset = valueOffset;
    }

    /// <summary>The tag number, such as one of <see cref="ExifTags"/>.</summary>
    public ushort Tag { get; }

    /// <summary>The TIFF type (1 <c>BYTE</c> to 12 <c>DOUBLE</c>, 13 <c>IFD</c>, 16 to 18 for BigTIFF), or an unknown type.</summary>
    public ushort Type { get; }

    /// <summary>The number of values of <see cref="Type"/>.</summary>
    public ulong Count { get; }

    /// <summary><see langword="true"/> when the value was left in the source and <see cref="Value"/> is empty.</summary>
    public bool IsDeferred { get; }

    /// <summary>The offset of the value's bytes in the source the entry was read from, or -1 for an entry not read from one.</summary>
    public long ValueOffset { get; }

    /// <summary>
    /// The value's bytes in the block's byte order; empty when <see cref="IsDeferred"/>; the stored value field for a
    /// type with no known size.
    /// </summary>
    public ReadOnlyMemory<byte> Value { get; }

    internal bool LittleEndian { get; }

    /// <summary>Returns the value's bytes, reading them from <paramref name="source"/> when the entry is deferred.</summary>
    /// <param name="source">The source the entry was read from; used only when the entry is deferred.</param>
    /// <returns>A copy of the value's bytes.</returns>
    /// <exception cref="ImageLimitExceededException">The value is too large for one array.</exception>
    /// <exception cref="MalformedFileException">The source ends before the value does.</exception>
    public byte[] ReadValue(IByteSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsDeferred)
        {
            return Value.ToArray();
        }

        ulong size = (ulong)TiffEntry.TypeSize(Type);
        if (Count > (ulong)Array.MaxLength / size)
        {
            throw new ImageLimitExceededException(
                $"EXIF tag 0x{Tag:X4} holds {Count} values of type {Type}, more than one array can hold."
            );
        }

        // A damaged count must not size an allocation: the value has to fit in the source first.
        if (ValueOffset < 0 || Count * size > (ulong)Math.Max(0, source.Length - ValueOffset))
        {
            throw new MalformedFileException(
                $"EXIF tag 0x{Tag:X4}'s value at offset {ValueOffset} runs past the end of the source."
            );
        }

        var bytes = new byte[(int)(Count * size)];
        int read = 0;
        while (read < bytes.Length)
        {
            int n = source.ReadAt(ValueOffset + read, bytes.AsSpan(read));
            if (n == 0)
            {
                throw new MalformedFileException(
                    $"EXIF tag 0x{Tag:X4}'s value at offset {ValueOffset} runs past the end of the source."
                );
            }

            read += n;
        }

        return bytes;
    }

    /// <summary>Reads a <c>BYTE</c> (1) or <c>UNDEFINED</c> (7) value.</summary>
    /// <param name="values">The bytes, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of one of those types.</returns>
    public bool TryGetBytes(out byte[] values) => TryRead(Type is 1 or 7, 1, static (b, _) => b[0], out values);

    /// <summary>Reads an <c>SBYTE</c> (6) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetSBytes(out sbyte[] values) => TryRead(Type == 6, 1, static (b, _) => (sbyte)b[0], out values);

    /// <summary>
    /// Reads an <c>ASCII</c> (2) value up to its first NUL, as UTF-8 when the bytes are valid UTF-8 and as Latin-1
    /// otherwise.
    /// </summary>
    /// <param name="value">The text, or an empty string when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetAscii(out string value)
    {
        value = "";
        if (Type != 2 || IsDeferred || (ulong)Value.Length != Count)
        {
            return false;
        }

        var bytes = Value.Span;
        int end = bytes.IndexOf((byte)0);
        if (end >= 0)
        {
            bytes = bytes[..end];
        }

        value = Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : Encoding.Latin1.GetString(bytes);
        return true;
    }

    /// <summary>Reads a <c>SHORT</c> (3) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetUInt16s(out ushort[] values) =>
        TryRead(
            Type == 3,
            2,
            static (b, little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(b) : BinaryPrimitives.ReadUInt16BigEndian(b),
            out values
        );

    /// <summary>Reads an <c>SSHORT</c> (8) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetInt16s(out short[] values) =>
        TryRead(
            Type == 8,
            2,
            static (b, little) => little ? BinaryPrimitives.ReadInt16LittleEndian(b) : BinaryPrimitives.ReadInt16BigEndian(b),
            out values
        );

    /// <summary>Reads a <c>LONG</c> (4) or <c>IFD</c> (13) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of one of those types.</returns>
    public bool TryGetUInt32s(out uint[] values) => TryRead(Type is 4 or 13, 4, ReadUInt32, out values);

    /// <summary>Reads an <c>SLONG</c> (9) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetInt32s(out int[] values) =>
        TryRead(Type == 9, 4, static (b, little) => (int)ReadUInt32(b, little), out values);

    /// <summary>Reads a BigTIFF <c>LONG8</c> (16) or <c>IFD8</c> (18) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of one of those types.</returns>
    public bool TryGetUInt64s(out ulong[] values) => TryRead(Type is 16 or 18, 8, ReadUInt64, out values);

    /// <summary>Reads a BigTIFF <c>SLONG8</c> (17) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetInt64s(out long[] values) =>
        TryRead(Type == 17, 8, static (b, little) => (long)ReadUInt64(b, little), out values);

    /// <summary>Reads a <c>RATIONAL</c> (5) value, each numerator and denominator as stored.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetRationals(out (uint Numerator, uint Denominator)[] values) =>
        TryRead(Type == 5, 8, static (b, little) => (ReadUInt32(b, little), ReadUInt32(b[4..], little)), out values);

    /// <summary>Reads an <c>SRATIONAL</c> (10) value, each numerator and denominator as stored.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetSRationals(out (int Numerator, int Denominator)[] values) =>
        TryRead(Type == 10, 8, static (b, little) => ((int)ReadUInt32(b, little), (int)ReadUInt32(b[4..], little)), out values);

    /// <summary>Reads a <c>FLOAT</c> (11) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetSingles(out float[] values) =>
        TryRead(Type == 11, 4, static (b, little) => BitConverter.UInt32BitsToSingle(ReadUInt32(b, little)), out values);

    /// <summary>Reads a <c>DOUBLE</c> (12) value.</summary>
    /// <param name="values">The values, or an empty array when this returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when the entry is loaded and of that type.</returns>
    public bool TryGetDoubles(out double[] values) =>
        TryRead(Type == 12, 8, static (b, little) => BitConverter.UInt64BitsToDouble(ReadUInt64(b, little)), out values);

    // A loaded entry built from value bytes in the given byte order (big-endian unless stated). For a type with no
    // known size, value is the stored value field.
    internal static ExifEntry Create(ushort tag, ushort type, uint count, byte[] value, bool littleEndian = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        int size = TiffEntry.TypeSize(type);
        if (size > 0 && (ulong)value.Length != count * (ulong)size)
        {
            throw new ArgumentException(
                $"{count} values of type {type} take {count * (ulong)size} bytes, not {value.Length}.",
                nameof(value)
            );
        }

        return new ExifEntry(tag, type, count, (byte[])value.Clone(), littleEndian, isDeferred: false, valueOffset: -1);
    }

    internal static ExifEntry Loaded(
        ushort tag,
        ushort type,
        ulong count,
        ReadOnlyMemory<byte> value,
        long valueOffset,
        bool littleEndian
    ) => new(tag, type, count, value, littleEndian, isDeferred: false, valueOffset);

    internal static ExifEntry Deferred(ushort tag, ushort type, ulong count, long valueOffset, bool littleEndian) =>
        new(tag, type, count, ReadOnlyMemory<byte>.Empty, littleEndian, isDeferred: true, valueOffset);

    // The same entry with its value in the other byte order when it differs. A type with no known size has no
    // element boundaries to swap, so its value field is kept as it is.
    internal ExifEntry InByteOrder(bool littleEndian)
    {
        if (littleEndian == LittleEndian)
        {
            return this;
        }

        if (IsDeferred)
        {
            throw new ArgumentException(
                $"EXIF tag 0x{Tag:X4}'s value is in the source, so it cannot change byte order.",
                nameof(littleEndian)
            );
        }

        int unit = Type is 5 or 10 ? 4 : TiffEntry.TypeSize(Type);
        var bytes = Value.ToArray();
        if (unit > 1)
        {
            for (int i = 0; i + unit <= bytes.Length; i += unit)
            {
                bytes.AsSpan(i, unit).Reverse();
            }
        }

        return new ExifEntry(Tag, Type, Count, bytes, littleEndian, isDeferred: false, ValueOffset);
    }

    private delegate T ElementReader<out T>(ReadOnlySpan<byte> bytes, bool littleEndian);

    private bool TryRead<T>(bool typeMatches, int size, ElementReader<T> read, out T[] values)
    {
        values = [];
        if (!typeMatches || IsDeferred || Value.Length % size != 0 || (ulong)(Value.Length / size) != Count)
        {
            return false;
        }

        var span = Value.Span;
        var result = new T[span.Length / size];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = read(span.Slice(i * size, size), LittleEndian);
        }

        values = result;
        return true;
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> b, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(b) : BinaryPrimitives.ReadUInt32BigEndian(b);

    private static ulong ReadUInt64(ReadOnlySpan<byte> b, bool little) =>
        little ? BinaryPrimitives.ReadUInt64LittleEndian(b) : BinaryPrimitives.ReadUInt64BigEndian(b);
}
