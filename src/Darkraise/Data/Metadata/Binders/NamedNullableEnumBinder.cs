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
}
