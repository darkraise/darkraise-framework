using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data;

/// <summary>The entities of type <typeparamref name="TEntity"/> in a context. Get one from <c>DbContext.Set&lt;TEntity&gt;()</c>.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
public sealed class DbSet<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : ISetRegistration
    where TEntity : class
{
    private readonly DbContext context;

    internal DbSet(DbContext context) => this.context = context;

    void ISetRegistration.Register(ModelBuilder modelBuilder, string propertyName) => modelBuilder.AddSet<TEntity>(propertyName);

    internal RuntimeEntityType<TEntity> GetEntityType()
    {
        if (context.GetModel().FindEntityType(typeof(TEntity)) is RuntimeEntityType<TEntity> entityType)
            return entityType;
        string entity = typeof(TEntity).Name;
        string options = context.Options.ContextType.Name;
        throw new InvalidOperationException(
            $"The entity type {entity} is not in the model of {context.GetType().Name}, built from DbContextOptions<{options}>. "
                + $"Add a DbSet<{entity}> property to {options}, or call modelBuilder.Entity<{entity}>() in its OnModelCreating."
        );
    }
}
