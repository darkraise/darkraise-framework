using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

// One column of a COLMETADATA token. Length is the TYPE_INFO length (0xFFFF on a ushort-length type means (max), sent
// as PLP); Collation defaults to TdsTokenBuilder.DefaultCollation on the types that carry one; TableName is written for
// TEXT, NTEXT and IMAGE; Xml and Udt carry those types' extra metadata.
internal sealed record ColumnSpec(
    string Name,
    byte Type,
    int Length = 0,
    byte Precision = 0,
    byte Scale = 0,
    byte[]? Collation = null,
    ushort Flags = 0x0001,
    string[]? TableName = null,
    (string Database, string Owner, string Collection)? XmlSchema = null,
    (string Database, string Schema, string Type, string Assembly)? Udt = null
);

// Builds TDS token streams with the encodings of MS-TDS 2.2.7, for the reader and fuzz tests. Row values are encoded
// against the columns of the last ColMetadata: null as the type's null form, byte[] as the value's data bytes, a
// PlpValue as explicit chunks, and int, long, short, byte, bool, float, double, Guid and string converted (a string as
// UTF-16 on the N types and XML, as Latin-1 otherwise).
internal sealed class TdsTokenBuilder
{
    private readonly List<byte> _bytes = [];
    private ColumnSpec[] _columns = [];

    public static byte[] DefaultCollation => [0x09, 0x04, 0xD0, 0x00, 0x34];

    // TDS 7.4 data type bytes (MS-TDS 2.2.5.4).
    public static class Types
    {
        public const byte Null = 0x1F;
        public const byte Int1 = 0x30;
        public const byte Bit = 0x32;
        public const byte Int2 = 0x34;
        public const byte Int4 = 0x38;
        public const byte DateTim4 = 0x3A;
        public const byte Flt4 = 0x3B;
        public const byte Money = 0x3C;
        public const byte DateTime = 0x3D;
        public const byte Flt8 = 0x3E;
        public const byte Money4 = 0x7A;
        public const byte Int8 = 0x7F;
        public const byte Guid = 0x24;
        public const byte IntN = 0x26;
        public const byte BitN = 0x68;
        public const byte DecimalN = 0x6A;
        public const byte NumericN = 0x6C;
        public const byte FltN = 0x6D;
        public const byte MoneyN = 0x6E;
        public const byte DateTimN = 0x6F;
        public const byte DateN = 0x28;
        public const byte TimeN = 0x29;
        public const byte DateTime2N = 0x2A;
        public const byte DateTimeOffsetN = 0x2B;
        public const byte BigVarBinary = 0xA5;
        public const byte BigVarChar = 0xA7;
        public const byte BigBinary = 0xAD;
        public const byte BigChar = 0xAF;
        public const byte NVarChar = 0xE7;
        public const byte NChar = 0xEF;
        public const byte Text = 0x23;
        public const byte NText = 0x63;
        public const byte Image = 0x22;
        public const byte Xml = 0xF1;
        public const byte Udt = 0xF0;
        public const byte Variant = 0x62;
    }

    public sealed record PlpValue(byte[][] Chunks, bool UnknownLength = false);

    public static PlpValue Plp(params byte[][] chunks) => new(chunks);

    public static PlpValue PlpUnknownLength(params byte[][] chunks) => new(chunks, UnknownLength: true);

    public TdsTokenBuilder LoginAck(
        uint tdsVersion,
        byte major,
        byte minor = 0,
        ushort build = 0,
        string program = "Microsoft SQL Server"
    )
    {
        var body = new List<byte> { 0x01 };
        AddUInt32BigEndian(body, tdsVersion);
        AddBVarChar(body, program);
        body.AddRange([major, minor, (byte)(build >> 8), (byte)build]);
        return Token(0xAD, body);
    }

    public TdsTokenBuilder EnvChange(byte type, string newValue, string oldValue)
    {
        var body = new List<byte> { type };
        AddBVarChar(body, newValue);
        AddBVarChar(body, oldValue);
        return Token(0xE3, body);
    }

