using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents.Kindle.Mobi;
using Darkraise.Imaging;

namespace Darkraise.Documents.Kindle.Ion;

/// <summary>What a value of Ion is.</summary>
internal enum IonKind
{
    /// <summary>No value: a null one, or one that is not there.</summary>
    None,
    Boolean,
    Integer,
    Real,
    Symbol,
    Text,
    Bytes,
    List,
    Struct,
}

/// <summary>
/// A value in the binary form of Amazon Ion 1.0, read where it stands and when it is asked for. After the public description at
/// https://amazon-ion.github.io/ion-docs/docs/binary.html. Annotations are left out.
/// </summary>
internal readonly struct IonValue
{
    private readonly byte[] _data;
    private readonly int _start;
    private readonly int _end;
    private readonly byte _type;

    private IonValue(byte[] data, int start, int end, byte type, IonKind kind)
    {
        (_data, _start, _end, _type, Kind) = (data, start, end, type, kind);
    }

    internal IonKind Kind { get; }

    /// <summary>A whole number; null for any other value and for one with more than 63 bits.</summary>
    internal long? Integer => Kind == IonKind.Integer && Magnitude(_start) is { } size ? (_type == 3 ? -size : size) : null;

    /// <summary>A number of any kind; null for any other value and for one that is not finite.</summary>
    internal double? Number =>
        Kind == IonKind.Integer ? Integer
        : Kind == IonKind.Real && (_type == 4 ? ReadFloat() : ReadDecimal()) is var number && double.IsFinite(number) ? number
        : null;

    /// <summary>The number of a symbol; null for any other value.</summary>
    internal int? Symbol => Kind == IonKind.Symbol && Magnitude(_start) is <= int.MaxValue and var number ? (int)number : null;

    internal string? Text => Kind == IonKind.Text ? Encoding.UTF8.GetString(_data, _start, _end - _start) : null;

    internal bool? Boolean => Kind == IonKind.Boolean ? _type == 1 : null;

    /// <summary>The values of a list; none for any other value.</summary>
    internal IEnumerable<IonValue> Items
    {
        get
        {
            if (Kind != IonKind.List)
                yield break;
            for (int at = _start; at < _end; )
            {
                if (Read(_data, ref at, _end) is { } value)
                    yield return value;
            }
        }
    }

    /// <summary>The fields of a structure by the numbers of their names; none for any other value.</summary>
    internal IEnumerable<(int Name, IonValue Value)> Fields
    {
        get
        {
            if (Kind != IonKind.Struct)
                yield break;
            for (int at = _start; at < _end; )
            {
                int name = ReadNumber(_data, ref at, _end);
                if (Read(_data, ref at, _end) is { } value)
                    yield return (name, value);
            }
        }
    }

    /// <summary>The first field of a name.</summary>
    internal IonValue this[int name]
    {
        get
        {
            foreach ((int one, IonValue value) in Fields)
            {
                if (one == name)
                    return value;
            }

            return default;
        }
    }

    /// <summary>The first value of a stream.</summary>
    internal static IonValue ReadFirst(byte[] data)
    {
        for (int at = 0; at < data.Length; )
        {
            // The mark of the version.
            if (data[at] == 0xE0)
                at += 4;
            else if (Read(data, ref at, data.Length) is { } value)
                return value;
        }

        return default;
    }

    // Null for what only fills up room.
    private static IonValue? Read(byte[] data, ref int at, int end)
    {
        for (int depth = 0; ; depth++)
        {
            if (at >= end || depth > 4)
                throw Damaged();
            int type = data[at] >> 4,
                size = data[at] & 15;
            at++;
            if (type == 1 || size == 15)
            {
                return type == 1 && size < 2
                    ? new IonValue(data, at, at, (byte)size, IonKind.Boolean)
                    : new IonValue(data, at, at, 0, IonKind.None);
            }

            if (size == 14 || type == 13 && size == 1)
                size = ReadNumber(data, ref at, end);
            if (size > end - at)
                throw Damaged();
            if (type == 14)
            {
                end = at + size;
                int annotations = ReadNumber(data, ref at, end);
                if (annotations > end - at)
                    throw Damaged();
                at += annotations;
                continue;
            }

            int start = at;
            at += size;
            IonKind kind = type switch
            {
                2 or 3 => IonKind.Integer,
                4 or 5 => IonKind.Real,
                7 => IonKind.Symbol,
                8 => IonKind.Text,
                9 or 10 => IonKind.Bytes,
                11 or 12 => IonKind.List,
                13 => IonKind.Struct,
                _ => IonKind.None,
            };
            return type == 0 ? null : new IonValue(data, start, at, (byte)type, kind);
        }
    }

    private static int ReadNumber(byte[] data, ref int at, int end)
    {
        for (int number = 0; at < end; )
        {
            int part = data[at++];
            if (number > int.MaxValue >> 7)
                break;
            number = number << 7 | part & 0x7F;
            if (part >= 0x80)
                return number;
        }

        throw Damaged();
    }

    private long? Magnitude(int start)
    {
        long number = 0;
        for (int i = start; i < _end; i++)
        {
            if (number > long.MaxValue >> 8)
                return null;
            number = number << 8 | _data[i];
        }

        return number;
    }

    private double ReadFloat() =>
        (_end - _start) switch
        {
            0 => 0,
            4 => BinaryPrimitives.ReadSingleBigEndian(_data.AsSpan(_start)),
            8 => BinaryPrimitives.ReadDoubleBigEndian(_data.AsSpan(_start)),
            _ => double.NaN,
        };

    private double ReadDecimal()
    {
        if (_start == _end)
            return 0;
        int at = _start,
            first = _data[at++],
            exponent = first & 0x3F;
        while (first < 0x80)
        {
            if (at == _end || exponent > ushort.MaxValue)
                return double.NaN;
            first = _data[at++];
            exponent = exponent << 7 | first & 0x7F;
        }

        if ((_data[_start] & 0x40) != 0)
            exponent = -exponent;
        // The first bit of the digits is their sign.
        double digits = at < _end ? _data[at] & 0x7F : 0;
        for (int i = at + 1; i < _end && digits < double.MaxValue; i++)
            digits = digits * 256 + _data[i];
        if (at < _end && _data[at] >= 0x80)
            digits = -digits;
        // Dividing by a power that is exact gives the number nearest to what was written.
        return exponent < 0 ? digits / Math.Pow(10, -exponent) : digits * Math.Pow(10, exponent);
    }

    private static MalformedFileException Damaged() => PalmDatabase.Damaged("a value ends too early");
}
