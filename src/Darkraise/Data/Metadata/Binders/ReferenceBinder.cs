using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>A <see cref="string"/> or <see cref="byte"/>[] property.</summary>
[Experimental("DRDATA001")]
internal sealed class ReferenceBinder<TEntity, T>(in BinderSource source, ScalarKind kind)
    : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, kind, acceptsNull: true)
    where TEntity : class
    where T : class
{
    private readonly Func<TEntity, T?> get = source.Getter.CreateDelegate<Func<TEntity, T?>>();
    private readonly Action<TEntity, T?> set = source.Setter.CreateDelegate<Action<TEntity, T?>>();

    public override void Read(RowReader reader, int ordinal, TEntity entity) =>
        set(entity, reader.IsNull(ordinal) ? null : ScalarIO<T>.Read(reader, ordinal));

    public override void Write(TEntity entity, ParameterWriter writer)
    {
        T? value = get(entity);
        if (value is null)
            writer.AddNull(Kind);
        else
            ScalarIO<T>.Write(writer, value);
    }

    public override ScalarValue Snapshot(TEntity entity) =>
        get(entity) is { } value ? ScalarIO<T>.Snapshot(value) : ScalarValue.Null(Kind);

    public override bool Matches(TEntity entity, in ScalarValue value) =>
        (get(entity) is { } current ? ScalarIO<T>.ToValue(current) : ScalarValue.Null(Kind)).Equals(value);

    public override ScalarValue ReadValue(RowReader reader, int ordinal) =>
        reader.IsNull(ordinal) ? ScalarValue.Null(Kind) : ScalarIO<T>.ToValue(ScalarIO<T>.Read(reader, ordinal));

    public override void Set(TEntity entity, in ScalarValue value) =>
        set(entity, value.IsNull ? null : ScalarIO<T>.FromValue(value));

    public override bool TryConvertKey(object? value, out ScalarValue result)
    {
        if (value is T key)
        {
            result = ScalarIO<T>.Snapshot(key);
            return true;
        }

        result = default;
        return false;
    }
}