    public TdsTokenBuilder EnvChange(byte type, byte[] newValue, byte[] oldValue)
    {
        var body = new List<byte> { type, checked((byte)newValue.Length) };
        body.AddRange(newValue);
        body.Add(checked((byte)oldValue.Length));
        body.AddRange(oldValue);
        return Token(0xE3, body);
    }

    public TdsTokenBuilder Done(ushort status, long count, ushort curCmd = 0, byte kind = 0xFD)
    {
        _bytes.Add(kind);
        AddUInt16(_bytes, status);
        AddUInt16(_bytes, curCmd);
        AddUInt64(_bytes, (ulong)count);
        return this;
    }

    public TdsTokenBuilder ColMetadata(params ColumnSpec[] columns)
    {
        _columns = columns;
        _bytes.Add(0x81);
        AddUInt16(_bytes, (ushort)columns.Length);
        foreach (ColumnSpec column in columns)
        {
            AddUInt32(_bytes, 0);
            AddUInt16(_bytes, column.Flags);
            AddTypeInfo(column);
            if (column.Type is Types.Text or Types.NText or Types.Image)
            {
                string[] parts = column.TableName ?? ["dbo", "t"];
                _bytes.Add((byte)parts.Length);
                foreach (string part in parts)
                {
                    AddUsVarChar(_bytes, part);
                }
            }

            AddBVarChar(_bytes, column.Name);
        }

        return this;
    }

    public TdsTokenBuilder Row(params object?[] values)
    {
        Assert.Equal(_columns.Length, values.Length);
        _bytes.Add(0xD1);
        for (int i = 0; i < values.Length; i++)
        {
            AddValue(_columns[i], values[i]);
        }

        return this;
    }

