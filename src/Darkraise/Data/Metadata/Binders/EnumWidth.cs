using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>
/// An enum's underlying integer type against the widened kind it is stored as: a read narrows with a range check, a write
/// widens.
/// </summary>
[Experimental("DRDATA001")]
internal static class EnumWidth<TUnderlying>
    where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
{
    private static readonly long Min = long.CreateTruncating(TUnderlying.MinValue);
    private static readonly long Max = long.CreateTruncating(TUnderlying.MaxValue);

    public static long ReadWide(RowReader reader, int ordinal, ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Int16 => reader.GetInt16(ordinal),
            ScalarKind.Int32 => reader.GetInt32(ordinal),
            _ => reader.GetInt64(ordinal),
        };

    /// <summary>A non-null value of the widened kind as a long.</summary>
    public static long FromValue(in ScalarValue value) =>
        value.Kind switch
        {
            ScalarKind.Int16 => value.AsInt16(),
            ScalarKind.Int32 => value.AsInt32(),
            _ => value.AsInt64(),
        };

    public static bool TryNarrow(long wide, out TUnderlying value)
    {
        value = TUnderlying.CreateTruncating(wide);
        return wide >= Min && wide <= Max;
    }

    public static long Widen(TUnderlying value) => long.CreateTruncating(value);

    /// <summary>A widened value as the kind it is stored as.</summary>
    public static ScalarValue ToValue(ScalarKind kind, long wide) =>
        kind switch
        {
            ScalarKind.Int16 => ScalarValue.From((short)wide),
            ScalarKind.Int32 => ScalarValue.From((int)wide),
            _ => ScalarValue.From(wide),
        };

    public static void WriteWide(ParameterWriter writer, ScalarKind kind, long wide)
    {
        switch (kind)
        {
            case ScalarKind.Int16:
                writer.Add((short)wide);
                break;
            case ScalarKind.Int32:
                writer.Add((int)wide);
                break;
            default:
                writer.Add(wide);
                break;
        }
    }
}
