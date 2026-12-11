using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>A property of a value kind's <see cref="Nullable{T}"/>.</summary>
[Experimental("DRDATA001")]
internal sealed class NullableValueBinder<TEntity, T>(in BinderSource source, ScalarKind kind)
    : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, kind, acceptsNull: true)
    where TEntity : class
    where T : struct
{
    private readonly Func<TEntity, T?> get = source.Getter.CreateDelegate<Func<TEntity, T?>>();
    private readonly Action<TEntity, T?> set = source.Setter.CreateDelegate<Action<TEntity, T?>>();

    public override void Read(RowReader reader, int ordinal, TEntity entity) =>
        set(entity, reader.IsNull(ordinal) ? null : ScalarIO<T>.Read(reader, ordinal));

    public override void Write(TEntity entity, ParameterWriter writer)
    {
        T? value = get(entity);
        if (value.HasValue)
            ScalarIO<T>.Write(writer, value.GetValueOrDefault());
        else
            writer.AddNull(Kind);
    }

    public override ScalarValue Snapshot(TEntity entity) => Value(get(entity));

    public override bool Matches(TEntity entity, in ScalarValue value) => Value(get(entity)).Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal) =>
        reader.IsNull(ordinal) ? ScalarValue.Null(Kind) : ScalarIO<T>.ToValue(ScalarIO<T>.Read(reader, ordinal));

    private ScalarValue Value(T? value) =>
        value.HasValue ? ScalarIO<T>.ToValue(value.GetValueOrDefault()) : ScalarValue.Null(Kind);

    public override void Set(TEntity entity, in ScalarValue value) =>
        set(entity, value.IsNull ? null : ScalarIO<T>.FromValue(value));

    public override bool TryConvertKey(object? value, out ScalarValue result)
    {
        if (value is T key)
        {
            result = ScalarIO<T>.ToValue(key);
            return true;
        }

        result = default;
        return false;
    }
}
