using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>How a property's CLR type maps to a scalar kind.</summary>
/// <param name="Kind">The kind written: an enum's widened integer kind.</param>
/// <param name="Nullable">Whether the type is a <see cref="System.Nullable{T}"/>; false for reference types.</param>
/// <param name="EnumType">The enum type, for an enum or a nullable enum; otherwise null.</param>
[Experimental("DRDATA001")]
internal readonly record struct ScalarType(ScalarKind Kind, bool Nullable, Type? EnumType);

/// <summary>Classifies the CLR types the model maps to a column.</summary>
[Experimental("DRDATA001")]
internal static class ScalarTypes
{
    public static bool TryClassify(Type type, out ScalarType scalar)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type? underlying = System.Nullable.GetUnderlyingType(type);
        bool nullable = underlying is not null;
        Type plain = underlying ?? type;

        if (plain.IsEnum)
        {
            ScalarKind? widened = WidenedKind(plain.GetEnumUnderlyingType());
            scalar = widened is { } kind ? new ScalarType(kind, nullable, plain) : default;
            return widened is not null;
        }

        ScalarKind? found = KindOf(plain);
        if (found is null)
        {
            scalar = default;
            return false;
        }
        scalar = new ScalarType(found.Value, nullable, null);
        return true;
    }

    // An enum is stored in the narrowest kind that holds every value of its underlying type; ulong has none.
    private static ScalarKind? WidenedKind(Type underlying) =>
        Type.GetTypeCode(underlying) switch
        {
            TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 => ScalarKind.Int16,
            TypeCode.UInt16 or TypeCode.Int32 => ScalarKind.Int32,
            TypeCode.UInt32 or TypeCode.Int64 => ScalarKind.Int64,
            _ => null,
        };

    private static ScalarKind? KindOf(Type type)
    {
        if (type == typeof(bool))
            return ScalarKind.Boolean;
        if (type == typeof(short))
            return ScalarKind.Int16;
        if (type == typeof(int))
            return ScalarKind.Int32;
        if (type == typeof(long))
            return ScalarKind.Int64;
        if (type == typeof(float))
            return ScalarKind.Single;
        if (type == typeof(double))
            return ScalarKind.Double;
        if (type == typeof(decimal))
            return ScalarKind.Decimal;
        if (type == typeof(string))
            return ScalarKind.String;
        if (type == typeof(byte[]))
            return ScalarKind.Bytes;
        if (type == typeof(Guid))
            return ScalarKind.Guid;
        if (type == typeof(DateOnly))
            return ScalarKind.DateOnly;
        if (type == typeof(TimeOnly))
            return ScalarKind.TimeOnly;
        if (type == typeof(DateTime))
            return ScalarKind.DateTime;
        if (type == typeof(DateTimeOffset))
            return ScalarKind.DateTimeOffset;
        if (type == typeof(TimeSpan))
            return ScalarKind.TimeSpan;
        return null;
    }
}
