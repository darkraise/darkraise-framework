using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// The SQL Server type a parameter is declared and sent as (spec §3.6).
[Experimental("DRDATA001")]
internal enum ParameterType : byte
{
    Bit,
    SmallInt,
    Int,
    BigInt,
    Real,
    Float,
    Decimal,
    NVarChar,
    NVarCharMax,
    VarBinary,
    VarBinaryMax,
    UniqueIdentifier,
    Date,
    Time,
    DateTime2,
    DateTimeOffset,
}

// One parameter as added, its value held as added: an integer (also a date's day number, a time's or a date and time's
// ticks, UTC for a datetimeoffset), a floating-point number, a decimal, a string, bytes or a Guid.
[Experimental("DRDATA001")]
internal readonly record struct ParameterSlot(ParameterType Type, bool IsNull)
{
    public long Integer { get; init; }

    public double Real { get; init; }

    public decimal Decimal { get; init; }

    public string? Text { get; init; }

    public byte[]? Bytes { get; init; }

    public Guid Guid { get; init; }

    // A datetimeoffset's offset in minutes.
    public short OffsetMinutes { get; init; }
}

// Collects a command's parameters, positional @p0, @p1, … in the order they were added (decision 7), for the request
// writer to declare and send. Values are kept as added and encoded only when the request is written; a value SQL
// Server cannot hold is refused here, before any write.
[Experimental("DRDATA001")]
internal sealed class SqlServerParameterWriter : ParameterWriter
{
    private const int MaxLoggedTextChars = 256;

    private ParameterSlot[] _slots = [];
    private int _count;

    internal int Count => _count;

    internal ReadOnlySpan<ParameterSlot> Slots => _slots.AsSpan(0, _count);

    public override void Add(bool value) => Append(new ParameterSlot(ParameterType.Bit, false) { Integer = value ? 1 : 0 });

    public override void Add(short value) => Append(new ParameterSlot(ParameterType.SmallInt, false) { Integer = value });

    public override void Add(int value) => Append(new ParameterSlot(ParameterType.Int, false) { Integer = value });

    public override void Add(long value) => Append(new ParameterSlot(ParameterType.BigInt, false) { Integer = value });

    public override void Add(float value) => Append(new ParameterSlot(ParameterType.Real, false) { Real = value });

    public override void Add(double value) => Append(new ParameterSlot(ParameterType.Float, false) { Real = value });

    // decimal(p, s), s the value's own scale and p the fewest of 9, 19 and 29 digits that hold it.
    public override void Add(decimal value) => Append(new ParameterSlot(ParameterType.Decimal, false) { Decimal = value });

