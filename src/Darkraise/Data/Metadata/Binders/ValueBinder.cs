using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>A property of a non-nullable value kind.</summary>
[Experimental("DRDATA001")]
internal sealed class ValueBinder<TEntity, T>(in BinderSource source, ScalarKind kind)
    : ColumnBinder<TEntity>(source.EntityName, source.PropertyName, kind, acceptsNull: false)
    where TEntity : class
    where T : struct
{
    private readonly Func<TEntity, T> get = source.Getter.CreateDelegate<Func<TEntity, T>>();
    private readonly Action<TEntity, T> set = source.Setter.CreateDelegate<Action<TEntity, T>>();

    public override void Read(RowReader reader, int ordinal, TEntity entity)
    {
        if (reader.IsNull(ordinal))
            throw NullIntoNonNullable(typeof(T));
        set(entity, ScalarIO<T>.Read(reader, ordinal));
    }

    public override void Write(TEntity entity, ParameterWriter writer) => ScalarIO<T>.Write(writer, get(entity));
}
