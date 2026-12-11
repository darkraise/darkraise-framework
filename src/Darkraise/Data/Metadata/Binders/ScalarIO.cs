using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>
/// The typed read and write of one <see cref="ScalarKind"/>'s CLR type. Each branch folds away when <typeparamref name="T"/>
/// is a value type, so a value is never boxed.
/// </summary>
[Experimental("DRDATA001")]
internal static class ScalarIO<T>
{
    public static T Read(RowReader reader, int ordinal)
    {
        if (typeof(T) == typeof(bool))
            return As(reader.GetBoolean(ordinal));
        if (typeof(T) == typeof(short))
            return As(reader.GetInt16(ordinal));
        if (typeof(T) == typeof(int))
            return As(reader.GetInt32(ordinal));
        if (typeof(T) == typeof(long))
            return As(reader.GetInt64(ordinal));
        if (typeof(T) == typeof(float))
            return As(reader.GetSingle(ordinal));
        if (typeof(T) == typeof(double))
            return As(reader.GetDouble(ordinal));
        if (typeof(T) == typeof(decimal))
            return As(reader.GetDecimal(ordinal));
        if (typeof(T) == typeof(Guid))
            return As(reader.GetGuid(ordinal));
        if (typeof(T) == typeof(DateOnly))
            return As(reader.GetDateOnly(ordinal));
        if (typeof(T) == typeof(TimeOnly))
            return As(reader.GetTimeOnly(ordinal));
        if (typeof(T) == typeof(DateTime))
            return As(reader.GetDateTime(ordinal));
        if (typeof(T) == typeof(DateTimeOffset))
            return As(reader.GetDateTimeOffset(ordinal));
        if (typeof(T) == typeof(TimeSpan))
            return As(reader.GetTimeSpan(ordinal));
        if (typeof(T) == typeof(string))
            return As(reader.GetString(ordinal));
        if (typeof(T) == typeof(byte[]))
            return As(reader.GetBytes(ordinal));
        throw new UnreachableException();
    }

    public static void Write(ParameterWriter writer, T value)
    {
        if (typeof(T) == typeof(bool))
            writer.Add(Unsafe.As<T, bool>(ref value));
        else if (typeof(T) == typeof(short))
            writer.Add(Unsafe.As<T, short>(ref value));
        else if (typeof(T) == typeof(int))
            writer.Add(Unsafe.As<T, int>(ref value));
        else if (typeof(T) == typeof(long))
            writer.Add(Unsafe.As<T, long>(ref value));
        else if (typeof(T) == typeof(float))
            writer.Add(Unsafe.As<T, float>(ref value));
        else if (typeof(T) == typeof(double))
            writer.Add(Unsafe.As<T, double>(ref value));
        else if (typeof(T) == typeof(decimal))
            writer.Add(Unsafe.As<T, decimal>(ref value));
        else if (typeof(T) == typeof(Guid))
            writer.Add(Unsafe.As<T, Guid>(ref value));
        else if (typeof(T) == typeof(DateOnly))
            writer.Add(Unsafe.As<T, DateOnly>(ref value));
        else if (typeof(T) == typeof(TimeOnly))
            writer.Add(Unsafe.As<T, TimeOnly>(ref value));
        else if (typeof(T) == typeof(DateTime))
            writer.Add(Unsafe.As<T, DateTime>(ref value));
        else if (typeof(T) == typeof(DateTimeOffset))
            writer.Add(Unsafe.As<T, DateTimeOffset>(ref value));
        else if (typeof(T) == typeof(TimeSpan))
            writer.Add(Unsafe.As<T, TimeSpan>(ref value));
        else if (typeof(T) == typeof(string))
            writer.Add(Unsafe.As<T, string>(ref value));
        else if (typeof(T) == typeof(byte[]))
            writer.Add(Unsafe.As<T, byte[]>(ref value));
        else
            throw new UnreachableException();
    }

