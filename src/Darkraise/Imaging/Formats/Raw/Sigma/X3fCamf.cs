// Origin: https://github.com/Kalpanika/x3f (src/x3f_io.c, src/x3f_meta.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>The numbers of an entry in <see cref="X3fCamf"/>.</summary>
internal enum X3fNumber
{
    /// <summary>32-bit floats.</summary>
    Float,

    /// <summary>Signed words.</summary>
    Signed,

    /// <summary>Unsigned numbers of one, two or four bytes.</summary>
    Unsigned,
}

/// <summary>
/// The camera's settings of an X3F file, its CAMF section, unscrambled: named matrices and named lists of names. Nothing of an
/// entry is read, and no memory taken for it, before somebody asks for it by its name and size.
/// </summary>
internal sealed class X3fCamf
{
    private const uint List = 0x5062_4D43;
    private const uint Text = 0x5462_4D43;
    private const uint Matrix = 0x4D62_4D43;
    private const int EntryHeaderBytes = 20;

    private readonly byte[] _data;

    private X3fCamf(byte[] data) => _data = data;

    /// <summary>The memory the settings take.</summary>
    public int Bytes => _data.Length;

    /// <summary>Unscrambles the section's data.</summary>
    /// <exception cref="UnsupportedFormatException">It is scrambled in an unknown way.</exception>
    /// <exception cref="MalformedFileException">It is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">It holds more than <see cref="DecodeLimits.MaxMetadataBytes"/>.</exception>
    public static X3fCamf Read(IByteSource source, X3fSection section, RawDecodeContext context)
    {
        uint type = section.Fields[0];
        long size = type == 2 ? section.DataLength : section.Fields[1];
        // A code has at least one bit, and no more than twelve come out for it.
        if (type is 4 or 5 && size > section.DataLength * 12)
            throw new MalformedFileException($"{section.DataLength} bytes of X3F settings do not hold {size}.");
        long most = Math.Min(context.Limits.MaxMetadataBytes, context.Limits.MaxDecompressedBytes);
        if (size > most)
            throw new ImageLimitExceededException($"The settings of the X3F file take {size} bytes; the limit is {most}.");

        return new X3fCamf(
            type switch
            {
                2 => Decrypt(source, section),
                4 => DecodeWords(source, section, (int)size, context.CancellationToken),
                5 => DecodeBytes(source, section, (int)size, context.CancellationToken),
                _ => throw new UnsupportedFormatException($"The settings of the X3F file are of type {type}, which is not read."),
            }
        );
    }

    /// <summary>
    /// The numbers of the first matrix of this name, or empty when there is none or when it has other sizes or numbers of
    /// another kind.
    /// </summary>
    /// <exception cref="MalformedFileException">The matrix does not lie in its entry.</exception>
    public double[] Numbers(string name, X3fNumber kind, params ReadOnlySpan<int> sizes)
    {
        const int MatrixHeaderBytes = 12;
        const int SizeBytes = 12;
        ReadOnlySpan<byte> entry = Find(name, Matrix, out int value);
        if (entry.IsEmpty)
            return [];
        ReadOnlySpan<byte> matrix = entry[value..];
        if (matrix.Length < MatrixHeaderBytes)
            throw Damaged(name);
        (X3fNumber stored, int bytes) = X3fDirectory.U32(matrix) switch
        {
            0 => (X3fNumber.Signed, 2),
            1 or 2 => (X3fNumber.Unsigned, 4),
            3 => (X3fNumber.Float, 4),
            5 => (X3fNumber.Unsigned, 1),
            6 => (X3fNumber.Unsigned, 2),
            _ => default,
        };
        if (bytes == 0 || stored != kind || X3fDirectory.U32(matrix[4..]) != sizes.Length)
            return [];

        uint offset = X3fDirectory.U32(matrix[8..]);
        matrix = matrix[MatrixHeaderBytes..];
        if (matrix.Length < sizes.Length * SizeBytes)
            throw Damaged(name);
        int count = 1;
        for (int i = 0; i < sizes.Length; i++)
        {
            if (X3fDirectory.U32(matrix[(i * SizeBytes)..]) != sizes[i])
                return [];
            count *= sizes[i];
        }

        if (offset > entry.Length || entry.Length - offset < count * bytes)
            throw Damaged(name);
        ReadOnlySpan<byte> data = entry[(int)offset..];
        double[] numbers = new double[count];
        for (int i = 0; i < numbers.Length; i++)
        {
            ReadOnlySpan<byte> number = data.Slice(i * bytes, bytes);
            numbers[i] = (stored, bytes) switch
            {
                (X3fNumber.Float, _) => BinaryPrimitives.ReadSingleLittleEndian(number),
                (X3fNumber.Signed, _) => BinaryPrimitives.ReadInt16LittleEndian(number),
                (_, 4) => X3fDirectory.U32(number),
                (_, 2) => BinaryPrimitives.ReadUInt16LittleEndian(number),
                _ => number[0],
            };
        }

        return numbers;
    }

