using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>
/// The notes of a GGUF file on its model, such as <c>general.architecture</c> or the lists of its tokenizer. They are checked at
/// once and copied when they are asked for, as long as the file is open. A note that is not there is null; one of another type
/// than the caller asks for is a <see cref="MalformedFileException"/>.
/// </summary>
internal sealed class GgufMetadata
{
    private const int MaxKeyBytes = 65_535;
    private const int MaxNesting = 8;

    // The length of an empty key, a type and one byte.
    private const int SmallestItem = 13;

    private readonly MappedFile _file;
    private readonly string _kind;
    private readonly InferenceLimits _limits;
    private readonly Dictionary<string, Value> _values = new(StringComparer.Ordinal);

    /// <param name="file">The file.</param>
    /// <param name="cursor">Stands at the first item, and behind the last one afterwards.</param>
    /// <param name="count">How many items the file says that it has.</param>
    /// <param name="kind">What the file is, for the errors.</param>
    /// <param name="limits">The sizes that are allowed.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal GgufMetadata(
        MappedFile file,
        FileCursor cursor,
        ulong count,
        string kind,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        _file = file;
        _kind = kind;
        _limits = limits;
        if (count > (ulong)(cursor.Left / SmallestItem))
            throw cursor.Damaged($"it says that it has {count} items of metadata, and {cursor.Left} bytes are left");
        if (count > (ulong)limits.MaxMetadataItems)
            throw new InferenceLimitExceededException(
                $"The {kind} has {count} items of metadata, and {limits.MaxMetadataItems} are allowed."
            );
        for (ulong i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string key = ReadName(cursor, MaxKeyBytes, "the key of an item");
            string what = $"the item {FileCursor.Quote(key)}";
            if (!_values.TryAdd(key, ReadValue(cursor, what, cancellationToken)))
                throw cursor.Damaged($"{what} is there twice");
        }
    }

    internal string? Text(string key) =>
        Find(key) switch
        {
            null => null,
            { Type: GgufType.String, IsList: false } value => ReadTexts(value, CancellationToken.None)[0],
            { } value => throw Wrong(key, value, "a text"),
        };

    /// <summary>A number of any type. A whole one of more than 53 bits is rounded.</summary>
    internal double? Number(string key) =>
        Find(key) switch
        {
            null => null,
            { IsNumber: true, IsList: false } value => ReadNumbers(value, CancellationToken.None)[0],
            { } value => throw Wrong(key, value, "a number"),
        };

    internal bool? Flag(string key) =>
        Find(key) switch
        {
            null => null,
            { Type: GgufType.Bool, IsList: false } value => _file.Slice(value.Offset, 1)[0] != 0,
            { } value => throw Wrong(key, value, "true or false"),
        };

    /// <summary>Whether an item is a list, also one of a single value, and not a value of its own. It is false for one that is not there.</summary>
    internal bool IsList(string key) => Find(key) is { IsList: true };

    /// <summary>A list of what is true or false.</summary>
    /// <param name="key">Its key.</param>
    /// <param name="most">The most entries that it may have.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal bool[]? Flags(string key, int most, CancellationToken cancellationToken) =>
        Find(key) switch
        {
            null => null,
            { Type: GgufType.Bool, IsList: true } value => ReadFlags(Limited(key, value, most), cancellationToken),
            { } value => throw Wrong(key, value, "a list of true and false"),
        };

    /// <summary>A list of texts.</summary>
    /// <param name="key">Its key.</param>
    /// <param name="most">The most texts that it may have.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal string[]? Texts(string key, int most, CancellationToken cancellationToken) =>
        Find(key) switch
        {
            null => null,
            { Type: GgufType.String, IsList: true } value => ReadTexts(Limited(key, value, most), cancellationToken),
            { } value => throw Wrong(key, value, "a list of texts"),
        };

    /// <summary>A list of numbers. Settings that can differ by layer are one number when they do not, which is a list of one.</summary>
    /// <param name="key">Its key.</param>
    /// <param name="most">The most numbers that it may have.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal double[]? Numbers(string key, int most, CancellationToken cancellationToken) =>
        Find(key) switch
        {
            null => null,
            { IsNumber: true } value => ReadNumbers(Limited(key, value, most), cancellationToken),
            { } value => throw Wrong(key, value, "a list of numbers"),
        };

    /// <summary>Reads a name behind its length.</summary>
    /// <param name="cursor">Stands at the length.</param>
    /// <param name="most">The most bytes that the format allows.</param>
    /// <param name="what">What it is, for the errors.</param>
    internal static string ReadName(FileCursor cursor, int most, string what)
    {
        ulong length = cursor.ReadUInt64(what);
        return length <= (ulong)most
            ? cursor.Text(cursor.Read((int)length, what), what)
            : throw cursor.Damaged($"{what} has {length} bytes, and {most} are the most");
    }

    private Value? Find(string key) => _values.TryGetValue(key, out Value value) ? value : null;

    private Value Limited(string key, Value value, int most) =>
        value.Count <= most
            ? value
            : throw new InferenceLimitExceededException(
                $"The list {FileCursor.Quote(key)} of the {_kind} has {value.Count} entries, and {most} are allowed."
            );

    private MalformedFileException Wrong(string key, Value value, string wanted) =>
        new(
            $"The {_kind} is damaged: the item {FileCursor.Quote(key)} is {(value.IsList ? "a list of " : "")}{value.Type}, and not {wanted}."
        );

    private Value ReadValue(FileCursor cursor, string what, CancellationToken cancellationToken)
    {
        GgufType type = ReadType(cursor, what);
        bool isList = type == GgufType.Array;
        ulong count = 1;
        if (isList)
        {
            type = ReadType(cursor, what);
            count = cursor.ReadUInt64(what);
        }

        long offset = cursor.Position;
        PassValues(cursor, type, count, isList ? 1 : 0, what, cancellationToken);
        return new Value(type, isList, (long)count, offset);
    }

    private void PassValues(
        FileCursor cursor,
        GgufType type,
        ulong count,
        int nesting,
        string what,
        CancellationToken cancellationToken
    )
    {
        if (nesting > MaxNesting)
            throw cursor.Damaged($"{what} has lists in lists over {MaxNesting} deep");
        // An empty text has its length, an empty list its type and its length.
        int smallest = type switch
        {
            GgufType.String => sizeof(ulong),
            GgufType.Array => sizeof(uint) + sizeof(ulong),
            _ => SizeOf(type),
        };
        if (count > (ulong)(cursor.Left / smallest))
            throw cursor.Damaged($"{what} says that it has {count} values, and {cursor.Left} bytes are left");
        if (type is not (GgufType.Bool or GgufType.String or GgufType.Array))
        {
            cursor.Pass((long)count * smallest, what);
            return;
        }

        for (ulong i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (type == GgufType.Bool)
            {
                byte flag = cursor.ReadByte(what);
                if (flag > 1)
                    throw cursor.Damaged($"{what} has the byte {flag} for true or false");
            }
            else if (type == GgufType.String)
                PassText(cursor, what);
            else
                PassValues(cursor, ReadType(cursor, what), cursor.ReadUInt64(what), nesting + 1, what, cancellationToken);
        }
    }

    private void PassText(FileCursor cursor, string what)
    {
        ulong length = cursor.ReadUInt64(what);
        if (length > (ulong)cursor.Left)
            throw cursor.Damaged($"{what} has a text of {length} bytes, and {cursor.Left} are left");
        if (length > (ulong)Math.Min(_limits.MaxStringBytes, Array.MaxLength))
            throw new InferenceLimitExceededException(
                $"In the {_kind} {what} has a text of {length} bytes, and {_limits.MaxStringBytes} are allowed."
            );
        cursor.Pass((long)length, what);
    }

    private static GgufType ReadType(FileCursor cursor, string what)
    {
        uint number = cursor.ReadUInt32(what);
        return number <= (uint)GgufType.Float64
            ? (GgufType)number
            : throw cursor.Damaged($"{what} has the type {number}, which there is not");
    }

    private bool[] ReadFlags(Value value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool[] flags = AllocationHook.Allocate<bool>(value.Count);
        ReadOnlySpan<byte> bytes = _file.Slice(value.Offset, flags.Length);
        for (int i = 0; i < flags.Length; i++)
            flags[i] = bytes[i] != 0;
        return flags;
    }

    private string[] ReadTexts(Value value, CancellationToken cancellationToken)
    {
        FileCursor cursor = new(_file, value.Offset, _kind, long.MaxValue);
        string[] texts = new string[value.Count];
        for (int i = 0; i < texts.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            texts[i] = ReadName(cursor, Array.MaxLength, "a text of its metadata");
        }

        return texts;
    }

    private double[] ReadNumbers(Value value, CancellationToken cancellationToken)
    {
        double[] numbers = AllocationHook.Allocate<double>(value.Count);
        int size = SizeOf(value.Type);
        for (int i = 0; i < numbers.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> bytes = _file.Slice(value.Offset + ((long)i * size), size);
            numbers[i] = value.Type switch
            {
                GgufType.UInt8 => bytes[0],
                GgufType.Int8 => (sbyte)bytes[0],
                GgufType.UInt16 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
                GgufType.Int16 => BinaryPrimitives.ReadInt16LittleEndian(bytes),
                GgufType.UInt32 => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
                GgufType.Int32 => BinaryPrimitives.ReadInt32LittleEndian(bytes),
                GgufType.Float32 => BinaryPrimitives.ReadSingleLittleEndian(bytes),
                GgufType.UInt64 => BinaryPrimitives.ReadUInt64LittleEndian(bytes),
                GgufType.Int64 => BinaryPrimitives.ReadInt64LittleEndian(bytes),
                _ => BinaryPrimitives.ReadDoubleLittleEndian(bytes),
            };
        }

        return numbers;
    }

    private static int SizeOf(GgufType type) =>
        type switch
        {
            GgufType.UInt8 or GgufType.Int8 or GgufType.Bool => 1,
            GgufType.UInt16 or GgufType.Int16 => 2,
            GgufType.UInt32 or GgufType.Int32 or GgufType.Float32 => 4,
            GgufType.UInt64 or GgufType.Int64 or GgufType.Float64 => 8,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "The type has no fixed size."),
        };

    private enum GgufType : uint
    {
        UInt8 = 0,
        Int8 = 1,
        UInt16 = 2,
        Int16 = 3,
        UInt32 = 4,
        Int32 = 5,
        Float32 = 6,
        Bool = 7,
        String = 8,
        Array = 9,
        UInt64 = 10,
        Int64 = 11,
        Float64 = 12,
    }

    /// <summary>Where the values of an item lie; a single one is a list of one.</summary>
    private readonly record struct Value(GgufType Type, bool IsList, long Count, long Offset)
    {
        internal bool IsNumber => Type is not (GgufType.Bool or GgufType.String or GgufType.Array);
    }
}
