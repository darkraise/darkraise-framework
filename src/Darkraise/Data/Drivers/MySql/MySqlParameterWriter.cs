using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Data.Drivers.MySql.Types;

namespace Darkraise.Data.Drivers.MySql;

// Collects a command's parameters, each checked and encoded when it is added, and writes them into a
// COM_STMT_EXECUTE: the null bitmap, the new-params-bound flag, each parameter's type, then the non-null values in
// binary. A refused value leaves the writer as it was.
[Experimental("DRDATA001")]
internal sealed class MySqlParameterWriter(MySqlSourceOptions options) : ParameterWriter
{
    internal const int MaxParameters = ushort.MaxValue;

    private const int MaxLoggedTextChars = 256;

    private Slot[] _slots = [];
    private byte[] _values = [];
    private int _count;
    private int _used;

    internal int Count => _count;

    public override void Add(bool value)
    {
        ReadOnlySpan<byte> bytes = [value ? (byte)1 : (byte)0];
        Append(ColumnTypes.Tiny, bytes);
    }

    public override void Add(short value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, value);
        Append(ColumnTypes.Short, bytes);
    }

    public override void Add(int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryCodecs.WriteInt32(bytes, value);
        Append(ColumnTypes.Long, bytes);
    }

    public override void Add(long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryCodecs.WriteInt64(bytes, value);
        Append(ColumnTypes.LongLong, bytes);
    }

    public override void Add(float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
        Append(ColumnTypes.Float, bytes);
    }

    public override void Add(double value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(bytes, value);
        Append(ColumnTypes.Double, bytes);
    }

    // DECIMAL as its invariant text: at most 29 digits, a sign and a point.
    public override void Add(decimal value)
    {
        Span<byte> bytes = stackalloc byte[32];
        value.TryFormat(bytes, out int written, default, CultureInfo.InvariantCulture);
        Append(ColumnTypes.NewDecimal, bytes[..written], lengthEncoded: true);
    }

    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(ColumnTypes.VarString, TextCodecs.Encode(value, "A string parameter"), lengthEncoded: true);
    }

    public override void Add(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(ColumnTypes.Blob, value, lengthEncoded: true);
    }

    // The D text under GuidFormat=Char36, the 16 bytes in RFC 4122 order (UUID_TO_BIN's) under Binary16.
    public override void Add(Guid value)
    {
        Span<byte> bytes = stackalloc byte[36];
        if (options.GuidFormat == MySqlGuidFormat.Binary16)
        {
            value.TryWriteBytes(bytes, bigEndian: true, out int written);
            Append(ColumnTypes.Blob, bytes[..written], lengthEncoded: true);
        }
        else
        {
            Utf8Formatter.TryFormat(value, bytes, out int written, 'D');
            Append(ColumnTypes.VarString, bytes[..written], lengthEncoded: true);
        }
    }

    public override void Add(DateOnly value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryCodecs.WriteDate(bytes, value);
        Append(ColumnTypes.Date, bytes, lengthEncoded: true);
    }

    public override void Add(TimeOnly value) => AppendTime(value.ToTimeSpan());

    // The wall clock: MySQL's DATETIME has no zone, so a Local value would be stored as some other instant.
    public override void Add(DateTime value)
    {
        if (value.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException(
                "A DateTime parameter of kind Local is refused: MySQL's DATETIME holds a wall clock without a zone. "
                    + "Convert it with ToUniversalTime(), or pass a value of kind Utc or Unspecified.",
                nameof(value)
            );
        }

        AppendDateTime(value);
    }

    // The UTC instant, in DATETIME (spec §3.6).
    public override void Add(DateTimeOffset value) => AppendDateTime(value.UtcDateTime);

    public override void Add(TimeSpan value)
    {
        if (value.Duration() > BinaryCodecs.MaxTime + TimeSpan.FromTicks(TimeSpan.TicksPerMicrosecond - 1))
        {
            throw new ArgumentException(
                "A TimeSpan parameter lies outside MySQL's TIME range, -838:59:59 to 838:59:59.",
                nameof(value)
            );
        }

        AppendTime(value);
    }

    public override void AddNull(ScalarKind kind)
    {
        byte type = BinaryCodecs.TypeOf(kind, options.GuidFormat);
        Reserve(0);
        _slots[_count++] = new Slot(type, Offset: 0, Length: -1, LengthEncoded: false);
    }

    // MYSQL_TYPE_NULL leaves the parameter's type to the server.
    public override void AddNull()
    {
        Reserve(0);
        _slots[_count++] = new Slot(ColumnTypes.Null, Offset: 0, Length: -1, LengthEncoded: false);
    }

    public override void AddArray<T>(ReadOnlySpan<T> values) =>
        throw new NotSupportedException(
            "MySQL has no array parameters: write the list as IN (?, …) with one parameter per element."
        );

    // The body of a COM_STMT_EXECUTE for the prepared statement: no cursor, one iteration, the parameters bound anew.
    internal void WriteExecute(PacketWriter writer, uint statementId)
    {
        writer.WriteByte(0x17);
        writer.WriteUInt32(statementId);
        writer.WriteByte(0);
        writer.WriteUInt32(1);
        if (_count == 0)
        {
            return;
        }

        Span<byte> bitmap = _count <= 256 ? stackalloc byte[(_count + 7) / 8] : new byte[(_count + 7) / 8];
        for (int i = 0; i < _count; i++)
        {
            if (_slots[i].Length < 0)
            {
                bitmap[i / 8] |= (byte)(1 << (i % 8));
            }
        }

        writer.WriteBytes(bitmap);
        writer.WriteByte(1);
        for (int i = 0; i < _count; i++)
        {
            writer.WriteByte(_slots[i].Type);
            writer.WriteByte(0);
        }

        for (int i = 0; i < _count; i++)
        {
            Slot slot = _slots[i];
            if (slot.Length < 0)
            {
                continue;
            }

            if (slot.LengthEncoded)
            {
                writer.WriteLengthEncodedInteger((ulong)slot.Length);
            }

            writer.WriteBytes(_values.AsSpan(slot.Offset, slot.Length));
        }
    }

    // The payload size WriteExecute writes, for the check against max_allowed_packet before any I/O.
    internal long ExecutePayloadLength()
    {
        long length = 10;
        if (_count == 0)
        {
            return length;
        }

        length += (_count + 7) / 8 + 1 + 2L * _count;
        for (int i = 0; i < _count; i++)
        {
            Slot slot = _slots[i];
            if (slot.Length < 0)
            {
                continue;
            }

            length += slot.Length;
            if (slot.LengthEncoded)
            {
                length += slot.Length switch
                {
                    < 0xFB => 1,
                    < 0x10000 => 3,
                    < 0x1000000 => 4,
                    _ => 9,
                };
            }
        }

        return length;
    }

    // The values for a log line under Log Parameters, each decoded from what the execute will send.
    internal void AppendForLog(StringBuilder line)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;
        for (int i = 0; i < _count; i++)
        {
            Slot slot = _slots[i];
            line.Append(invariant, $"{(i == 0 ? "" : ", ")}#{i + 1}=");
            if (slot.Length < 0)
            {
                line.Append("NULL");
                continue;
            }

            ReadOnlySpan<byte> value = _values.AsSpan(slot.Offset, slot.Length);
            switch (slot.Type)
            {
                case ColumnTypes.Tiny:
                    line.Append(value[0] != 0 ? "true" : "false");
                    break;
                case ColumnTypes.Short:
                    line.Append(invariant, $"{BinaryPrimitives.ReadInt16LittleEndian(value)}");
                    break;
                case ColumnTypes.Long:
                    line.Append(invariant, $"{BinaryPrimitives.ReadInt32LittleEndian(value)}");
                    break;
                case ColumnTypes.LongLong:
                    line.Append(invariant, $"{BinaryPrimitives.ReadInt64LittleEndian(value)}");
                    break;
                case ColumnTypes.Float:
                    line.Append(invariant, $"{BinaryCodecs.ReadSingle(value)}");
                    break;
                case ColumnTypes.Double:
                    line.Append(invariant, $"{BinaryCodecs.ReadDouble(value)}");
                    break;
                case ColumnTypes.NewDecimal:
                    line.Append(Encoding.ASCII.GetString(value));
                    break;
                case ColumnTypes.VarString:
                    LogText.AppendQuoted(line, Encoding.UTF8.GetString(value), MaxLoggedTextChars);
                    break;
                case ColumnTypes.Date when BinaryCodecs.TryReadDateTime(value, out DateTime date):
                    line.Append(invariant, $"{date:yyyy-MM-dd}");
                    break;
                case ColumnTypes.DateTime when BinaryCodecs.TryReadDateTime(value, out DateTime dateTime):
                    line.Append(invariant, $"{dateTime:yyyy-MM-dd HH:mm:ss.ffffff}");
                    break;
                case ColumnTypes.Time when BinaryCodecs.TryReadTime(value, out TimeSpan time):
                    line.Append(invariant, $"{time}");
                    break;
                default:
                    line.Append(invariant, $"({ColumnTypes.Describe(slot.Type)}, {slot.Length} bytes)");
                    break;
            }
        }
    }

    private void Append(byte type, ReadOnlySpan<byte> value, bool lengthEncoded = false)
    {
        Reserve(value.Length);
        value.CopyTo(_values.AsSpan(_used));
        _slots[_count++] = new Slot(type, _used, value.Length, lengthEncoded);
        _used += value.Length;
    }

    private void Reserve(int bytes)
    {
        if (_count == MaxParameters)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A MySQL statement takes at most {MaxParameters} parameters; this one would have {MaxParameters + 1}."
                )
            );
        }

        if (_count == _slots.Length)
        {
            Array.Resize(ref _slots, Math.Max(8, _slots.Length * 2));
        }

        if (_values.Length - _used < bytes)
        {
            Array.Resize(ref _values, Math.Max(Math.Max(64, _values.Length * 2), _used + bytes));
        }
    }

    private void AppendDateTime(DateTime value)
    {
        Span<byte> bytes = stackalloc byte[11];
        BinaryCodecs.WriteDateTime(bytes, value);
        Append(ColumnTypes.DateTime, bytes, lengthEncoded: true);
    }

    private void AppendTime(TimeSpan value)
    {
        Span<byte> bytes = stackalloc byte[12];
        BinaryCodecs.WriteTime(bytes, value);
        Append(ColumnTypes.Time, bytes, lengthEncoded: true);
    }

    // Length -1 is NULL.
    private readonly record struct Slot(byte Type, int Offset, int Length, bool LengthEncoded);
}
