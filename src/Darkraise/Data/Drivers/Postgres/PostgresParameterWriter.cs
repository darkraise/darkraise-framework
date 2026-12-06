using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Data.Drivers.Postgres.Types;

namespace Darkraise.Data.Drivers.Postgres;

// Collects a command's parameters, each checked and converted to its wire value when it is added, and writes them in
// binary into a Bind. Each kind writes one type (spec §3.5); DateTime's depends on its Kind. An array is encoded
// whole when it is added, so a refused one leaves the writer as it was.
[Experimental("DRDATA001")]
internal sealed class PostgresParameterWriter(DatabaseLimits limits) : ParameterWriter
{
    private const int MaxLoggedTextChars = 256;

    private Slot[] _slots = [];
    private int _count;

    internal int Count => _count;

    public override void Add(bool value) => Append(Of(value));

    public override void Add(short value) => Append(Of(value));

    public override void Add(int value) => Append(Of(value));

    public override void Add(long value) => Append(Of(value));

    public override void Add(float value) => Append(Of(value));

    public override void Add(double value) => Append(Of(value));

    public override void Add(decimal value) => Append(Of(value));

    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(Of(value));
    }

    public override void Add(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(Of(value));
    }

    public override void Add(Guid value) => Append(Of(value));

    public override void Add(DateOnly value) => Append(Of(value));

    public override void Add(TimeOnly value) => Append(Of(value));

    public override void Add(DateTime value) => Append(Of(value));

    public override void Add(DateTimeOffset value) => Append(Of(value));

    public override void Add(TimeSpan value) => Append(Of(value));

    public override void AddNull(ScalarKind kind) =>
        Append(
            new Slot(
                Enum.IsDefined(kind)
                    ? OidOf(kind)
                    : throw new ArgumentOutOfRangeException(nameof(kind), "The kind is not a ScalarKind member."),
                -1,
                0
            )
        );

    // Type OID 0 in Parse leaves the parameter's type to the server.
    public override void AddNull() => Append(new Slot(0, -1, 0));

    // Two passes over the values: the first checks every element and sizes the array, the second encodes it.
    public override void AddArray<T>(ReadOnlySpan<T> values)
    {
        ScalarKind kind = KindOf<T>();
        if (values.Length > limits.MaxArrayLength)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"An array parameter has {values.Length} elements; MaxArrayLength is {limits.MaxArrayLength}."
                ),
                nameof(values)
            );
        }

        uint elementOid = 0;
        bool hasNulls = false;
        long byteCount = ArrayWriter.HeaderBytes(values.Length);
        foreach (T value in values)
        {
            Slot element = ElementOf(value);
            if (element.ByteCount < 0)
            {
                hasNulls = true;
            }
            else if (elementOid == 0)
            {
                elementOid = element.Oid;
            }
            else if (element.Oid != elementOid)
            {
                throw new ArgumentException(
                    "A DateTime array mixes Kind Utc and Kind Unspecified; every element must have the same Kind.",
                    nameof(values)
                );
            }

            byteCount += ArrayWriter.ElementBytes(element.ByteCount);
        }

        MessageWriter.CheckLength(byteCount);
        elementOid = elementOid == 0 ? OidOf(kind) : elementOid;
        byte[] encoded = new byte[byteCount];
        int offset = ArrayWriter.WriteHeader(encoded, elementOid, values.Length, hasNulls);
        foreach (T value in values)
        {
            Slot element = ElementOf(value);
            Span<byte> bytes = ArrayWriter.WriteElement(encoded.AsSpan(offset), element.ByteCount);
            if (element.ByteCount >= 0)
            {
                WriteValue(bytes, element);
            }

            offset += (int)ArrayWriter.ElementBytes(element.ByteCount);
        }

        Append(new Slot(ArrayWriter.ArrayOid(elementOid), encoded.Length, 0) { Reference = encoded });
    }

    internal void WriteTypes(Span<uint> types)
    {
        for (int i = 0; i < _count; i++)
        {
            types[i] = _slots[i].Oid;
        }
    }

    internal void WriteValues(MessageWriter writer)
    {
        for (int i = 0; i < _count; i++)
        {
            ref readonly Slot slot = ref _slots[i];
            if (slot.ByteCount < 0)
            {
                writer.WriteBindNull();
            }
            else
            {
                WriteValue(writer.WriteBindValue(slot.ByteCount), slot);
            }
        }
    }

    // The type each kind writes; also an empty or all-NULL array's element type.
    private static uint OidOf(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => TypeOids.Bool,
            ScalarKind.Int16 => TypeOids.Int2,
            ScalarKind.Int32 => TypeOids.Int4,
            ScalarKind.Int64 => TypeOids.Int8,
            ScalarKind.Single => TypeOids.Float4,
            ScalarKind.Double => TypeOids.Float8,
            ScalarKind.Decimal => TypeOids.Numeric,
            ScalarKind.String => TypeOids.Text,
            ScalarKind.Bytes => TypeOids.Bytea,
            ScalarKind.Guid => TypeOids.Uuid,
            ScalarKind.DateOnly => TypeOids.Date,
            ScalarKind.TimeOnly => TypeOids.Time,
            ScalarKind.DateTime or ScalarKind.DateTimeOffset => TypeOids.Timestamptz,
            ScalarKind.TimeSpan => TypeOids.Interval,
            _ => throw new UnreachableException(),
        };

    // The element types AddArray takes: each kind's CLR type, or its Nullable<T> for a value type.
    private static ScalarKind KindOf<T>()
    {
        Type type = typeof(T);
        if (type == typeof(bool) || type == typeof(bool?))
            return ScalarKind.Boolean;
        if (type == typeof(short) || type == typeof(short?))
            return ScalarKind.Int16;
        if (type == typeof(int) || type == typeof(int?))
            return ScalarKind.Int32;
        if (type == typeof(long) || type == typeof(long?))
            return ScalarKind.Int64;
        if (type == typeof(float) || type == typeof(float?))
            return ScalarKind.Single;
        if (type == typeof(double) || type == typeof(double?))
            return ScalarKind.Double;
        if (type == typeof(decimal) || type == typeof(decimal?))
            return ScalarKind.Decimal;
        if (type == typeof(string))
            return ScalarKind.String;
        if (type == typeof(byte[]))
            return ScalarKind.Bytes;
        if (type == typeof(Guid) || type == typeof(Guid?))
            return ScalarKind.Guid;
        if (type == typeof(DateOnly) || type == typeof(DateOnly?))
            return ScalarKind.DateOnly;
        if (type == typeof(TimeOnly) || type == typeof(TimeOnly?))
            return ScalarKind.TimeOnly;
        if (type == typeof(DateTime) || type == typeof(DateTime?))
            return ScalarKind.DateTime;
        if (type == typeof(DateTimeOffset) || type == typeof(DateTimeOffset?))
            return ScalarKind.DateTimeOffset;
        if (type == typeof(TimeSpan) || type == typeof(TimeSpan?))
            return ScalarKind.TimeSpan;
        throw new NotSupportedException(
            $"AddArray does not write elements of type {type.Name}; use a ScalarKind's CLR type or its Nullable<T>."
        );
    }

    // KindOf<T> has accepted T, so exactly one arm matches a non-null value.
    private static Slot ElementOf<T>(T value) =>
        value switch
        {
            null => new Slot(0, -1, 0),
            bool v => Of(v),
            short v => Of(v),
            int v => Of(v),
            long v => Of(v),
            float v => Of(v),
            double v => Of(v),
            decimal v => Of(v),
            string v => Of(v),
            byte[] v => Of(v),
            Guid v => Of(v),
            DateOnly v => Of(v),
            TimeOnly v => Of(v),
            DateTime v => Of(v),
            DateTimeOffset v => Of(v),
            TimeSpan v => Of(v),
            _ => throw new UnreachableException(),
        };

    private static Slot Of(bool value) => new(TypeOids.Bool, BooleanCodec.Size, value ? 1 : 0);

    private static Slot Of(short value) => new(TypeOids.Int2, Int16Codec.Size, value);

    private static Slot Of(int value) => new(TypeOids.Int4, Int32Codec.Size, value);

    private static Slot Of(long value) => new(TypeOids.Int8, Int64Codec.Size, value);

    private static Slot Of(float value) => new(TypeOids.Float4, FloatCodecs.SingleSize, BitConverter.SingleToInt32Bits(value));

    private static Slot Of(double value) => new(TypeOids.Float8, FloatCodecs.DoubleSize, BitConverter.DoubleToInt64Bits(value));

    private static Slot Of(decimal value) => new(TypeOids.Numeric, NumericCodec.ByteCount(value), 0) { Decimal = value };

    private static Slot Of(string value) => new(TypeOids.Text, TextCodec.ByteCount(value), 0) { Reference = value };

    private static Slot Of(byte[] value) => new(TypeOids.Bytea, value.Length, 0) { Reference = value };

    private static Slot Of(Guid value) => new(TypeOids.Uuid, UuidCodec.Size, 0) { Guid = value };

    private static Slot Of(DateOnly value) => new(TypeOids.Date, DateTimeCodecs.DateSize, DateTimeCodecs.DateValue(value));

    private static Slot Of(TimeOnly value) => new(TypeOids.Time, DateTimeCodecs.TimeSize, DateTimeCodecs.TimeValue(value));

    private static Slot Of(DateTime value)
    {
        uint oid = value.Kind switch
        {
            DateTimeKind.Utc => TypeOids.Timestamptz,
            DateTimeKind.Unspecified => TypeOids.Timestamp,
            _ => throw new ArgumentException(
                "A DateTime parameter has Kind Local, which PostgreSQL would read through the session time zone. "
                    + "Convert it with ToUniversalTime() for timestamptz, or give it Kind Unspecified for timestamp.",
                nameof(value)
            ),
        };
        return new Slot(oid, DateTimeCodecs.TimestampSize, DateTimeCodecs.TimestampValue(value.Ticks));
    }

    private static Slot Of(DateTimeOffset value) =>
        new(TypeOids.Timestamptz, DateTimeCodecs.TimestampSize, DateTimeCodecs.TimestampValue(value.UtcTicks));

    private static Slot Of(TimeSpan value) => new(TypeOids.Interval, IntervalCodec.Size, value.Ticks);

    private static void WriteValue(Span<byte> value, in Slot slot)
    {
        switch (slot.Oid)
        {
            case TypeOids.Bool:
                BooleanCodec.Write(value, slot.Integer != 0);
                break;
            case TypeOids.Int2:
                Int16Codec.Write(value, (short)slot.Integer);
                break;
            case TypeOids.Int4:
                Int32Codec.Write(value, (int)slot.Integer);
                break;
            case TypeOids.Int8:
                Int64Codec.Write(value, slot.Integer);
                break;
            case TypeOids.Float4:
                FloatCodecs.WriteSingle(value, BitConverter.Int32BitsToSingle((int)slot.Integer));
                break;
            case TypeOids.Float8:
                FloatCodecs.WriteDouble(value, BitConverter.Int64BitsToDouble(slot.Integer));
                break;
            case TypeOids.Time:
            case TypeOids.Timestamp:
            case TypeOids.Timestamptz:
                DateTimeCodecs.WriteMicroseconds(value, slot.Integer);
                break;
            case TypeOids.Numeric:
                NumericCodec.Write(value, slot.Decimal);
                break;
            case TypeOids.Uuid:
                UuidCodec.Write(value, slot.Guid);
                break;
            case TypeOids.Date:
                DateTimeCodecs.WriteDate(value, (int)slot.Integer);
                break;
            case TypeOids.Interval:
                IntervalCodec.Write(value, new TimeSpan(slot.Integer));
                break;
            case TypeOids.Text:
                TextCodec.Write(value, (string)slot.Reference!);
                break;
            default:
                // bytea, and an array encoded when it was added.
                ByteaCodec.Write(value, (byte[])slot.Reference!);
                break;
        }
    }

    // Only for a log line under Log Parameters: each value as $n=value, text escaped and capped, bytea and arrays by type
    // and size.
    internal void AppendForLog(StringBuilder line)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;
        for (int i = 0; i < _count; i++)
        {
            ref readonly Slot slot = ref _slots[i];
            line.Append(invariant, $"{(i == 0 ? "" : ", ")}${i + 1}=");
            if (slot.ByteCount < 0)
            {
                line.Append("NULL");
                continue;
            }

            if (slot.Oid == TypeOids.Text)
            {
                LogText.AppendQuoted(line, (string)slot.Reference!, MaxLoggedTextChars);
                continue;
            }

            _ = slot.Oid switch
            {
                TypeOids.Bool => line.Append(slot.Integer != 0 ? "true" : "false"),
                TypeOids.Int2 or TypeOids.Int4 or TypeOids.Int8 => line.Append(invariant, $"{slot.Integer}"),
                TypeOids.Float4 => line.Append(invariant, $"{BitConverter.Int32BitsToSingle((int)slot.Integer)}"),
                TypeOids.Float8 => line.Append(invariant, $"{BitConverter.Int64BitsToDouble(slot.Integer)}"),
                TypeOids.Numeric => line.Append(invariant, $"{slot.Decimal}"),
                TypeOids.Uuid => line.Append(invariant, $"{slot.Guid}"),
                TypeOids.Date => line.Append(
                    invariant,
                    $"{DateOnly.FromDayNumber(DateTimeCodecs.EpochDayNumber + (int)slot.Integer):yyyy-MM-dd}"
                ),
                TypeOids.Time => line.Append(
                    invariant,
                    $"{new TimeOnly(slot.Integer * TimeSpan.TicksPerMicrosecond):HH:mm:ss.ffffff}"
                ),
                TypeOids.Timestamp or TypeOids.Timestamptz => line.Append(
                    invariant,
                    $"{new DateTime(DateTimeCodecs.EpochTicks + slot.Integer * TimeSpan.TicksPerMicrosecond):yyyy-MM-dd HH:mm:ss.ffffff}{(slot.Oid == TypeOids.Timestamptz ? "Z" : "")}"
                ),
                TypeOids.Interval => line.Append(invariant, $"{new TimeSpan(slot.Integer)}"),
                _ => line.Append(invariant, $"({TypeOids.Describe(slot.Oid)}, {slot.ByteCount} bytes)"),
            };
        }
    }

    private void Append(Slot slot)
    {
        if (_count == _slots.Length)
        {
            Array.Resize(ref _slots, Math.Max(4, _count * 2));
        }

        _slots[_count++] = slot;
    }

    // ByteCount -1 is a NULL. Integer holds the wire value of the fixed-size kinds (a float's bits, days for date,
    // microseconds for time and the timestamps) and an interval's ticks; Reference a string, a byte[] or an encoded
    // array.
    private readonly record struct Slot(uint Oid, int ByteCount, long Integer)
    {
        public decimal Decimal { get; init; }

        public Guid Guid { get; init; }

        public object? Reference { get; init; }
    }
}
