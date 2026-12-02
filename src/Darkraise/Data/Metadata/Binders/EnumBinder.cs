using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>
/// A non-nullable enum property stored as its widened integer kind. Its accessors are bound as delegates over the
/// underlying integer type, which the runtime accepts for an enum.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class EnumBinder<TEntity, TUnderlying>(in BinderSource source, ScalarKind kind, Type enumType)
    : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, kind, acceptsNull: false)
    where TEntity : class
    where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
{
    private readonly Func<TEntity, TUnderlying> get = source.Getter.CreateDelegate<Func<TEntity, TUnderlying>>();
    private readonly Action<TEntity, TUnderlying> set = source.Setter.CreateDelegate<Action<TEntity, TUnderlying>>();

    public override void Read(RowReader reader, int ordinal, TEntity entity)
    {
        if (reader.IsNull(ordinal))
            throw NullIntoNonNullable(enumType);
        if (!EnumWidth<TUnderlying>.TryNarrow(EnumWidth<TUnderlying>.ReadWide(reader, ordinal, Kind), out TUnderlying value))
            throw OutOfRange(enumType, typeof(TUnderlying));
        set(entity, value);
    }

    public override void Write(TEntity entity, ParameterWriter writer) =>
        EnumWidth<TUnderlying>.WriteWide(writer, Kind, EnumWidth<TUnderlying>.Widen(get(entity)));

    public override ScalarValue Snapshot(TEntity entity) =>
        EnumWidth<TUnderlying>.ToValue(Kind, EnumWidth<TUnderlying>.Widen(get(entity)));

    public override bool Matches(TEntity entity, in ScalarValue value) => Snapshot(entity).Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal)
    {
        if (reader.IsNull(ordinal))
            throw NullIntoNonNullable(enumType);
        long wide = EnumWidth<TUnderlying>.ReadWide(reader, ordinal, Kind);
        if (!EnumWidth<TUnderlying>.TryNarrow(wide, out _))
            throw OutOfRange(enumType, typeof(TUnderlying));
        return EnumWidth<TUnderlying>.ToValue(Kind, wide);
    }

    public override void Set(TEntity entity, in ScalarValue value)
    {
        if (value.IsNull)
            throw NullIntoNonNullable(enumType);
        if (!EnumWidth<TUnderlying>.TryNarrow(EnumWidth<TUnderlying>.FromValue(value), out TUnderlying narrow))
            throw OutOfRange(enumType, typeof(TUnderlying));
        set(entity, narrow);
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
