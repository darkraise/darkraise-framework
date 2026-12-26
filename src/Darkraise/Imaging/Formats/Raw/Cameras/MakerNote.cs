// Origin: https://dechifro.org/dcraw/dcraw.c (parse_makernote, tiff_get)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>
/// One directory of a maker note. Unlike a TIFF's it may have its own byte order and count its offsets from the note, and
/// damage in it is common: an entry that cannot be read is as good as absent.
/// </summary>
internal sealed class MakerNote
{
    private const int MaxEntries = 1000;
    private const int MaxDepth = 64;
    private const int EntryBytes = 12;
    private const long MaxValues = 65_536;

    // Canon's colour data is the longest entry read, 65,535 numbers of two bytes at most.
    private const long MaxBytes = 2 * MaxValues;
    private const ushort LongType = 4;
    private const ushort IfdType = 13;

    private readonly IByteSource _source;
    private readonly RawDecodeContext _context;
    private readonly long _offset;
    private readonly byte[] _entries;
    private readonly MakerNote? _parent;

    private MakerNote(
        IByteSource source,
        long offset,
        long tiffOffset,
        bool littleEndian,
        byte[] entries,
        MakerNote? parent,
        RawDecodeContext context
    )
    {
        _source = source;
        _offset = offset;
        Base = tiffOffset;
        LittleEndian = littleEndian;
        _entries = entries;
        _parent = parent;
        _context = context;
    }

    /// <summary>
    /// Finds the directory behind a maker's signature, with its byte order and the place its offsets count from: Nikon type 3,
    /// OLYMPUS and OM SYSTEM, OLYMP, PENTAX, AOC, SONY, Panasonic, LEICA, FUJIFILM, Ricoh, EPSON, Samsung and notes
    /// without a signature.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The note's first byte.</param>
    /// <param name="length">The note's bytes.</param>
    /// <param name="tiffOffset">Where the file's TIFF structure starts.</param>
    /// <param name="littleEndian">The file's byte order, for a note that states none.</param>
    /// <param name="make">The maker as <see cref="VendorTiff.Make"/> gives it.</param>
    /// <param name="context">The decode.</param>
    /// <returns>Null when the note has no directory, or one of more than 1,000 entries.</returns>
    public static MakerNote? Open(
        IByteSource source,
        long offset,
        long length,
        long tiffOffset,
        bool littleEndian,
        string make,
        RawDecodeContext context
    )
    {
        const int SignatureBytes = 10;
        const int LongestStart = 20;
        Span<byte> start = stackalloc byte[LongestStart];
        start.Clear();
        if (offset < 0 || offset >= source.Length)
            return null;

        start = start[..(int)Math.Clamp(length, 0, start.Length)];
        source.ReadAt(offset, start);
        if (start.Length < SignatureBytes || IsNoDirectory(start))
            return null;

        if (start.StartsWith("Nikon\0"u8))
        {
            // A TIFF header of its own.
            const ushort TiffMagic = 42;
            if (start.Length < 18 || Order(start[10..]) is not { } order || Read16(start[12..], order) != TiffMagic)
                return null;
            return Read(source, offset + 10 + Read32(start[14..], order), offset + 10, order, null, context);
        }

        if (start.StartsWith("OLYMPUS\0"u8))
            return Own(start[8..], 12);
        if (start.StartsWith("OM SYS"u8))
            return start.Length < 14 ? null : Own(start[12..], 16);
        if (start.StartsWith("PENTAX \0"u8))
            return Own(start[8..], 10);
        if (start.StartsWith("FUJIFILM"u8))
            return Read(source, offset + 12, offset, true, null, context);
        if (start.StartsWith("SONY"u8) || start.StartsWith("Panasonic\0"u8))
            return Read(source, offset + 12, tiffOffset, true, null, context);
        if (
            start.StartsWith("OLYMP\0"u8)
            || start.StartsWith("LEICA"u8)
            || start.StartsWith("Ricoh\0"u8)
            || start.StartsWith("EPSON\0"u8)
        )
        {
            return Read(source, offset + 8, tiffOffset, littleEndian, null, context);
        }

        if (start.StartsWith("AOC\0"u8) || start.StartsWith("QVC\0"u8))
            return Read(source, offset + 6, tiffOffset, Order(start[4..]) ?? littleEndian, null, context);
        return Read(source, offset, make == "Samsung" ? offset : tiffOffset, littleEndian, null, context);

        MakerNote? Own(ReadOnlySpan<byte> order, int directory) =>
            Order(order) is { } little ? Read(source, offset + directory, offset, little, null, context) : null;
    }

    public bool LittleEndian { get; }

    /// <summary>The offset in the file that the note's offsets count from.</summary>
    public long Base { get; }

    /// <summary>Whether the directory has the tag, readable or not.</summary>
    public bool Has(ushort tag) => !Find(tag).IsEmpty;

