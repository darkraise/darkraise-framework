using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Models.Fbx;

/// <summary>
/// Parses the record tree of a binary FBX file: a 27-byte header with the version, then records whose offsets are 32-bit
/// before version 7500 and 64-bit from it. Every count and size is checked against the file and the limits before it
/// is allocated; an array's inflated size is its declared length, so a compressed array cannot grow past it.
/// </summary>
internal sealed class FbxParser
{
    public const int HeaderLength = 27;
    private const byte PresetDictionaryFlag = 0x20;

    private static readonly byte[] Magic = "Kaydara FBX Binary  \0"u8.ToArray();

    private readonly byte[] _data;
    private readonly ModelBudget _budget;
    private readonly CancellationToken _cancellationToken;
    private readonly bool _wide;
    private long _records;

    private FbxParser(byte[] data, int version, ModelBudget budget, CancellationToken cancellationToken)
    {
        _data = data;
        _budget = budget;
        _cancellationToken = cancellationToken;
        Version = version;
        _wide = version >= 7500;
    }

    public int Version { get; }

    /// <summary>Whether <paramref name="header"/> starts with the binary FBX magic.</summary>
    /// <summary>Whether <paramref name="header"/>, at least 16 bytes, starts with the binary FBX magic.</summary>
    public static bool IsBinary(ReadOnlySpan<byte> header) =>
        header.Length >= 16 && header[..16].SequenceEqual(Magic.AsSpan(0, 16));

    /// <summary>Whether <paramref name="header"/> looks like an ASCII FBX file: a comment line or a header record.</summary>
    public static bool IsAscii(ReadOnlySpan<byte> header)
    {
        header = header.TrimStart(" \t\r\n"u8);
        return header.StartsWith("; FBX"u8) || header.StartsWith("FBXHeaderExtension"u8);
    }