    /// <summary>The value, holding a byte array itself; a null reference gives the null of its kind.</summary>
    public static ScalarValue ToValue(T value)
    {
        if (typeof(T) == typeof(bool))
            return ScalarValue.From(Unsafe.As<T, bool>(ref value));
        if (typeof(T) == typeof(short))
            return ScalarValue.From(Unsafe.As<T, short>(ref value));
        if (typeof(T) == typeof(int))
            return ScalarValue.From(Unsafe.As<T, int>(ref value));
        if (typeof(T) == typeof(long))
            return ScalarValue.From(Unsafe.As<T, long>(ref value));
        if (typeof(T) == typeof(float))
            return ScalarValue.From(Unsafe.As<T, float>(ref value));
        if (typeof(T) == typeof(double))
            return ScalarValue.From(Unsafe.As<T, double>(ref value));
        if (typeof(T) == typeof(decimal))
            return ScalarValue.From(Unsafe.As<T, decimal>(ref value));
        if (typeof(T) == typeof(Guid))
            return ScalarValue.From(Unsafe.As<T, Guid>(ref value));
        if (typeof(T) == typeof(DateOnly))
            return ScalarValue.From(Unsafe.As<T, DateOnly>(ref value));
        if (typeof(T) == typeof(TimeOnly))
            return ScalarValue.From(Unsafe.As<T, TimeOnly>(ref value));
        if (typeof(T) == typeof(DateTime))
            return ScalarValue.From(Unsafe.As<T, DateTime>(ref value));
        if (typeof(T) == typeof(DateTimeOffset))
            return ScalarValue.From(Unsafe.As<T, DateTimeOffset>(ref value));
        if (typeof(T) == typeof(TimeSpan))
            return ScalarValue.From(Unsafe.As<T, TimeSpan>(ref value));
        if (typeof(T) == typeof(string))
            return ScalarValue.From(Unsafe.As<T, string?>(ref value));
        if (typeof(T) == typeof(byte[]))
            return ScalarValue.From(Unsafe.As<T, byte[]?>(ref value));
        throw new UnreachableException();
    }

    /// <summary>As <see cref="ToValue"/>, with a byte array copied, so that a change made in place differs from it.</summary>
    public static ScalarValue Snapshot(T value)
    {
        if (typeof(T) == typeof(byte[]) && Unsafe.As<T, byte[]?>(ref value) is { } bytes)
            return ScalarValue.From(bytes.AsSpan().ToArray());
        return ToValue(value);
    }

    /// <summary>The value of a non-null <paramref name="value"/> of the kind <typeparamref name="T"/> is written as.</summary>
    public static T FromValue(in ScalarValue value)
    {
        if (typeof(T) == typeof(bool))
            return As(value.AsBoolean());
        if (typeof(T) == typeof(short))
            return As(value.AsInt16());
        if (typeof(T) == typeof(int))
            return As(value.AsInt32());
        if (typeof(T) == typeof(long))
            return As(value.AsInt64());
        if (typeof(T) == typeof(float))
            return As(value.AsSingle());
        if (typeof(T) == typeof(double))
            return As(value.AsDouble());
        if (typeof(T) == typeof(decimal))
            return As(value.AsDecimal());
        if (typeof(T) == typeof(Guid))
            return As(value.AsGuid());
        if (typeof(T) == typeof(DateOnly))
            return As(value.AsDateOnly());
        if (typeof(T) == typeof(TimeOnly))
            return As(value.AsTimeOnly());
        if (typeof(T) == typeof(DateTime))
            return As(value.AsDateTime());
        if (typeof(T) == typeof(DateTimeOffset))
            return As(value.AsDateTimeOffset());
        if (typeof(T) == typeof(TimeSpan))
            return As(value.AsTimeSpan());
        if (typeof(T) == typeof(string))
            return As(value.AsString());
        if (typeof(T) == typeof(byte[]))
            return As(value.AsBytes());
        throw new UnreachableException();
    }

    private static T As<TValue>(TValue value) => Unsafe.As<TValue, T>(ref value);
}
