using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Inference.Files;

/// <summary>How the value of a protobuf field is written.</summary>
internal enum ProtobufWireType
{
    Varint = 0,
    Fixed64 = 1,
    Bytes = 2,
    Fixed32 = 5,
}

/// <summary>
/// Reads the fields of one protobuf message in their order. A field that is not read is passed over. An inner message, and a
/// packed list of numbers, are read by a reader over <see cref="ReadBytes"/>.
/// </summary>
/// <param name="message">The bytes of the message.</param>
internal ref struct ProtobufReader(ReadOnlySpan<byte> message)
{
    private const int MaxFieldNumber = (1 << 29) - 1;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ReadOnlySpan<byte> _message = message;
    private int _position;
    private bool _pending;

    /// <summary>The number of the field that <see cref="ReadField"/> found.</summary>
    internal int Field { get; private set; }

    /// <summary>How its value is written.</summary>
    internal ProtobufWireType WireType { get; private set; }

    /// <summary>The place of the next byte in the message, which is behind a value that was just read.</summary>
    internal readonly int Position => _position;

    /// <summary>Whether no byte is left. A packed list ends here.</summary>
    internal readonly bool AtEnd => _position == _message.Length;

    /// <summary>Goes to the next field; false at the end of the message.</summary>
    internal bool ReadField()
    {
        if (_pending)
            Skip();
        if (AtEnd)
            return false;
        ulong key = ReadRawVarint();
        ulong number = key >> 3;
        if (number is 0 or > MaxFieldNumber)
            throw new MalformedFileException($"The protobuf data is damaged: {number} is no field number.");
        Field = (int)number;
        WireType = (ProtobufWireType)(key & 7);
        if (
            WireType
            is not (ProtobufWireType.Varint or ProtobufWireType.Fixed64 or ProtobufWireType.Bytes or ProtobufWireType.Fixed32)
        )
            throw new MalformedFileException($"The protobuf data is damaged: field {Field} has the unknown wire type {key & 7}.");
        _pending = true;
        return true;
    }

    /// <summary>Reads an unsigned number, or an enumeration's.</summary>
    internal ulong ReadUInt64()
    {
        Take(ProtobufWireType.Varint);
        return ReadRawVarint();
    }

    /// <summary>Reads an <c>int64</c>, which has ten bytes when it is negative.</summary>
    internal long ReadInt64() => (long)ReadUInt64();

    /// <summary>Reads an <c>int32</c>; a number that needs more bits is an error.</summary>
    internal int ReadInt32()
    {
        long value = ReadInt64();
        return value is >= int.MinValue and <= int.MaxValue
            ? (int)value
            : throw new MalformedFileException($"The protobuf data is damaged: field {Field} does not fit into 32 bits.");
    }

    /// <summary>Reads a <c>bool</c>.</summary>
    internal bool ReadBoolean() => ReadUInt64() != 0;

    /// <summary>Reads a <c>float</c>.</summary>
    internal float ReadSingle()
    {
        Take(ProtobufWireType.Fixed32);
        return BinaryPrimitives.ReadSingleLittleEndian(ReadRaw(sizeof(float)));
    }

    /// <summary>Reads a <c>double</c>.</summary>
    internal double ReadDouble()
    {
        Take(ProtobufWireType.Fixed64);
        return BinaryPrimitives.ReadDoubleLittleEndian(ReadRaw(sizeof(double)));
    }

    /// <summary>Reads the bytes of a text, an inner message or a packed list, without a copy.</summary>
    internal ReadOnlySpan<byte> ReadBytes()
    {
        Take(ProtobufWireType.Bytes);
        return ReadRaw(ReadRawVarint());
    }

    /// <summary>The bytes that <see cref="ReadBytes"/> would read, without going behind them.</summary>
    internal readonly ReadOnlySpan<byte> PeekBytes()
    {
        ProtobufReader ahead = this;
        return ahead.ReadBytes();
    }

    /// <summary>Reads a text.</summary>
    internal string ReadString()
    {
        ReadOnlySpan<byte> bytes = ReadBytes();
        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException e)
        {
            throw new MalformedFileException($"The protobuf data is damaged: the text of field {Field} is not UTF-8.", e);
        }
    }

    /// <summary>Reads the next number of a packed list.</summary>
    internal ulong ReadRawVarint()
    {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte next = ReadRaw(1)[0];
            // The tenth byte has room for one bit.
            if (shift == 63 && next > 1)
                break;
            value |= (ulong)(next & 0x7F) << shift;
            if (next < 0x80)
                return value;
        }

        throw new MalformedFileException("The protobuf data is damaged: a number has more than 64 bits.");
    }

    private void Skip()
    {
        _pending = false;
        switch (WireType)
        {
            case ProtobufWireType.Varint:
                ReadRawVarint();
                break;
            case ProtobufWireType.Fixed64:
                ReadRaw(sizeof(ulong));
                break;
            case ProtobufWireType.Bytes:
                ReadRaw(ReadRawVarint());
                break;
            default:
                ReadRaw(sizeof(uint));
                break;
        }
    }

    private void Take(ProtobufWireType expected)
    {
        if (!_pending)
            throw new InvalidOperationException("No field is waiting to be read.");
        if (WireType != expected)
            throw new MalformedFileException(
                $"The protobuf data is damaged: field {Field} is written as {WireType}, not as {expected}."
            );
        _pending = false;
    }

    private ReadOnlySpan<byte> ReadRaw(ulong length)
    {
        if (length > (ulong)(_message.Length - _position))
            throw new MalformedFileException("The protobuf data is damaged: a field is longer than the bytes that are left.");
        ReadOnlySpan<byte> taken = _message.Slice(_position, (int)length);
        _position += (int)length;
        return taken;
    }
}