    /// <summary>Parses <paramref name="data"/>: its version and its top-level records.</summary>
    public static (int Version, FbxNode[] Roots) Parse(byte[] data, ModelBudget budget, CancellationToken cancellationToken)
    {
        if (data.Length < HeaderLength || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            if (IsAscii(data.AsSpan(0, Math.Min(data.Length, 64))))
                throw new UnsupportedFormatException("ASCII FBX files are not supported; only binary FBX is.");
            throw FbxNode.Malformed("the binary header is missing");
        }

        int version = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(23));
        if (version is < 7000 or >= 8000)
            throw new UnsupportedFormatException($"FBX version {version} is not supported; versions 7000 to 7999 are.");
        var parser = new FbxParser(data, version, budget, cancellationToken);
        long position = HeaderLength;
        FbxNode[] roots = parser.ReadList(ref position, data.Length, depth: 0, topLevel: true);
        return (version, roots);
    }

    private int NullRecordLength => _wide ? 25 : 13;

    private FbxNode[] ReadList(ref long position, long end, int depth, bool topLevel)
    {
        ModelBudget.Check(depth, _budget.Limits.MaxNestingDepth, "levels of nested FBX records");
        var nodes = new List<FbxNode>();
        while (true)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            // The top level ends at a null record or, in files that write none, at the footer or the end of the data.
            if (position + NullRecordLength > end)
            {
                if (topLevel)
                    return [.. nodes];
                throw FbxNode.Malformed($"a record list at {position} runs past its parent");
            }

            ulong endOffset = Offset(position);
            if (endOffset == 0)
            {
                position += NullRecordLength;
                return [.. nodes];
            }

            nodes.Add(ReadRecord(ref position, end, depth));
        }
    }

    private FbxNode ReadRecord(ref long position, long end, int depth)
    {
        _records++;
        ModelBudget.Check(_records, _budget.Limits.MaxRecords, "FBX records");
        long start = position;
        ulong endOffset = Offset(position);
        ulong propertyCount = Offset(position + (_wide ? 8 : 4));
        ulong propertyBytes = Offset(position + (_wide ? 16 : 8));
        position += _wide ? 24 : 12;
        int nameLength = Byte(position);
        position++;
        if (endOffset > (ulong)end || (long)endOffset < position + nameLength)
            throw FbxNode.Malformed($"the record at {start} ends at {endOffset}, outside {position + nameLength}..{end}");
        long recordEnd = (long)endOffset;
        string name = Encoding.ASCII.GetString(Slice(position, nameLength));
        position += nameLength;

        if (propertyBytes > (ulong)(recordEnd - position))
            throw FbxNode.Malformed($"the properties of '{name}' run past its end");
        // Each property takes at least two bytes: a type and a one-byte value.
        if (propertyCount > propertyBytes / 2 + 1)
            throw FbxNode.Malformed($"'{name}' declares {propertyCount} properties in {propertyBytes} bytes");
        long propertiesEnd = position + (long)propertyBytes;
        // A reference and an object of three words, however short the value is in the file.
        _budget.BufferBytes((long)propertyCount * 32);
        object[] properties = propertyCount == 0 ? [] : new object[(int)propertyCount];
        for (int i = 0; i < properties.Length; i++)
        {
            if ((i & 0xFFF) == 0)
                _cancellationToken.ThrowIfCancellationRequested();
            properties[i] = ReadProperty(ref position, propertiesEnd, name);
        }

        if (position != propertiesEnd)
            throw FbxNode.Malformed(
                $"the properties of '{name}' take {position - (propertiesEnd - (long)propertyBytes)} bytes, not {propertyBytes}"
            );

        FbxNode[] children = position < recordEnd ? ReadList(ref position, recordEnd, depth + 1, topLevel: false) : [];
        if (position != recordEnd)
            throw FbxNode.Malformed($"the children of '{name}' end at {position}, not {recordEnd}");
        return new FbxNode(name, properties, children);
    }

    private object ReadProperty(ref long position, long end, string record)
    {
        char type = (char)Byte(position);
        position++;
        switch (type)
        {
            case 'Y':
                return BinaryPrimitives.ReadInt16LittleEndian(Take(ref position, 2, end, record));
            case 'C':
                return Take(ref position, 1, end, record)[0] != 0;
            case 'I':
                return BinaryPrimitives.ReadInt32LittleEndian(Take(ref position, 4, end, record));
            case 'F':
                return BinaryPrimitives.ReadSingleLittleEndian(Take(ref position, 4, end, record));
            case 'D':
                return BinaryPrimitives.ReadDoubleLittleEndian(Take(ref position, 8, end, record));
            case 'L':
                return BinaryPrimitives.ReadInt64LittleEndian(Take(ref position, 8, end, record));
            case 'S':
            case 'R':
            {
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(Take(ref position, 4, end, record));
                ReadOnlySpan<byte> bytes = Take(ref position, length, end, record);
                if (type == 'S')
                    return Encoding.UTF8.GetString(bytes);
                _budget.BufferBytes(bytes.Length);
                return bytes.ToArray();
            }
            case 'f':
            case 'd':
            case 'l':
            case 'i':
            case 'b':
                return ReadArray(type, ref position, end, record);
            default:
                throw FbxNode.Malformed($"'{record}' has a property of unknown type 0x{(int)type:X2}");
        }
    }

    private object ReadArray(char type, ref long position, long end, string record)
    {
        ReadOnlySpan<byte> head = Take(ref position, 12, end, record);
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head);
        uint encoding = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
        uint stored = BinaryPrimitives.ReadUInt32LittleEndian(head[8..]);
        int size = type switch
        {
            'f' or 'i' => 4,
            'd' or 'l' => 8,
            _ => 1,
        };
        long bytes = (long)length * size;
        ReadOnlySpan<byte> data = Take(ref position, stored, end, record);
        _budget.BufferBytes(bytes);

        byte[] raw;
        if (encoding == 0)
        {
            if (stored != bytes)
                throw FbxNode.Malformed($"an array of '{record}' stores {stored} bytes for {length} elements");
            raw = data.ToArray();
        }
        else if (encoding == 1)
        {
            raw = Inflate(data, (int)bytes, record);
        }
        else
        {
            throw FbxNode.Malformed($"an array of '{record}' has the unknown encoding {encoding}");
        }

        return type switch
        {
            'f' => Cast<float>(raw),
            'd' => Cast<double>(raw),
            'l' => Cast<long>(raw),
            'i' => Cast<int>(raw),
            _ => raw.Select(value => value != 0).ToArray(),
        };
    }

    private static T[] Cast<T>(byte[] raw)
        where T : unmanaged
    {
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("FBX arrays are read on little-endian hosts only.");
        var values = new T[raw.Length / System.Runtime.CompilerServices.Unsafe.SizeOf<T>()];
        raw.AsSpan().CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }

    private static byte[] Inflate(ReadOnlySpan<byte> compressed, int length, string record)
    {
        // FDICT in the zlib header asks for a preset dictionary, which FBX never defines; zlib reports it as no data
        // error, so the stream would throw ZLibException instead (fbx-read crash-d75d06b81d9d).
        if (compressed.Length >= 2 && (compressed[1] & PresetDictionaryFlag) != 0)
            throw FbxNode.Malformed($"a compressed array of '{record}' asks for a preset zlib dictionary");
        var output = new byte[length];
        try
        {
            using var input = new MemoryStream(compressed.ToArray(), writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            int filled = 0;
            while (filled < length)
            {
                int read = zlib.Read(output, filled, length - filled);
                if (read == 0)
                    throw FbxNode.Malformed($"a compressed array of '{record}' holds {filled} bytes, not {length}");
                filled += read;
            }
        }
        catch (InvalidDataException exception)
        {
            throw new MalformedFileException(
                $"Malformed FBX: a compressed array of '{record}' is invalid ({exception.Message}).",
                exception
            );
        }

        return output;
    }

    private ReadOnlySpan<byte> Take(ref long position, long length, long end, string record)
    {
        if (length > end - position)
            throw FbxNode.Malformed($"a property of '{record}' runs past its record");
        ReadOnlySpan<byte> span = Slice(position, (int)length);
        position += length;
        return span;
    }

    private ulong Offset(long position) =>
        _wide
            ? BinaryPrimitives.ReadUInt64LittleEndian(Slice(position, 8))
            : BinaryPrimitives.ReadUInt32LittleEndian(Slice(position, 4));

    private byte Byte(long position) => Slice(position, 1)[0];

    private ReadOnlySpan<byte> Slice(long position, int length)
    {
        if (position < 0 || length < 0 || position > _data.Length - (long)length)
            throw FbxNode.Malformed($"a record reads {length} bytes at {position}, past the end at {_data.Length}");
        return _data.AsSpan((int)position, length);
    }
}
