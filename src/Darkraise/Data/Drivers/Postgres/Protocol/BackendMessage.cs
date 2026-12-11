using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.Postgres.Protocol;

// One message the server sent: its type byte and its body, which lies in the reader's buffer and stays valid only
// until the reader's next read. A struct, so reading a DataRow allocates nothing. The decoders validate what they
// read and fail only with DatabaseProtocolException.
[Experimental("DRDATA001")]
internal readonly struct BackendMessage(byte type, byte[] buffer, int offset, int length)
{
    internal static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public byte Type { get; } = type;

    public ReadOnlySpan<byte> Body => buffer.AsSpan(offset, length);

    public string Name => TypeName(Type);

    public int AuthenticationCode()
    {
        Expect('R');
        ReadOnlySpan<byte> body = Body;
        return body.Length >= 4 ? BinaryPrimitives.ReadInt32BigEndian(body) : throw Malformed(Name, "it is shorter than 4 bytes");
    }

    public ReadOnlySpan<byte> AuthenticationData()
    {
        AuthenticationCode();
        return Body[4..];
    }

    public ReadOnlySpan<byte> Md5Salt()
    {
        ReadOnlySpan<byte> data = AuthenticationData();
        return data.Length == 4 ? data : throw Malformed(Name, "its MD5 salt is not 4 bytes");
    }

    public string[] ReadSaslMechanisms()
    {
        ReadOnlySpan<byte> data = AuthenticationData();
        var mechanisms = new List<string>();
        int position = 0;
        while (true)
        {
            string mechanism = ReadCString(data, ref position, Name);
            if (mechanism.Length == 0)
            {
                break;
            }

            mechanisms.Add(mechanism);
        }

        return position == data.Length ? [.. mechanisms] : throw Malformed(Name, "bytes follow its mechanism list");
    }

    public int BackendProcessId()
    {
        Expect('K');
        BackendSecretKey();
        return BinaryPrimitives.ReadInt32BigEndian(Body);
    }

    // Protocol 3.0 sends a 4-byte key; 3.2 allows up to 256 bytes.
    public ReadOnlySpan<byte> BackendSecretKey()
    {
        Expect('K');
        ReadOnlySpan<byte> body = Body;
        return body.Length is >= 8 and <= 4 + 256 ? body[4..] : throw Malformed(Name, "its secret key is not 4 to 256 bytes");
    }

    public (string Name, string Value) ReadParameterStatus()
    {
        Expect('S');
        ReadOnlySpan<byte> body = Body;
        int position = 0;
        string name = ReadCString(body, ref position, Name);
        string value = ReadCString(body, ref position, Name);
        return position == body.Length ? (name, value) : throw Malformed(Name, "bytes follow its value");
    }

    public byte TransactionStatus()
    {
        Expect('Z');
        byte status = Body[0];
        return status is (byte)'I' or (byte)'T' or (byte)'E' ? status : throw Malformed(Name, "its status is not I, T or E");
    }

    public ColumnDescription[] ReadRowDescription(DatabaseLimits limits)
    {
        Expect('T');
        ReadOnlySpan<byte> body = Body;
        if (body.Length < 2)
        {
            throw Malformed(Name, "it is shorter than 2 bytes");
        }

        int count = BinaryPrimitives.ReadInt16BigEndian(body);
        if (count < 0)
        {
            throw Malformed(Name, "its column count is negative");
        }

        if (count > limits.MaxColumns)
        {
            throw LimitExceeded(nameof(DatabaseLimits.MaxColumns), limits.MaxColumns, count, Name, "columns");
        }

        const int smallestColumn = 1 + 18;
        if (2 + (long)smallestColumn * count > body.Length)
        {
            throw Malformed(Name, "its column count overruns its body");
        }

        var columns = new ColumnDescription[count];
        int position = 2;
        for (int i = 0; i < count; i++)
        {
            string name = ReadCString(body, ref position, Name);
            if (body.Length - position < 18)
            {
                throw Malformed(Name, "a column overruns its body");
            }

            ReadOnlySpan<byte> tail = body.Slice(position, 18);
            columns[i] = new ColumnDescription(
                name,
                BinaryPrimitives.ReadUInt32BigEndian(tail),
                BinaryPrimitives.ReadInt16BigEndian(tail[4..]),
                BinaryPrimitives.ReadUInt32BigEndian(tail[6..]),
                BinaryPrimitives.ReadInt16BigEndian(tail[10..]),
                BinaryPrimitives.ReadInt32BigEndian(tail[12..]),
                BinaryPrimitives.ReadInt16BigEndian(tail[16..])
            );
            position += 18;
        }

        return position == body.Length ? columns : throw Malformed(Name, "bytes follow its last column");
    }

    public string ReadCommandTag()
    {
        Expect('C');
        ReadOnlySpan<byte> body = Body;
        int position = 0;
        string tag = ReadCString(body, ref position, Name);
        return position == body.Length ? tag : throw Malformed(Name, "bytes follow its tag");
    }

    public ErrorFields ReadErrorFields()
    {
        if (Type is not ((byte)'E' or (byte)'N'))
        {
            throw new InvalidOperationException($"The message is {Name}, not ErrorResponse or NoticeResponse.");
        }

        return ErrorFields.Parse(Body, Name);
    }

    public uint[] ReadParameterDescription()
    {
        Expect('t');
        ReadOnlySpan<byte> body = Body;
        if (body.Length < 2)
        {
            throw Malformed(Name, "it is shorter than 2 bytes");
        }

        int count = BinaryPrimitives.ReadUInt16BigEndian(body);
        if (body.Length != 2 + 4 * count)
        {
            throw Malformed(Name, "its parameter count does not match its body");
        }

        uint[] types = new uint[count];
        for (int i = 0; i < count; i++)
        {
            types[i] = BinaryPrimitives.ReadUInt32BigEndian(body[(2 + 4 * i)..]);
        }

        return types;
    }

    public (int ProcessId, string Channel, string Payload) ReadNotification()
    {
        Expect('A');
        ReadOnlySpan<byte> body = Body;
        if (body.Length < 4)
        {
            throw Malformed(Name, "it is shorter than 4 bytes");
        }

        int position = 4;
        string channel = ReadCString(body, ref position, Name);
        string payload = ReadCString(body, ref position, Name);
        return position == body.Length
            ? (BinaryPrimitives.ReadInt32BigEndian(body), channel, payload)
            : throw Malformed(Name, "bytes follow its payload");
    }

    public (int NewestMinorVersion, string[] UnrecognizedOptions) ReadNegotiateProtocolVersion()
    {
        Expect('v');
        ReadOnlySpan<byte> body = Body;
        if (body.Length < 8)
        {
            throw Malformed(Name, "it is shorter than 8 bytes");
        }

        int minor = BinaryPrimitives.ReadInt32BigEndian(body);
        int count = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
        if (count < 0 || count > body.Length - 8)
        {
            throw Malformed(Name, "its option count overruns its body");
        }

        string[] options = new string[count];
        int position = 8;
        for (int i = 0; i < count; i++)
        {
            options[i] = ReadCString(body, ref position, Name);
        }

        return position == body.Length ? (minor, options) : throw Malformed(Name, "bytes follow its options");
    }

    public (byte OverallFormat, short[] ColumnFormats) ReadCopyResponse()
    {
        if (Type is not ((byte)'G' or (byte)'H' or (byte)'W'))
        {
            throw new InvalidOperationException($"The message is {Name}, not a copy response.");
        }

        ReadOnlySpan<byte> body = Body;
        if (body.Length < 3)
        {
            throw Malformed(Name, "it is shorter than 3 bytes");
        }

        int count = BinaryPrimitives.ReadInt16BigEndian(body[1..]);
        if (count < 0 || body.Length != 3 + 2 * count)
        {
            throw Malformed(Name, "its column count does not match its body");
        }

        short[] formats = new short[count];
        for (int i = 0; i < count; i++)
        {
            formats[i] = BinaryPrimitives.ReadInt16BigEndian(body[(3 + 2 * i)..]);
        }

        return (body[0], formats);
    }

    internal static string ReadCString(ReadOnlySpan<byte> body, ref int position, string messageType)
    {
        int end = body[position..].IndexOf((byte)0);
        if (end < 0)
        {
            throw Malformed(messageType, "a string has no terminator");
        }

        string value = DecodeUtf8(body.Slice(position, end), messageType);
        position += end + 1;
        return value;
    }

    internal static string DecodeUtf8(ReadOnlySpan<byte> bytes, string messageType)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException e)
        {
            throw new DatabaseProtocolException($"The server sent invalid UTF-8 in {messageType}.", e);
        }
    }

    internal static DatabaseProtocolException Malformed(string messageType, string fault) =>
        new($"The server sent a malformed {messageType} message: {fault}.");

    internal static DatabaseProtocolException LimitExceeded(
        string property,
        int value,
        long declared,
        string messageType,
        string unit = "bytes"
    ) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{property} is {value}; the server declared {declared} {unit} in {messageType}"
            )
        );

    internal static string TypeName(byte type) =>
        (char)type switch
        {
            'R' => "Authentication",
            'K' => "BackendKeyData",
            'S' => "ParameterStatus",
            'Z' => "ReadyForQuery",
            'T' => "RowDescription",
            'D' => "DataRow",
            'C' => "CommandComplete",
            'E' => "ErrorResponse",
            'N' => "NoticeResponse",
            '1' => "ParseComplete",
            '2' => "BindComplete",
            '3' => "CloseComplete",
            'n' => "NoData",
            's' => "PortalSuspended",
            't' => "ParameterDescription",
            'A' => "NotificationResponse",
            'v' => "NegotiateProtocolVersion",
            'G' => "CopyInResponse",
            'H' => "CopyOutResponse",
            'W' => "CopyBothResponse",
            'I' => "EmptyQueryResponse",
            'd' => "CopyData",
            'c' => "CopyDone",
            _ => "",
        };

    private void Expect(char expected)
    {
        if (Type != (byte)expected)
        {
            throw new InvalidOperationException($"The message is {Name}, not {TypeName((byte)expected)}.");
        }
    }
}

// One column of a RowDescription.
[Experimental("DRDATA001")]
internal readonly record struct ColumnDescription(
    string Name,
    uint TableOid,
    short ColumnNumber,
    uint TypeOid,
    short TypeSize,
    int TypeModifier,
    short Format
);
