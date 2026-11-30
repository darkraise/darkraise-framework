using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Data.Drivers.Postgres.Types;

namespace Darkraise.Data.Drivers.Postgres;

// Collects a command's parameters, each checked and converted to its wire value when it is added, and writes them in
// binary into a Bind. Each kind writes one type (spec §3.5); DateTime's depends on its Kind.
[Experimental("DRDATA001")]
internal sealed class PostgresParameterWriter : ParameterWriter
{
    private Slot[] _slots = [];
    private int _count;

    internal int Count => _count;

    public override void Add(bool value) => Append(new Slot(TypeOids.Bool, BooleanCodec.Size, value ? 1 : 0));

    public override void Add(short value) => Append(new Slot(TypeOids.Int2, Int16Codec.Size, value));

    public override void Add(int value) => Append(new Slot(TypeOids.Int4, Int32Codec.Size, value));

    public override void Add(long value) => Append(new Slot(TypeOids.Int8, Int64Codec.Size, value));

    public override void Add(float value) =>
        Append(new Slot(TypeOids.Float4, FloatCodecs.SingleSize, BitConverter.SingleToInt32Bits(value)));

    public override void Add(double value) =>
        Append(new Slot(TypeOids.Float8, FloatCodecs.DoubleSize, BitConverter.DoubleToInt64Bits(value)));

    public override void Add(decimal value) =>
        Append(new Slot(TypeOids.Numeric, NumericCodec.ByteCount(value), 0) { Decimal = value });

    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(new Slot(TypeOids.Text, TextCodec.ByteCount(value), 0) { Reference = value });
    }

    public override void Add(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(new Slot(TypeOids.Bytea, value.Length, 0) { Reference = value });
    }

    public override void Add(Guid value) => Append(new Slot(TypeOids.Uuid, UuidCodec.Size, 0) { Guid = value });

    public override void Add(DateOnly value) =>
        Append(new Slot(TypeOids.Date, DateTimeCodecs.DateSize, DateTimeCodecs.DateValue(value)));

    public override void Add(TimeOnly value) =>
        Append(new Slot(TypeOids.Time, DateTimeCodecs.TimeSize, DateTimeCodecs.TimeValue(value)));

    public override void Add(DateTime value)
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
        Append(new Slot(oid, DateTimeCodecs.TimestampSize, DateTimeCodecs.TimestampValue(value.Ticks)));
    }

    public override void Add(DateTimeOffset value) =>
        Append(new Slot(TypeOids.Timestamptz, DateTimeCodecs.TimestampSize, DateTimeCodecs.TimestampValue(value.UtcTicks)));

    public override void Add(TimeSpan value) => Append(new Slot(TypeOids.Interval, IntervalCodec.Size, value.Ticks));

    public override void AddNull(ScalarKind kind)
    {
        uint oid = kind switch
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
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "The kind is not a ScalarKind member."),
        };
        Append(new Slot(oid, -1, 0));
    }

    public override void AddArray<T>(ReadOnlySpan<T> values) =>
        throw new NotSupportedException("Array parameters arrive in a later task.");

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
                continue;
            }

            Span<byte> value = writer.WriteBindValue(slot.ByteCount);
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
                case TypeOids.Bytea:
                    ByteaCodec.Write(value, (byte[])slot.Reference!);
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
                default:
                    TextCodec.Write(value, (string)slot.Reference!);
                    break;
            }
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
    // microseconds for time and the timestamps) and an interval's ticks.
    private readonly record struct Slot(uint Oid, int ByteCount, long Integer)
    {
        public decimal Decimal { get; init; }

        public Guid Guid { get; init; }

        public object? Reference { get; init; }
    }
}
