using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>An entity of type <typeparamref name="TEntity"/> and the state its context tracks it in.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
public sealed class EntityEntry<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : EntityEntry
    where TEntity : class
{
    private readonly StateManager manager;
    private readonly RuntimeEntityType<TEntity> type;

    internal EntityEntry(StateManager manager, RuntimeEntityType<TEntity> type, TEntity entity)
    {
        this.manager = manager;
        this.type = type;
        Entity = entity;
    }

    /// <summary>The entity.</summary>
    public new TEntity Entity { get; }

    private protected override object EntityObject => Entity;

    private protected override StateManager Manager => manager;

    private protected override RuntimeEntityType EntityType => type;

    /// <summary>The reference navigation <paramref name="navigationPropertyPath"/> names, to read, set or load it.</summary>
    /// <typeparam name="TProperty">The navigation's target type.</typeparam>
    /// <param name="navigationPropertyPath">The navigation, as <c>e =&gt; e.Navigation</c>.</param>
    /// <returns>The navigation's entry.</returns>
    /// <exception cref="ArgumentException">The expression does not name a reference navigation of the entity type.</exception>
    public ReferenceEntry<TEntity, TProperty> Reference<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TProperty
    >(Expression<Func<TEntity, TProperty?>> navigationPropertyPath)
        where TProperty : class
    {
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);
        string? name = NameOf(navigationPropertyPath);
        return name is not null && type.FindNavigation(name) is { IsCollection: false } navigation
            ? new ReferenceEntry<TEntity, TProperty>(manager, type, Entity, navigation)
            : throw NotANavigation("reference", nameof(navigationPropertyPath));
    }

    /// <summary>The collection navigation <paramref name="navigationPropertyPath"/> names, to read, set or load it.</summary>
    /// <typeparam name="TProperty">The type of the collection's entities.</typeparam>
    /// <param name="navigationPropertyPath">The navigation, as <c>e =&gt; e.Navigation</c>.</param>
    /// <returns>The navigation's entry.</returns>
    /// <exception cref="ArgumentException">The expression does not name a collection navigation of the entity type.</exception>
    public CollectionEntry<TEntity, TProperty> Collection<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TProperty
    >(Expression<Func<TEntity, IEnumerable<TProperty>>> navigationPropertyPath)
        where TProperty : class
    {
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);
        string? name = NameOf(navigationPropertyPath);
        if (name is not null && type.FindNavigation(name) is { IsCollection: true } navigation)
            return new CollectionEntry<TEntity, TProperty>(manager, type, Entity, name, (CollectionAccessor)navigation.Accessor);
        foreach (RuntimeSkipNavigation skip in type.SkipNavigations)
        {
            if (skip.Name == name)
                return new CollectionEntry<TEntity, TProperty>(manager, type, Entity, name, skip.Accessor);
        }
        throw NotANavigation("collection", nameof(navigationPropertyPath));
    }

    // The member a lambda reads from its parameter, through a conversion the compiler may add; null for any other body.
    private static string? NameOf(LambdaExpression path)
    {
        Expression body = path.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : path.Body;
        return body is MemberExpression { Expression: ParameterExpression parameter } member && parameter == path.Parameters[0]
            ? member.Member.Name
            : null;
    }

    private ArgumentException NotANavigation(string kind, string parameter) =>
        new($"The expression must name a {kind} navigation of {type.DisplayName}, as e => e.Navigation.", parameter);

    private protected override EntityState GetState()
    {
        if (manager.Find(Entity) is not { } entry)
            return EntityState.Detached;
        manager.DetectChanges(entry);
        return entry.State;
    }

    private protected override void SetState(EntityState state) => manager.SetState(type, Entity, state);
}