    // nvarchar(4000), or nvarchar(max) above 4,000 characters.
    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ParameterType type = value.Length > RequestWriter.MaxInlineChars ? ParameterType.NVarCharMax : ParameterType.NVarChar;
        Append(new ParameterSlot(type, false) { Text = value });
    }

    // varbinary(8000), or varbinary(max) above 8,000 bytes.
    public override void Add(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ParameterType type = value.Length > RequestWriter.MaxInlineBytes ? ParameterType.VarBinaryMax : ParameterType.VarBinary;
        Append(new ParameterSlot(type, false) { Bytes = value });
    }

    public override void Add(Guid value) => Append(new ParameterSlot(ParameterType.UniqueIdentifier, false) { Guid = value });

    public override void Add(DateOnly value) =>
        Append(new ParameterSlot(ParameterType.Date, false) { Integer = value.DayNumber });

    public override void Add(TimeOnly value) => Append(new ParameterSlot(ParameterType.Time, false) { Integer = value.Ticks });

    // time(7), EF Core's mapping: only a time of day fits.
    public override void Add(TimeSpan value)
    {
        if (value < TimeSpan.Zero || value.Ticks >= TimeSpan.TicksPerDay)
        {
            throw new ArgumentException(
                "SQL Server sends a TimeSpan as time(7), which holds only values from 00:00:00 up to, but not including, one day.",
                nameof(value)
            );
        }

        Append(new ParameterSlot(ParameterType.Time, false) { Integer = value.Ticks });
    }

    // datetime2(7) holding the wall clock: a Local value would be stored without the offset that gives it meaning.
    public override void Add(DateTime value)
    {
        if (value.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException(
                "SQL Server's datetime2 holds no time zone, so a DateTime of DateTimeKind.Local is refused; convert it to Utc or Unspecified, or send a DateTimeOffset.",
                nameof(value)
            );
        }

        Append(new ParameterSlot(ParameterType.DateTime2, false) { Integer = value.Ticks });
    }

    public override void Add(DateTimeOffset value) =>
        Append(
            new ParameterSlot(ParameterType.DateTimeOffset, false)
            {
                Integer = value.UtcTicks,
                OffsetMinutes = (short)(value.Offset.Ticks / TimeSpan.TicksPerMinute),
            }
        );

    public override void AddNull(ScalarKind kind) =>
        Append(
            new ParameterSlot(
                kind switch
                {
                    ScalarKind.Boolean => ParameterType.Bit,
                    ScalarKind.Int16 => ParameterType.SmallInt,
                    ScalarKind.Int32 => ParameterType.Int,
                    ScalarKind.Int64 => ParameterType.BigInt,
                    ScalarKind.Single => ParameterType.Real,
                    ScalarKind.Double => ParameterType.Float,
                    ScalarKind.Decimal => ParameterType.Decimal,
                    ScalarKind.String => ParameterType.NVarChar,
                    ScalarKind.Bytes => ParameterType.VarBinary,
                    ScalarKind.Guid => ParameterType.UniqueIdentifier,
                    ScalarKind.DateOnly => ParameterType.Date,
                    ScalarKind.TimeOnly or ScalarKind.TimeSpan => ParameterType.Time,
                    ScalarKind.DateTime => ParameterType.DateTime2,
                    ScalarKind.DateTimeOffset => ParameterType.DateTimeOffset,
                    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The value is not a ScalarKind."),
                },
                true
            )
        );

    // Declared nvarchar(4000): no single type converts implicitly to more column types (spec §3.6).
    public override void AddNull() => Append(new ParameterSlot(ParameterType.NVarChar, true));

    public override void AddArray<T>(ReadOnlySpan<T> values) =>
        throw new NotSupportedException(
            "SQL Server has no array type, and the SQL Server driver does not send table-valued parameters, the type an array would need."
        );

    // "@p0 int, @p1 nvarchar(4000)": the declared types, and each value only when values is set (Log Parameters).
    internal void AppendForLog(StringBuilder line, bool values)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;
        for (int i = 0; i < _count; i++)
        {
            ParameterSlot slot = _slots[i];
            line.Append(invariant, $"{(i == 0 ? "" : ", ")}@p{i} {RequestWriter.TypeName(slot)}");
            if (!values)
            {
                continue;
            }

            line.Append('=');
            if (slot.IsNull)
            {
                line.Append("NULL");
                continue;
            }

            switch (slot.Type)
            {
                case ParameterType.Bit:
                    line.Append(slot.Integer != 0 ? "1" : "0");
                    break;
                case ParameterType.SmallInt or ParameterType.Int or ParameterType.BigInt:
                    line.Append(invariant, $"{slot.Integer}");
                    break;
                case ParameterType.Real or ParameterType.Float:
                    line.Append(invariant, $"{slot.Real}");
                    break;
                case ParameterType.Decimal:
                    line.Append(invariant, $"{slot.Decimal}");
                    break;
                case ParameterType.NVarChar or ParameterType.NVarCharMax:
                    LogText.AppendQuoted(line, slot.Text!, MaxLoggedTextChars);
                    break;
                case ParameterType.UniqueIdentifier:
                    line.Append(invariant, $"{slot.Guid}");
                    break;
                case ParameterType.Date:
                    line.Append(invariant, $"{DateOnly.FromDayNumber((int)slot.Integer):yyyy-MM-dd}");
                    break;
                case ParameterType.Time:
                    line.Append(invariant, $"{new TimeSpan(slot.Integer)}");
                    break;
                case ParameterType.DateTime2:
                    line.Append(invariant, $"{new DateTime(slot.Integer):yyyy-MM-dd HH:mm:ss.fffffff}");
                    break;
                case ParameterType.DateTimeOffset:
                    var offset = TimeSpan.FromMinutes(slot.OffsetMinutes);
                    line.Append(
                        invariant,
                        $"{new DateTimeOffset(slot.Integer + offset.Ticks, offset):yyyy-MM-dd HH:mm:ss.fffffff zzz}"
                    );
                    break;
                default:
                    line.Append(invariant, $"({slot.Bytes!.Length} bytes)");
                    break;
            }
        }
    }

    private void Append(in ParameterSlot slot)
    {
        if (_count == _slots.Length)
        {
            Array.Resize(ref _slots, Math.Max(4, 2 * _slots.Length));
        }

        _slots[_count++] = slot;
    }
}
