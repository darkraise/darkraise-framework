using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;

namespace Darkraise.Data;

/// <summary>The context's reads of a tracked entity's row, through the select by key of its set (<c>FindAsync</c>'s).</summary>
[Experimental("DRDATA001")]
internal sealed class EntryReader(DbContext context) : IEntryReader
{
    /// <inheritdoc/>
    public Task<object?[]?> ReadAsync(InternalEntry entry, string operation, CancellationToken cancellationToken)
    {
        var reader = new Typed(context, entry, operation, cancellationToken);
        entry.EntityType.Accept(reader);
        return reader.Result!;
    }

    private sealed class Typed(DbContext context, InternalEntry entry, string operation, CancellationToken cancellationToken)
        : IEntityTypeVisitor
    {
        public Task<object?[]?>? Result { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class =>
            Result = context.Set<TEntity>().ReadValuesAsync(entry, operation, cancellationToken).AsTask();
    }
}
