using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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

    private Slot[] _slots = [];
    private byte[] _values = [];
    private int _count;
    private int _used;

    internal int Count => _count;

    public override void Add(bool value) => throw NotYet(ScalarKind.Boolean);

    public override void Add(short value) => throw NotYet(ScalarKind.Int16);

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

    public override void Add(float value) => throw NotYet(ScalarKind.Single);

    public override void Add(double value) => throw NotYet(ScalarKind.Double);

    public override void Add(decimal value) => throw NotYet(ScalarKind.Decimal);

    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(ColumnTypes.VarString, TextCodecs.Encode(value, "A string parameter"), lengthEncoded: true);
    }

    public override void Add(byte[] value) => throw NotYet(ScalarKind.Bytes);

    public override void Add(Guid value) => throw NotYet(ScalarKind.Guid);

    public override void Add(DateOnly value) => throw NotYet(ScalarKind.DateOnly);

    public override void Add(TimeOnly value) => throw NotYet(ScalarKind.TimeOnly);

    public override void Add(DateTime value) => throw NotYet(ScalarKind.DateTime);

    public override void Add(DateTimeOffset value) => throw NotYet(ScalarKind.DateTimeOffset);

    public override void Add(TimeSpan value) => throw NotYet(ScalarKind.TimeSpan);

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

    private static NotSupportedException NotYet(ScalarKind kind) =>
        new($"MySQL parameters of kind {kind.ToString()} are not supported yet.");

    // Length -1 is NULL.
    private readonly record struct Slot(byte Type, int Offset, int Length, bool LengthEncoded);
}