    /// <summary>The unsigned number of this name, or null.</summary>
    /// <exception cref="MalformedFileException">The entry is damaged.</exception>
    public uint? Unsigned(string name) => Numbers(name, X3fNumber.Unsigned, 1) is [var number] ? (uint)number : null;

    /// <summary>Whether there is a list of this name.</summary>
    /// <exception cref="MalformedFileException">An entry before it is damaged.</exception>
    public bool HasList(string name) => !Find(name, List, out _).IsEmpty;

    /// <summary>What a list calls <paramref name="key"/>, or null when there is no such list or it does not hold the key.</summary>
    /// <exception cref="MalformedFileException">The list is damaged.</exception>
    public string? Look(string list, string key)
    {
        const int ListHeaderBytes = 8;
        const int PairBytes = 8;
        ReadOnlySpan<byte> entry = Find(list, List, out int value);
        if (entry.IsEmpty)
            return null;
        ReadOnlySpan<byte> pairs = entry[value..];
        if (pairs.Length < ListHeaderBytes || X3fDirectory.U32(pairs) > (pairs.Length - ListHeaderBytes) / PairBytes)
            throw Damaged(list);
        uint count = X3fDirectory.U32(pairs);
        uint offset = X3fDirectory.U32(pairs[4..]);
        pairs = pairs[ListHeaderBytes..];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> pair = pairs[(i * PairBytes)..];
            if (IsAt(entry, offset + (long)X3fDirectory.U32(pair), key))
            {
                long named = offset + (long)X3fDirectory.U32(pair[4..]);
                return named < entry.Length ? X3fDirectory.Ascii(entry[(int)named..]) : throw Damaged(list);
            }
        }

