using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>A non-nullable enum property stored as its member name.</summary>
[Experimental("DRDATA001")]
internal sealed class EnumTextBinder<TEntity, TUnderlying>(in BinderSource source, Type enumType)
    : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, ScalarKind.String, acceptsNull: false)
    where TEntity : class
    where TUnderlying : struct, IBinaryInteger<TUnderlying>, IMinMaxValue<TUnderlying>
{
    private readonly Func<TEntity, TUnderlying> get = source.Getter.CreateDelegate<Func<TEntity, TUnderlying>>();
    private readonly Action<TEntity, TUnderlying> set = source.Setter.CreateDelegate<Action<TEntity, TUnderlying>>();
    private readonly EnumNames names = EnumNames.For(enumType);

    public override void Read(RowReader reader, int ordinal, TEntity entity)
    {
        if (reader.IsNull(ordinal))
            throw NullIntoNonNullable(enumType);
        if (!names.TryGetValue(reader.GetString(ordinal), out long value))
            throw UnknownName(enumType);
        set(entity, TUnderlying.CreateTruncating(value));
    }

    public override void Write(TEntity entity, ParameterWriter writer)
    {
        if (!names.TryGetName(EnumWidth<TUnderlying>.Widen(get(entity)), out string? name))
            throw NoName(enumType);
        writer.Add(name);
    }

    public override ScalarValue Snapshot(TEntity entity) =>
        names.TryGetName(EnumWidth<TUnderlying>.Widen(get(entity)), out string? name)
            ? ScalarValue.From(name)
            : throw NoName(enumType);

    // A value with no name matches nothing: a snapshot never holds one.
    public override bool Matches(TEntity entity, in ScalarValue value) =>
        names.TryGetName(EnumWidth<TUnderlying>.Widen(get(entity)), out string? name) && ScalarValue.From(name).Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal)
    {
        if (reader.IsNull(ordinal))
            throw NullIntoNonNullable(enumType);
        string text = reader.GetString(ordinal);
        if (!names.TryGetValue(text, out _))
            throw UnknownName(enumType);
        return ScalarValue.From(text);
    }
}
