using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Query;

/// <summary>
/// Reads one column as <typeparamref name="TResult"/> through the reader's typed getter, without boxing: every scalar type
/// the model maps, its nullable form, and enums and nullable enums through the widened integer kind they are stored as.
/// </summary>
/// <typeparam name="TResult">The type read.</typeparam>
[Experimental("DRDATA001")]
internal static class ScalarRead<TResult>
{
    private static readonly Func<RowReader, int, TResult> Reader = Choose();

    /// <summary>Reads the column at <paramref name="ordinal"/> of the reader's current row.</summary>
    /// <param name="reader">The reader, on a row.</param>
    /// <param name="ordinal">The column's ordinal.</param>
    /// <returns>The value; null for a NULL when <typeparamref name="TResult"/> can hold null.</returns>
    /// <exception cref="NotSupportedException"><typeparamref name="TResult"/> is not a scalar type the model maps.</exception>
    /// <exception cref="InvalidOperationException">
    /// An enum's column holds a value outside its underlying type's range, or a <see cref="uint"/> column (the row version,
    /// read as a bigint) one outside <see cref="uint"/>'s.
    /// </exception>
    public static TResult Read(RowReader reader, int ordinal) => Reader(reader, ordinal);

    // The typeof comparisons fold when the JIT or the AOT compiler specializes the class for a value type.
    private static Func<RowReader, int, TResult> Choose()
    {
        if (typeof(TResult) == typeof(bool))
            return As<bool>(static (r, o) => r.GetBoolean(o));
        if (typeof(TResult) == typeof(bool?))
            return As<bool?>(static (r, o) => r.IsNull(o) ? null : r.GetBoolean(o));
        if (typeof(TResult) == typeof(short))
            return As<short>(static (r, o) => r.GetInt16(o));
        if (typeof(TResult) == typeof(short?))
            return As<short?>(static (r, o) => r.IsNull(o) ? null : r.GetInt16(o));
        if (typeof(TResult) == typeof(int))
            return As<int>(static (r, o) => r.GetInt32(o));
        if (typeof(TResult) == typeof(int?))
            return As<int?>(static (r, o) => r.IsNull(o) ? null : r.GetInt32(o));
        if (typeof(TResult) == typeof(long))
            return As<long>(static (r, o) => r.GetInt64(o));
        if (typeof(TResult) == typeof(long?))
            return As<long?>(static (r, o) => r.IsNull(o) ? null : r.GetInt64(o));
        if (typeof(TResult) == typeof(uint))
            return As<uint>(static (r, o) => ToUInt32(r.GetInt64(o)));
        if (typeof(TResult) == typeof(uint?))
            return As<uint?>(static (r, o) => r.IsNull(o) ? null : ToUInt32(r.GetInt64(o)));
        if (typeof(TResult) == typeof(float))
            return As<float>(static (r, o) => r.GetSingle(o));
        if (typeof(TResult) == typeof(float?))
            return As<float?>(static (r, o) => r.IsNull(o) ? null : r.GetSingle(o));
        if (typeof(TResult) == typeof(double))
            return As<double>(static (r, o) => r.GetDouble(o));
        if (typeof(TResult) == typeof(double?))
            return As<double?>(static (r, o) => r.IsNull(o) ? null : r.GetDouble(o));
        if (typeof(TResult) == typeof(decimal))
            return As<decimal>(static (r, o) => r.GetDecimal(o));
        if (typeof(TResult) == typeof(decimal?))
            return As<decimal?>(static (r, o) => r.IsNull(o) ? null : r.GetDecimal(o));
        if (typeof(TResult) == typeof(Guid))
            return As<Guid>(static (r, o) => r.GetGuid(o));
        if (typeof(TResult) == typeof(Guid?))
            return As<Guid?>(static (r, o) => r.IsNull(o) ? null : r.GetGuid(o));
        if (typeof(TResult) == typeof(DateOnly))
            return As<DateOnly>(static (r, o) => r.GetDateOnly(o));
        if (typeof(TResult) == typeof(DateOnly?))
            return As<DateOnly?>(static (r, o) => r.IsNull(o) ? null : r.GetDateOnly(o));
        if (typeof(TResult) == typeof(TimeOnly))
            return As<TimeOnly>(static (r, o) => r.GetTimeOnly(o));
        if (typeof(TResult) == typeof(TimeOnly?))
            return As<TimeOnly?>(static (r, o) => r.IsNull(o) ? null : r.GetTimeOnly(o));
        if (typeof(TResult) == typeof(DateTime))
            return As<DateTime>(static (r, o) => r.GetDateTime(o));
        if (typeof(TResult) == typeof(DateTime?))
            return As<DateTime?>(static (r, o) => r.IsNull(o) ? null : r.GetDateTime(o));
        if (typeof(TResult) == typeof(DateTimeOffset))
            return As<DateTimeOffset>(static (r, o) => r.GetDateTimeOffset(o));
        if (typeof(TResult) == typeof(DateTimeOffset?))
            return As<DateTimeOffset?>(static (r, o) => r.IsNull(o) ? null : r.GetDateTimeOffset(o));
        if (typeof(TResult) == typeof(TimeSpan))
            return As<TimeSpan>(static (r, o) => r.GetTimeSpan(o));
        if (typeof(TResult) == typeof(TimeSpan?))
            return As<TimeSpan?>(static (r, o) => r.IsNull(o) ? null : r.GetTimeSpan(o));
        if (typeof(TResult) == typeof(string))
            return As<string?>(static (r, o) => r.IsNull(o) ? null : r.GetString(o));
        if (typeof(TResult) == typeof(byte[]))
            return As<byte[]?>(static (r, o) => r.IsNull(o) ? null : r.GetBytes(o));
        return ScalarTypes.TryClassify(typeof(TResult), out ScalarType scalar) && scalar.EnumType is { } enumType
            ? Enum(scalar, enumType)
            : static (_, _) => throw new NotSupportedException($"{typeof(TResult).Name} is not a scalar type a query reads.");
    }

