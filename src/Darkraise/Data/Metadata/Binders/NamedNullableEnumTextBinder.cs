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
            throw NoName(enumType, value.GetValueOrDefault());
    }

    public override ScalarValue Snapshot(TEntity entity)
    {
        TUnderlying? value = Value(entity);
        if (!value.HasValue)
            return ScalarValue.Null(Kind);
        return names.TryGetName(EnumWidth<TUnderlying>.Widen(value.GetValueOrDefault()), out string? name)
            ? ScalarValue.From(name)
            : throw NoName(enumType, value.GetValueOrDefault());
    }

    // A value with no name matches nothing: a snapshot never holds one.
    public override bool Matches(TEntity entity, in ScalarValue value)
    {
        TUnderlying? current = Value(entity);
        if (!current.HasValue)
            return value.Equals(ScalarValue.Null(Kind));
        return names.TryGetName(EnumWidth<TUnderlying>.Widen(current.GetValueOrDefault()), out string? name)
            && ScalarValue.From(name).Equals(value);
    }

    public override ScalarValue ReadValue(RowReader reader, int ordinal)
    {
        if (reader.IsNull(ordinal))
            return ScalarValue.Null(Kind);
        if (!names.TryGetWrittenName(reader.GetString(ordinal), out string? name))
            throw UnknownName(enumType);
        return ScalarValue.From(name);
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
            if (!names.TryGetValue(value.AsString(), out long found))
                throw UnknownName(enumType);
            result = TUnderlying.CreateTruncating(found);
        }
        set(entity, Unsafe.As<TUnderlying?, TProperty>(ref result));
    }

    // A boxed enum unboxes as its underlying type; a value with no name cannot be a stored key.
    public override bool TryConvertKey(object? value, out ScalarValue result)
    {
        if (
            value is not null
            && value.GetType() == enumType
            && names.TryGetName(EnumWidth<TUnderlying>.Widen((TUnderlying)value), out string? name)
        )
        {
            result = ScalarValue.From(name);
            return true;
        }

        result = default;
        return false;
    }
}