    public TdsTokenBuilder NbcRow(params object?[] values)
    {
        Assert.Equal(_columns.Length, values.Length);
        _bytes.Add(0xD2);
        byte[] bitmap = new byte[(values.Length + 7) / 8];
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is null)
            {
                bitmap[i / 8] |= (byte)(1 << (i % 8));
            }
        }

        _bytes.AddRange(bitmap);
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is not null)
            {
                AddValue(_columns[i], values[i]);
            }
        }

        return this;
    }

    public TdsTokenBuilder Error(
        int number,
        byte state,
        byte @class,
        string message,
        string server = "testserver",
        string procedure = "",
        int line = 1
    ) => Message(0xAA, number, state, @class, message, server, procedure, line);

    public TdsTokenBuilder Info(
        int number,
        byte state,
        byte @class,
        string message,
        string server = "testserver",
        string procedure = "",
        int line = 1
    ) => Message(0xAB, number, state, @class, message, server, procedure, line);

    public TdsTokenBuilder Sspi(byte[] token)
    {
        _bytes.Add(0xED);
        AddUInt16(_bytes, checked((ushort)token.Length));
        _bytes.AddRange(token);
        return this;
    }

    public TdsTokenBuilder ReturnStatus(int value)
    {
        _bytes.Add(0x79);
        AddUInt32(_bytes, (uint)value);
        return this;
    }

    public TdsTokenBuilder FeatureExtAck(params (byte Id, byte[] Data)[] features)
    {
        _bytes.Add(0xAE);
        foreach ((byte id, byte[] data) in features)
        {
            _bytes.Add(id);
            AddUInt32(_bytes, (uint)data.Length);
            _bytes.AddRange(data);
        }

        _bytes.Add(0xFF);
        return this;
    }

    public TdsTokenBuilder Raw(params byte[] bytes)
    {
        _bytes.AddRange(bytes);
        return this;
    }

    public byte[] ToArray() => [.. _bytes];

    // The tokens as a tabular-result message in packets of at most packetSize bytes.
    public byte[] ToPackets(int packetSize = 4096) => SqlServerScriptedStream.Packets(0x04, ToArray(), packetSize);

    private TdsTokenBuilder Message(
        byte token,
        int number,
        byte state,
        byte @class,
        string message,
        string server,
        string procedure,
        int line
    )
    {
        var body = new List<byte>();
        AddUInt32(body, (uint)number);
        body.Add(state);
        body.Add(@class);
        AddUsVarChar(body, message);
        AddBVarChar(body, server);
        AddBVarChar(body, procedure);
        AddUInt32(body, (uint)line);
        return Token(token, body);
    }

    private TdsTokenBuilder Token(byte token, List<byte> body)
    {
        _bytes.Add(token);
        AddUInt16(_bytes, checked((ushort)body.Count));
        _bytes.AddRange(body);
        return this;
    }

    private void AddTypeInfo(ColumnSpec column)
    {
        _bytes.Add(column.Type);
        switch (Kind(column))
        {
            case LengthKind.Fixed:
                break;
            case LengthKind.Byte:
                if (column.Type is not (Types.DateN or Types.TimeN or Types.DateTime2N or Types.DateTimeOffsetN))
                {
                    _bytes.Add((byte)column.Length);
                }

                if (column.Type is Types.DecimalN or Types.NumericN)
                {
                    _bytes.Add(column.Precision);
                    _bytes.Add(column.Scale);
                }
                else if (column.Type is Types.TimeN or Types.DateTime2N or Types.DateTimeOffsetN)
                {
                    _bytes.Add(column.Scale);
                }

                break;
            case LengthKind.UShort:
            case LengthKind.Plp when column.Type is not (Types.Xml or Types.Udt):
                AddUInt16(_bytes, (ushort)column.Length);
                if (column.Type is Types.BigVarChar or Types.BigChar or Types.NVarChar or Types.NChar)
                {
                    _bytes.AddRange(column.Collation ?? DefaultCollation);
                }

                break;
            case LengthKind.Plp when column.Type == Types.Xml:
                if (column.XmlSchema is { } schema)
                {
                    _bytes.Add(1);
                    AddBVarChar(_bytes, schema.Database);
                    AddBVarChar(_bytes, schema.Owner);
                    AddUsVarChar(_bytes, schema.Collection);
                }
                else
                {
                    _bytes.Add(0);
                }

                break;
            case LengthKind.Plp:
                (string database, string owner, string type, string assembly) =
                    column.Udt ?? ("db", "dbo", "udt", "Udt, Version=1.0");
                AddUInt16(_bytes, (ushort)column.Length);
                AddBVarChar(_bytes, database);
                AddBVarChar(_bytes, owner);
                AddBVarChar(_bytes, type);
                AddUsVarChar(_bytes, assembly);
                break;
            case LengthKind.Text:
            case LengthKind.Variant:
                AddUInt32(_bytes, (uint)column.Length);
                if (column.Type is Types.Text or Types.NText)
                {
                    _bytes.AddRange(column.Collation ?? DefaultCollation);
                }

                break;
        }
    }

    private void AddValue(ColumnSpec column, object? value)
    {
        LengthKind kind = Kind(column);
        if (kind == LengthKind.Plp)
        {
            AddPlp(value is null ? null : value as PlpValue ?? new PlpValue([Bytes(column, value)]));
            return;
        }

        if (value is null)
        {
            switch (kind)
            {
                case LengthKind.Byte:
                case LengthKind.Text:
                    _bytes.Add(0);
                    return;
                case LengthKind.UShort:
                    AddUInt16(_bytes, 0xFFFF);
                    return;
                case LengthKind.Variant:
                    AddUInt32(_bytes, 0);
                    return;
                default:
                    Assert.Fail($"a fixed-length column of type 0x{column.Type:X2} cannot hold null in a ROW");
                    return;
            }
        }

        byte[] data = Bytes(column, value);
        switch (kind)
        {
            case LengthKind.Fixed:
                break;
            case LengthKind.Byte:
                _bytes.Add(checked((byte)data.Length));
                break;
            case LengthKind.UShort:
                AddUInt16(_bytes, checked((ushort)data.Length));
                break;
            case LengthKind.Text:
                _bytes.Add(16);
                _bytes.AddRange(new byte[16]);
                _bytes.AddRange(new byte[8]);
                AddUInt32(_bytes, (uint)data.Length);
                break;
            case LengthKind.Variant:
                AddUInt32(_bytes, (uint)data.Length);
                break;
        }

        _bytes.AddRange(data);
    }

    private void AddPlp(PlpValue? value)
    {
        if (value is null)
        {
            AddUInt64(_bytes, ulong.MaxValue);
            return;
        }

        AddUInt64(_bytes, value.UnknownLength ? ulong.MaxValue - 1 : (ulong)value.Chunks.Sum(c => (long)c.Length));
        foreach (byte[] chunk in value.Chunks)
        {
            AddUInt32(_bytes, (uint)chunk.Length);
            _bytes.AddRange(chunk);
        }

        AddUInt32(_bytes, 0);
    }

    private static byte[] Bytes(ColumnSpec column, object value) =>
        value switch
        {
            byte[] bytes => bytes,
            int v => BitConverter.GetBytes(v),
            long v => BitConverter.GetBytes(v),
            short v => BitConverter.GetBytes(v),
            byte v => [v],
            bool v => [v ? (byte)1 : (byte)0],
            float v => BitConverter.GetBytes(v),
            double v => BitConverter.GetBytes(v),
            System.Guid v => v.ToByteArray(),
            string v when column.Type is Types.NVarChar or Types.NChar or Types.NText or Types.Xml => Encoding.Unicode.GetBytes(
                v
            ),
            string v => Encoding.Latin1.GetBytes(v),
            _ => throw new ArgumentException($"no TDS encoding for {value.GetType()}", nameof(value)),
        };

    private enum LengthKind
    {
        Fixed,
        Byte,
        UShort,
        Plp,
        Text,
        Variant,
    }

    private static LengthKind Kind(ColumnSpec column) =>
        column.Type switch
        {
            Types.Null
            or Types.Int1
            or Types.Bit
            or Types.Int2
            or Types.Int4
            or Types.DateTim4
            or Types.Flt4
            or Types.Money
            or Types.DateTime
            or Types.Flt8
            or Types.Money4
            or Types.Int8 => LengthKind.Fixed,
            Types.BigVarBinary or Types.BigVarChar or Types.BigBinary or Types.BigChar or Types.NVarChar or Types.NChar =>
                column.Length == 0xFFFF ? LengthKind.Plp : LengthKind.UShort,
            Types.Xml or Types.Udt => LengthKind.Plp,
            Types.Text or Types.NText or Types.Image => LengthKind.Text,
            Types.Variant => LengthKind.Variant,
            _ => LengthKind.Byte,
        };

    private static void AddBVarChar(List<byte> bytes, string value)
    {
        bytes.Add(checked((byte)value.Length));
        bytes.AddRange(Encoding.Unicode.GetBytes(value));
    }

    private static void AddUsVarChar(List<byte> bytes, string value)
    {
        AddUInt16(bytes, checked((ushort)value.Length));
        bytes.AddRange(Encoding.Unicode.GetBytes(value));
    }

    private static void AddUInt16(List<byte> bytes, ushort value) => bytes.AddRange([(byte)value, (byte)(value >> 8)]);

    private static void AddUInt32(List<byte> bytes, uint value)
    {
        Span<byte> span = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(span, value);
        bytes.AddRange(span);
    }

    private static void AddUInt32BigEndian(List<byte> bytes, uint value)
    {
        Span<byte> span = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(span, value);
        bytes.AddRange(span);
    }

    private static void AddUInt64(List<byte> bytes, ulong value)
    {
        Span<byte> span = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(span, value);
        bytes.AddRange(span);
    }
}
