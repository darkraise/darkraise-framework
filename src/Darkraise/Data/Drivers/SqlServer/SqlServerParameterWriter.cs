using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// The SQL Server type a parameter is declared and sent as.
[Experimental("DRDATA001")]
internal enum ParameterType : byte
{
    Int,
    BigInt,
    NVarChar,
    NVarCharMax,
}

// One parameter as added: its type, and its value held as added (an integer, or the string itself).
[Experimental("DRDATA001")]
internal readonly record struct ParameterSlot(ParameterType Type, long Integer, string? Text, bool IsNull);

// Collects a command's parameters, positional @p0, @p1, … in the order they were added (decision 7), for the request
// writer to declare and send. Values are kept as added and encoded only when the request is written.
[Experimental("DRDATA001")]
internal sealed class SqlServerParameterWriter : ParameterWriter
{
    private ParameterSlot[] _slots = [];
    private int _count;

    internal int Count => _count;

    internal ReadOnlySpan<ParameterSlot> Slots => _slots.AsSpan(0, _count);

    public override void Add(int value) => Append(new ParameterSlot(ParameterType.Int, value, null, IsNull: false));

    public override void Add(long value) => Append(new ParameterSlot(ParameterType.BigInt, value, null, IsNull: false));

    // nvarchar(4000), or nvarchar(max) above 4,000 characters.
    public override void Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ParameterType type = value.Length > RequestWriter.MaxInlineChars ? ParameterType.NVarCharMax : ParameterType.NVarChar;
        Append(new ParameterSlot(type, 0, value, IsNull: false));
    }

    public override void AddNull(ScalarKind kind)
    {
        ParameterType type = kind switch
        {
            ScalarKind.Int32 => ParameterType.Int,
            ScalarKind.Int64 => ParameterType.BigInt,
            ScalarKind.String => ParameterType.NVarChar,
            _ => throw Unsupported(kind.ToString()),
        };
        Append(new ParameterSlot(type, 0, null, IsNull: true));
    }

    // Declared nvarchar(4000): no single type converts implicitly to more column types (spec §3.6).
    public override void AddNull() => Append(new ParameterSlot(ParameterType.NVarChar, 0, null, IsNull: true));

    public override void AddArray<T>(ReadOnlySpan<T> values) =>
        throw new NotSupportedException(
            "SQL Server has no array type, and the SQL Server driver does not send table-valued parameters, the type an array would need."
        );

    public override void Add(bool value) => throw Unsupported(nameof(Boolean));

    public override void Add(short value) => throw Unsupported(nameof(Int16));

    public override void Add(float value) => throw Unsupported(nameof(Single));

    public override void Add(double value) => throw Unsupported(nameof(Double));

    public override void Add(decimal value) => throw Unsupported(nameof(Decimal));

    public override void Add(byte[] value) => throw Unsupported("Bytes");

    public override void Add(Guid value) => throw Unsupported(nameof(Guid));

    public override void Add(DateOnly value) => throw Unsupported(nameof(DateOnly));

    public override void Add(TimeOnly value) => throw Unsupported(nameof(TimeOnly));

    public override void Add(DateTime value) => throw Unsupported(nameof(DateTime));

    public override void Add(DateTimeOffset value) => throw Unsupported(nameof(DateTimeOffset));

    public override void Add(TimeSpan value) => throw Unsupported(nameof(TimeSpan));

    private static NotSupportedException Unsupported(string kind) =>
        new($"The SQL Server driver does not send a {kind} parameter.");

    private void Append(in ParameterSlot slot)
    {
        if (_count == _slots.Length)
        {
            Array.Resize(ref _slots, Math.Max(4, 2 * _slots.Length));
        }

        _slots[_count++] = slot;
    }
}