    /// <summary>
    /// The entry's values of any integer type, a signed one's sign kept; empty when it is absent, of another type, outside
    /// the file or of more than 65,536 values or 128 KiB.
    /// </summary>
    /// <param name="tag">The entry's number.</param>
    /// <param name="most">How many of its first values are read.</param>
    public long[] Integers(ushort tag, int most = int.MaxValue)
    {
        const int LongestInteger = 8;
        (long offset, long length) = Locate(tag);
        ushort type = length == 0 ? (ushort)0 : TypeOf(Find(tag));
        int size = TiffEntry.TypeSize(type);
        if (
            type is not (1 or 3 or LongType or 6 or 8 or 9 or IfdType or 16 or 17 or 18)
            || length / size > MaxValues
            || length > MaxBytes
        )
            return [];

        byte[] bytes = Read(offset, Math.Min(length, (long)most * size));
        long[] values = AllocationHook.Allocate<long>(bytes.Length / size);
        Span<byte> wide = stackalloc byte[LongestInteger];
        for (int i = 0; i < values.Length; i++)
        {
            ReadOnlySpan<byte> stored = bytes.AsSpan(i * size, size);
            bool isNegative = type is 6 or 8 or 9 && (stored[LittleEndian ? size - 1 : 0] & 0x80) != 0;
            wide.Fill(isNegative ? (byte)0xFF : (byte)0);
            stored.CopyTo(LittleEndian ? wide : wide[(LongestInteger - size)..]);
            values[i] = LittleEndian ? BinaryPrimitives.ReadInt64LittleEndian(wide) : BinaryPrimitives.ReadInt64BigEndian(wide);
        }

        return values;
    }

    /// <summary>The entry's bytes, whatever its type; empty as in <see cref="Integers"/>, at most 128 KiB.</summary>
    public byte[] Bytes(ushort tag) =>
        Locate(tag) is (var offset, > 0 and <= MaxBytes and var length) ? Read(offset, length) : [];

    /// <summary>The offset in the file of the entry's bytes and their count; (0, 0) when it is absent.</summary>
    public (long Offset, long Length) Locate(ushort tag)
    {
        const int InlineBytes = 4;
        ReadOnlySpan<byte> entry = Find(tag);
        if (entry.IsEmpty)
            return (0, 0);

        // A type nobody knows counts as bytes.
        long length = Read32(entry[4..], LittleEndian) * (long)Math.Max(TiffEntry.TypeSize(TypeOf(entry)), 1);
        long offset =
            length <= InlineBytes
                ? _offset + sizeof(ushort) + _entries.Length - entry.Length + 8
                : Base + Read32(entry[8..], LittleEndian);
        return length > 0 && length <= _source.Length - offset ? (offset, length) : (0, 0);
    }

    /// <summary>The directory an entry points to or holds, in this one's byte order and base; null when there is none.</summary>
    /// <remarks>Null, too, for one that this one lies in, so that following directories ends.</remarks>
    public MakerNote? Directory(ushort tag)
    {
        (long offset, long length) = Locate(tag);
        if (length == 0)
            return null;

        ReadOnlySpan<byte> entry = Find(tag);
        if (TypeOf(entry) is LongType or IfdType && length == sizeof(uint))
            offset = Base + Read32(entry[8..], LittleEndian);

        int depth = 1;
        for (MakerNote? above = this; above is not null; above = above._parent)
        {
            if (above._offset == offset || ++depth > MaxDepth)
                return null;
        }

        return Read(_source, offset, Base, LittleEndian, this, _context);
    }

    // What Kodak, Casio, Konica and Minolta write there, and Phase One's own structure.
    private static bool IsNoDirectory(ReadOnlySpan<byte> start) =>
        start.StartsWith("KDK"u8)
        || start.StartsWith("VER"u8)
        || start.StartsWith("IIII"u8)
        || start.StartsWith("MMMM"u8)
        || start.StartsWith("KC"u8)
        || start.StartsWith("MLY"u8);

    private static bool? Order(ReadOnlySpan<byte> mark) =>
        mark.StartsWith("II"u8) ? true
        : mark.StartsWith("MM"u8) ? false
        : null;

    // The entries the file has, though the directory may state more.
    private static MakerNote? Read(
        IByteSource source,
        long offset,
        long tiffOffset,
        bool littleEndian,
        MakerNote? parent,
        RawDecodeContext context
    )
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        Span<byte> field = stackalloc byte[sizeof(ushort)];
        if (offset >= source.Length || source.ReadAt(offset, field) < field.Length)
            return null;

        int count = Read16(field, littleEndian);
        long there = (source.Length - offset - field.Length) / EntryBytes;
        if (count is 0 or > MaxEntries || there == 0)
            return null;

        byte[] entries = AllocationHook.Allocate<byte>(Math.Min(count, there) * EntryBytes);
        return source.ReadAt(offset + field.Length, entries) < entries.Length
            ? null
            : new MakerNote(source, offset, tiffOffset, littleEndian, entries, parent, context);
    }

    // The entries from the tag's on.
    private ReadOnlySpan<byte> Find(ushort tag)
    {
        ReadOnlySpan<byte> entries = _entries;
        while (!entries.IsEmpty && Read16(entries, LittleEndian) != tag)
            entries = entries[EntryBytes..];
        return entries;
    }

    private ushort TypeOf(ReadOnlySpan<byte> entry) => Read16(entry[2..], LittleEndian);

    private byte[] Read(long offset, long length)
    {
        byte[] bytes = AllocationHook.Allocate<byte>(length);
        for (int at = 0; at < bytes.Length; at += RawBitReader.WindowBytes)
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            Span<byte> part = bytes.AsSpan(at, Math.Min(RawBitReader.WindowBytes, bytes.Length - at));
            if (_source.ReadAt(offset + at, part) < part.Length)
                throw new MalformedFileException($"The file ends inside the maker note's {length} bytes at {offset}.");
        }

        return bytes;
    }

    private static ushort Read16(ReadOnlySpan<byte> bytes, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private static uint Read32(ReadOnlySpan<byte> bytes, bool littleEndian) =>
        littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);
}
