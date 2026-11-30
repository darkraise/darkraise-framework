using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Data.Drivers.Postgres.Types;

namespace Darkraise.Data.Drivers.Postgres;

// Collects a command's parameters, each checked when it is added, and writes them in binary into a Bind.
[Experimental("DRDATA001")]
internal sealed class PostgresParameterWriter : ParameterWriter
{
    private Slot[] _slots = [];
    private int _count;

    internal int Count => _count;

    public override void Add(bool value) => throw NotYet(ScalarKind.Boolean);

    public override void Add(short value) => throw NotYet(ScalarKind.Int16);

    public override void Add(int value) => Append(new Slot(TypeOids.Int4, value, null, 4));

    public override void Add(long value) => Append(new Slot(TypeOids.Int8, value, null, 8));

    public override void Add(float value) => throw NotYet(ScalarKind.Single);

    public override void Add(double value) => throw NotYet(ScalarKind.Double);

    public override void Add(decimal value) => throw NotYet(ScalarKind.Decimal);

    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Append(new Slot(TypeOids.Text, 0, value, TextCodec.ByteCount(value)));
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
        uint oid = kind switch
        {
            ScalarKind.Int32 => TypeOids.Int4,
            ScalarKind.Int64 => TypeOids.Int8,
            ScalarKind.String => TypeOids.Text,
            _ when Enum.IsDefined(kind) => throw NotYet(kind),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "The kind is not a ScalarKind member."),
        };
        Append(new Slot(oid, 0, null, -1));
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
            Slot slot = _slots[i];
            if (slot.ByteCount < 0)
            {
                writer.WriteBindNull();
                continue;
            }

            switch (slot.Oid)
            {
                case TypeOids.Int4:
                    Int32Codec.Write(writer, (int)slot.Integer);
                    break;
                case TypeOids.Int8:
                    Int64Codec.Write(writer, slot.Integer);
                    break;
                default:
                    TextCodec.Write(writer, slot.Text!, slot.ByteCount);
                    break;
            }
        }
    }

    private static NotSupportedException NotYet(ScalarKind kind) => new($"{kind.ToString()} parameters arrive in a later task.");

    private void Append(Slot slot)
    {
        if (_count == _slots.Length)
        {
            Array.Resize(ref _slots, Math.Max(4, _count * 2));
        }

        _slots[_count++] = slot;
    }

    // ByteCount -1 is a NULL.
    private readonly record struct Slot(uint Oid, long Integer, string? Text, int ByteCount);
}
