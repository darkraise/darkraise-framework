using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// Configures a context's model in <c>OnModelCreating</c>: the entity types it maps and, per entity type, what overrides
/// the annotations and conventions. The model is built once per context type and shared by every instance.
/// </summary>
[Experimental("DRDATA001")]
public sealed class ModelBuilder : IModelConfiguration
{
    private readonly Dictionary<Type, EntityConfiguration> entities = [];
    private string? collation;

    internal ModelBuilder() { }

    /// <summary>The build's failures: set discovery adds to them, the build adds to them and throws them.</summary>
    internal ModelBuildFailures Failures { get; } = new();

    /// <summary>Adds <typeparamref name="TEntity"/> to the model, or returns a builder over its existing configuration.</summary>
    /// <typeparam name="TEntity">The entity type: a non-abstract class with a public parameterless constructor.</typeparam>
    /// <returns>A builder of the entity type.</returns>
    public EntityTypeBuilder<TEntity> Entity<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >()
        where TEntity : class => new(GetOrAdd<TEntity>(), this);

    /// <summary>Adds <typeparamref name="TEntity"/> to the model and configures it.</summary>
    /// <typeparam name="TEntity">The entity type: a non-abstract class with a public parameterless constructor.</typeparam>
    /// <param name="buildAction">Configures the entity type.</param>
    /// <returns>This builder.</returns>
    public ModelBuilder Entity<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(Action<EntityTypeBuilder<TEntity>> buildAction)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(buildAction);
        buildAction(Entity<TEntity>());
        return this;
    }

    /// <summary>
    /// Sets the collation of every string column that has none of its own
    /// (<see cref="PropertyBuilder{TProperty}.UseCollation(string)"/>), written after the column's type when the schema
    /// is created. Without it the columns take the database's default collation. On MySQL and SQL
    /// Server the name has only letters, digits and underscores.
    /// </summary>
    /// <param name="collation">The collation's name, such as <c>utf8mb4_0900_bin</c>.</param>
    /// <returns>This builder.</returns>
    public ModelBuilder UseCollation(string collation)
    {
        ArgumentException.ThrowIfNullOrEmpty(collation);
        this.collation = collation;
        return this;
    }

    /// <summary>The types in the model so far, in the order first named.</summary>
    internal IReadOnlyCollection<Type> EntityTypes => entities.Keys;

    /// <summary>Registers the type of a context's set property and records the property's name.</summary>
    internal void AddSet<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(string propertyName)
        where TEntity : class => GetOrAdd<TEntity>().AddSetName(propertyName);

    /// <exception cref="InvalidOperationException">The model has failures; the message lists every one.</exception>
    internal RuntimeModel Build(Type contextType, StoreTypeMapping mapping, NullabilityReader nullability) =>
        ModelConventions.Build(entities.Values, Failures, contextType, mapping, nullability, collation);

    EntityConfiguration<TEntity> IModelConfiguration.GetOrAdd<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >() => GetOrAdd<TEntity>();

    private EntityConfiguration<TEntity> GetOrAdd<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >()
        where TEntity : class
    {
        if (entities.TryGetValue(typeof(TEntity), out EntityConfiguration? found))
            return (EntityConfiguration<TEntity>)found;
        EntityConfiguration<TEntity> added = new();
        entities.Add(typeof(TEntity), added);
        return added;
    }
}