        return null;
    }

    // The first entry of the name, from its own first byte, on which its offsets count; empty when that is of another kind.
    private ReadOnlySpan<byte> Find(string name, uint kind, out int value)
    {
        for (ReadOnlySpan<byte> rest = _data; rest.Length >= EntryHeaderBytes; )
        {
            uint identifier = X3fDirectory.U32(rest);
            if (identifier is not (List or Text or Matrix))
                break;
            uint size = X3fDirectory.U32(rest[8..]);
            if (size < EntryHeaderBytes || size > rest.Length)
                break;

            ReadOnlySpan<byte> entry = rest[..(int)size];
            if (IsAt(entry, X3fDirectory.U32(rest[12..]), name))
            {
                uint at = X3fDirectory.U32(rest[16..]);
                if (identifier != kind)
                    break;
                value = at <= size ? (int)at : throw Damaged(name);
                return entry;
            }

            rest = rest[(int)size..];
        }

        value = 0;
        return [];
    }

    private static bool IsAt(ReadOnlySpan<byte> entry, long offset, string name)
    {
        if (offset + name.Length >= entry.Length || entry[(int)offset + name.Length] != 0)
            return false;
        ReadOnlySpan<byte> stored = entry.Slice((int)offset, name.Length);
        for (int i = 0; i < stored.Length; i++)
        {
            if (stored[i] != name[i])
                return false;
        }

        return true;
    }

    private static MalformedFileException Damaged(string name) => new($"The entry {name} in the X3F file's settings is damaged.");

    // Type 2, of the SD9 to the SD14 and the x530: a stream of numbers hides the bytes.
    private static byte[] Decrypt(IByteSource source, X3fSection section)
    {
        byte[] data = CodecBuffers.Allocate((int)section.DataLength);
        if (source.ReadAt(section.DataOffset, data) < data.Length)
            throw new MalformedFileException("The X3F file ends inside its settings.");

        uint key = section.Fields[4];
        for (int i = 0; i < data.Length; i++)
        {
            key = unchecked(key * 1597 + 51749) % 244944;
            uint part = (uint)(key * 301593171L >> 24);
            data[i] ^= (byte)(unchecked(((key << 8) - part >> 1) + part) >> 17);
        }

        return data;
    }

    // Type 4, with the picture's own coding: the numbers of a block of rows, twelve bits of each.
    private static byte[] DecodeWords(IByteSource source, X3fSection section, int size, CancellationToken cancellationToken)
    {
        (X3fCodes codes, X3fBitReader reader) = Open(source, section, cancellationToken);
        using (reader)
        {
            byte[] data = CodecBuffers.Allocate(size);
            data.AsSpan().Clear();
            (int start, uint columns, uint rows) = ((int)section.Fields[2], section.Fields[3], section.Fields[4]);
            int numbers = (int)Math.Min((ulong)columns * rows, ((ulong)size * 2 + 2) / 3);
            Span<int> starts = [start, start, start, start];
            Span<int> last = stackalloc int[2];
            (uint column, uint row) = (0, 0);
            for (int i = 0; i < numbers; )
            {
                X3fBits bits = reader.Run();
                for (int end = Math.Min(i + RunCodes, numbers); i < end; i++)
                {
                    int side = (int)(column & 1);
                    ref int above = ref starts[(int)(row & 1) * 2 + side];
                    int number = unchecked((column < 2 ? above : last[side]) + bits.Difference(codes));
                    last[side] = number;
                    if (column < 2)
                        above = number;
                    Put(data, i, number);
                    if (++column == columns)
                        (column, row) = (0, row + 1);
                }

                reader.Leave(bits);
            }

            return data;
        }
    }

    private static void Put(byte[] data, int place, int number)
    {
        int at = place / 2 * 3;
        if ((place & 1) == 0)
        {
            data[at] = (byte)(number >> 4);
            if (at + 1 < data.Length)
                data[at + 1] = (byte)(number << 4);
            return;
        }

        data[at + 1] |= (byte)(number >> 8 & 0x0F);
        if (at + 2 < data.Length)
            data[at + 2] = (byte)number;
    }

    // Type 5, of the Quattros: a difference for each byte.
    private static byte[] DecodeBytes(IByteSource source, X3fSection section, int size, CancellationToken cancellationToken)
    {
        (X3fCodes codes, X3fBitReader reader) = Open(source, section, cancellationToken);
        using (reader)
        {
            byte[] data = CodecBuffers.Allocate(size);
            int number = (int)section.Fields[2];
            for (int i = 0; i < data.Length; )
            {
                X3fBits bits = reader.Run();
                for (int end = Math.Min(i + RunCodes, data.Length); i < end; i++)
                    data[i] = (byte)(number = unchecked(number + bits.Difference(codes)));
                reader.Leave(bits);
            }

            return data;
        }
    }

    private const int RunCodes = 4096;

    // The table of the codes, the bytes of the data at 28, and the data at 32.
    private static (X3fCodes Codes, X3fBitReader Reader) Open(
        IByteSource source,
        X3fSection section,
        CancellationToken cancellationToken
    )
    {
        const int SizeOffset = 28;
        Span<byte> head = stackalloc byte[SizeOffset + sizeof(uint)];
        if (section.DataLength <= head.Length || source.ReadAt(section.DataOffset, head) < head.Length)
            throw new MalformedFileException("The settings of the X3F file end before their data.");

        X3fCodes codes = X3fCodes.ReadPairs(head[..SizeOffset], out _);
        long length = Math.Min(X3fDirectory.U32(head[SizeOffset..]), section.DataLength - head.Length);
        return (
            codes,
            new X3fBitReader(
                source,
                section.DataOffset + head.Length,
                length,
                (long)RunCodes * codes.MostWithDifference,
                cancellationToken
            )
        );
    }
}
