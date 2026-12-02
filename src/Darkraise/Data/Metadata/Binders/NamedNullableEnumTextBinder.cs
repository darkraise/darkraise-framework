using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>A nullable enum property named with <c>Property&lt;TProperty&gt;(…)</c>, stored as its member name.</summary>
[Experimental("DRDATA001")]
internal sealed class NamedNullableEnumTextBinder<TEntity, TProperty, TUnderlying>(in BinderSource source, Type enumType)
    : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, ScalarKind.String, acceptsNull: true)
    where TEntity : class
    where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
{
    private readonly Func<TEntity, TProperty> get = source.Getter.CreateDelegate<Func<TEntity, TProperty>>();
    private readonly Action<TEntity, TProperty> set = source.Setter.CreateDelegate<Action<TEntity, TProperty>>();
    private readonly EnumNames names = EnumNames.For(enumType);

    public override void Read(RowReader reader, int ordinal, TEntity entity)
    {
        TUnderlying? value = null;
        if (!reader.IsNull(ordinal))
        {
            if (!names.TryGetValue(reader.GetString(ordinal), out long found))
                throw UnknownName(enumType);
            value = TUnderlying.CreateTruncating(found);
        }
        set(entity, Unsafe.As<TUnderlying?, TProperty>(ref value));
    }

    public override void Write(TEntity entity, ParameterWriter writer)
    {
        TProperty property = get(entity);
        TUnderlying? value = Unsafe.As<TProperty, TUnderlying?>(ref property);
        if (!value.HasValue)
            writer.AddNull(Kind);
        else if (names.TryGetName(EnumWidth<TUnderlying>.Widen(value.GetValueOrDefault()), out string? name))
            writer.Add(name);
        else
            throw NoName(enumType);
    }
}