    private static uint ToUInt32(long value) =>
        value is >= 0 and <= uint.MaxValue
            ? (uint)value
            : throw new InvalidOperationException("The column holds a value outside the range of UInt32.");

    private static Func<RowReader, int, TResult> As<T>(Func<RowReader, int, T> read) =>
        (Func<RowReader, int, TResult>)(object)read;

    private static Func<RowReader, int, TResult> Enum(ScalarType scalar, Type enumType) =>
        Type.GetTypeCode(System.Enum.GetUnderlyingType(enumType)) switch
        {
            TypeCode.Byte => Enum<byte>(scalar, enumType),
            TypeCode.SByte => Enum<sbyte>(scalar, enumType),
            TypeCode.Int16 => Enum<short>(scalar, enumType),
            TypeCode.UInt16 => Enum<ushort>(scalar, enumType),
            TypeCode.Int32 => Enum<int>(scalar, enumType),
            TypeCode.UInt32 => Enum<uint>(scalar, enumType),
            _ => Enum<long>(scalar, enumType),
        };

    private static Func<RowReader, int, TResult> Enum<TUnderlying>(ScalarType scalar, Type enumType)
        where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
    {
        ScalarKind kind = scalar.Kind;
        return scalar.Nullable
            ? (reader, ordinal) => NullableEnum<TUnderlying>(reader, ordinal, kind, enumType)
            : (reader, ordinal) => PlainEnum<TUnderlying>(reader, ordinal, kind, enumType);
    }

    // An enum has its underlying type's layout, and a nullable enum the nullable underlying type's.
    private static TResult PlainEnum<TUnderlying>(RowReader reader, int ordinal, ScalarKind kind, Type enumType)
        where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
    {
        TUnderlying value = Narrow<TUnderlying>(reader, ordinal, kind, enumType);
        return Unsafe.As<TUnderlying, TResult>(ref value);
    }

    private static TResult NullableEnum<TUnderlying>(RowReader reader, int ordinal, ScalarKind kind, Type enumType)
        where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
    {
        TUnderlying? value = reader.IsNull(ordinal) ? null : Narrow<TUnderlying>(reader, ordinal, kind, enumType);
        return Unsafe.As<TUnderlying?, TResult>(ref value);
    }

    private static TUnderlying Narrow<TUnderlying>(RowReader reader, int ordinal, ScalarKind kind, Type enumType)
        where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
    {
        if (!EnumWidth<TUnderlying>.TryNarrow(EnumWidth<TUnderlying>.ReadWide(reader, ordinal, kind), out TUnderlying value))
            throw new InvalidOperationException(
                $"The column holds a value outside the range of {enumType.Name}'s underlying type {typeof(TUnderlying).Name}."
            );
        return value;
    }
}
