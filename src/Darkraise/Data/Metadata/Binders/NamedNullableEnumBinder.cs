using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>
/// A nullable enum property named with <c>Property&lt;TProperty&gt;(…)</c>, stored as its widened integer kind.
/// <typeparamref name="TProperty"/> is the property's <see cref="Nullable{T}"/> of the enum, reinterpreted as the
/// <see cref="Nullable{T}"/> of its underlying type, which has the same layout.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class NamedNullableEnumBinder<TEntity, TProperty, TUnderlying>(
    in BinderSource source,
    ScalarKind kind,
    Type enumType
) : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, kind, acceptsNull: true)
    where TEntity : class
    where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
{
    private readonly Func<TEntity, TProperty> get = source.Getter.CreateDelegate<Func<TEntity, TProperty>>();
    private readonly Action<TEntity, TProperty> set = source.Setter.CreateDelegate<Action<TEntity, TProperty>>();

    public override void Read(RowReader reader, int ordinal, TEntity entity)
    {
        TUnderlying? value = null;
        if (!reader.IsNull(ordinal))
        {
            if (!EnumWidth<TUnderlying>.TryNarrow(EnumWidth<TUnderlying>.ReadWide(reader, ordinal, Kind), out TUnderlying narrow))
                throw OutOfRange(enumType, typeof(TUnderlying));
            value = narrow;
        }
        set(entity, Unsafe.As<TUnderlying?, TProperty>(ref value));
    }

    public override void Write(TEntity entity, ParameterWriter writer)
    {
        TProperty property = get(entity);
        TUnderlying? value = Unsafe.As<TProperty, TUnderlying?>(ref property);
        if (value.HasValue)
            EnumWidth<TUnderlying>.WriteWide(writer, Kind, EnumWidth<TUnderlying>.Widen(value.GetValueOrDefault()));
        else
            writer.AddNull(Kind);
    }

    public override ScalarValue Snapshot(TEntity entity)
    {
        TUnderlying? value = Value(entity);
        return value.HasValue
            ? EnumWidth<TUnderlying>.ToValue(Kind, EnumWidth<TUnderlying>.Widen(value.GetValueOrDefault()))
            : ScalarValue.Null(Kind);
    }

    public override bool Matches(TEntity entity, in ScalarValue value) => Snapshot(entity).Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal)
    {
        if (reader.IsNull(ordinal))
            return ScalarValue.Null(Kind);
        long wide = EnumWidth<TUnderlying>.ReadWide(reader, ordinal, Kind);
        if (!EnumWidth<TUnderlying>.TryNarrow(wide, out _))
            throw OutOfRange(enumType, typeof(TUnderlying));
        return EnumWidth<TUnderlying>.ToValue(Kind, wide);
    }

    private TUnderlying? Value(TEntity entity)
    {
        TProperty property = get(entity);
        return Unsafe.As<TProperty, TUnderlying?>(ref property);
    }

    public override void Set(TEntity entity, in ScalarValue value)
    {
        TUnderlying? result = null;
        if (!value.IsNull)
        {
            if (!EnumWidth<TUnderlying>.TryNarrow(EnumWidth<TUnderlying>.FromValue(value), out TUnderlying narrow))
                throw OutOfRange(enumType, typeof(TUnderlying));
            result = narrow;
        }
        set(entity, Unsafe.As<TUnderlying?, TProperty>(ref result));
    }

    // A boxed enum unboxes as its underlying type.
    public override bool TryConvertKey(object? value, out ScalarValue result)
    {
        if (value is not null && value.GetType() == enumType)
        {
            result = EnumWidth<TUnderlying>.ToValue(Kind, EnumWidth<TUnderlying>.Widen((TUnderlying)value));
            return true;
        }

        result = default;
        return false;
    }
}
