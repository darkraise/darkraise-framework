using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>Configures a relationship started by <c>HasOne</c>, until its inverse side is named.</summary>
/// <typeparam name="TEntity">The type that declares the reference navigation.</typeparam>
/// <typeparam name="TRelated">The navigation's target type.</typeparam>
[Experimental("DRDATA001")]
public sealed class ReferenceNavigationBuilder<TEntity, TRelated>
    where TEntity : class
    where TRelated : class
{
    private readonly RelationshipConfiguration configuration;

    internal ReferenceNavigationBuilder(RelationshipConfiguration configuration) => this.configuration = configuration;

    /// <summary>Makes the relationship one-to-many, <typeparamref name="TEntity"/> being the dependent.</summary>
    /// <param name="navigationExpression">The inverse collection navigation (<c>c =&gt; c.Orders</c>); null for none.</param>
    /// <returns>A builder of the one-to-many relationship.</returns>
    /// <exception cref="ArgumentException">The expression names anything but a property of the entity.</exception>
    public ReferenceCollectionBuilder<TRelated, TEntity> WithMany(
        Expression<Func<TRelated, IEnumerable<TEntity>?>>? navigationExpression = null
    )
    {
        configuration.Many = true;
        configuration.InverseName = BuilderNames.Navigation(navigationExpression);
        return new ReferenceCollectionBuilder<TRelated, TEntity>(configuration);
    }

    /// <summary>Makes the relationship one-to-one; <c>HasForeignKey&lt;TDependent&gt;</c> names its dependent.</summary>
    /// <param name="navigationExpression">The inverse reference navigation (<c>p =&gt; p.Customer</c>); null for none.</param>
    /// <returns>A builder of the one-to-one relationship.</returns>
    /// <exception cref="ArgumentException">The expression names anything but a property of the entity.</exception>
    public ReferenceReferenceBuilder<TEntity, TRelated> WithOne(Expression<Func<TRelated, TEntity?>>? navigationExpression = null)
    {
        configuration.Many = false;
        configuration.InverseName = BuilderNames.Navigation(navigationExpression);
        return new ReferenceReferenceBuilder<TEntity, TRelated>(configuration);
    }
}

/// <summary>Configures a relationship started by <c>HasMany</c>, until its inverse side is named.</summary>
/// <typeparam name="TEntity">The type that declares the collection navigation.</typeparam>
/// <typeparam name="TRelated">The type of the collection's members.</typeparam>
[Experimental("DRDATA001")]
public sealed class CollectionNavigationBuilder<TEntity, TRelated>
    where TEntity : class
    where TRelated : class
{
    private readonly RelationshipConfiguration configuration;
    private readonly IModelConfiguration? model;

    internal CollectionNavigationBuilder(RelationshipConfiguration configuration, IModelConfiguration? model)
    {
        this.configuration = configuration;
        this.model = model;
    }

    /// <summary>Makes the relationship one-to-many, <typeparamref name="TEntity"/> being the principal.</summary>
    /// <param name="navigationExpression">The inverse reference navigation (<c>o =&gt; o.Customer</c>); null for none.</param>
    /// <returns>A builder of the one-to-many relationship.</returns>
    /// <exception cref="ArgumentException">The expression names anything but a property of the entity.</exception>
    public ReferenceCollectionBuilder<TEntity, TRelated> WithOne(
        Expression<Func<TRelated, TEntity?>>? navigationExpression = null
    )
    {
        configuration.Many = false;
        configuration.InverseName = BuilderNames.Navigation(navigationExpression);
        return new ReferenceCollectionBuilder<TEntity, TRelated>(configuration);
    }

    /// <summary>Makes the relationship many-to-many, through a join entity type.</summary>
    /// <param name="navigationExpression">The inverse collection navigation (<c>t =&gt; t.Posts</c>); null for none.</param>
    /// <returns>A builder of the many-to-many relationship.</returns>
    /// <exception cref="ArgumentException">The expression names anything but a property of the entity.</exception>
    public CollectionCollectionBuilder<TEntity, TRelated> WithMany(
        Expression<Func<TRelated, IEnumerable<TEntity>?>>? navigationExpression = null
    )
    {
        configuration.Many = true;
        configuration.InverseName = BuilderNames.Navigation(navigationExpression);
        return new CollectionCollectionBuilder<TEntity, TRelated>(configuration, model);
    }
}

/// <summary>Configures a one-to-many relationship; a later call wins per facet.</summary>
/// <typeparam name="TPrincipal">The principal type, the one side.</typeparam>
/// <typeparam name="TDependent">The dependent type, the many side, which holds the foreign key.</typeparam>
[Experimental("DRDATA001")]
public sealed class ReferenceCollectionBuilder<TPrincipal, TDependent>
    where TPrincipal : class
    where TDependent : class
{
    private readonly RelationshipConfiguration configuration;

    internal ReferenceCollectionBuilder(RelationshipConfiguration configuration) => this.configuration = configuration;

    /// <summary>Sets the dependent's foreign-key properties, in principal-key order.</summary>
    /// <param name="foreignKeyExpression">
    /// A property (<c>o =&gt; o.CustomerId</c>) or an anonymous type of properties (<c>o =&gt; new { o.A, o.B }</c>).
    /// The anonymous-type form raises trim warning IL2026 at the call site; <see cref="HasForeignKey(string[])"/> does not.
    /// </param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">The expression names anything but properties of the dependent.</exception>
    public ReferenceCollectionBuilder<TPrincipal, TDependent> HasForeignKey(
        Expression<Func<TDependent, object?>> foreignKeyExpression
    )
    {
        configuration.ForeignKeyNames = MemberExpressions.PropertyNames(foreignKeyExpression, allowComposite: true);
        return this;
    }

    /// <summary>Sets the dependent's foreign-key properties, in principal-key order; a name no property has declares a shadow property.</summary>
    /// <param name="foreignKeyPropertyNames">The foreign key's properties.</param>
    /// <returns>This builder.</returns>
    public ReferenceCollectionBuilder<TPrincipal, TDependent> HasForeignKey(params string[] foreignKeyPropertyNames)
    {
        configuration.ForeignKeyNames = BuilderNames.Properties(foreignKeyPropertyNames);
        return this;
    }

    /// <summary>Sets whether every dependent must have a principal; a required foreign key's columns are <c>not null</c>.</summary>
    /// <param name="required">Whether the relationship is required.</param>
    /// <returns>This builder.</returns>
    public ReferenceCollectionBuilder<TPrincipal, TDependent> IsRequired(bool required = true)
    {
        configuration.Required = required;
        return this;
    }

    /// <summary>Sets what deleting the principal, or severing a dependent, does to the dependents.</summary>
    /// <param name="deleteBehavior">The behaviour.</param>
    /// <returns>This builder.</returns>
    public ReferenceCollectionBuilder<TPrincipal, TDependent> OnDelete(DeleteBehavior deleteBehavior)
    {
        configuration.DeleteBehavior = deleteBehavior;
        return this;
    }

    /// <summary>Names the foreign-key constraint; the default is <c>FK_&lt;dependent table&gt;_&lt;principal table&gt;_&lt;columns&gt;</c>.</summary>
    /// <param name="name">The constraint's name.</param>
    /// <returns>This builder.</returns>
    public ReferenceCollectionBuilder<TPrincipal, TDependent> HasConstraintName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.ConstraintName = name;
        return this;
    }
}

/// <summary>Configures a one-to-one relationship; a later call wins per facet.</summary>
/// <typeparam name="TEntity">The type whose builder started the relationship.</typeparam>
/// <typeparam name="TRelated">The other type.</typeparam>
[Experimental("DRDATA001")]
public sealed class ReferenceReferenceBuilder<TEntity, TRelated>
    where TEntity : class
    where TRelated : class
{
    private readonly RelationshipConfiguration configuration;

    internal ReferenceReferenceBuilder(RelationshipConfiguration configuration) => this.configuration = configuration;

    /// <summary>Names the dependent and sets its foreign-key properties, in principal-key order.</summary>
    /// <typeparam name="TDependent">The dependent: <typeparamref name="TEntity"/> or <typeparamref name="TRelated"/>.</typeparam>
    /// <param name="foreignKeyExpression">
    /// A property (<c>p =&gt; p.CustomerId</c>) or an anonymous type of properties (<c>p =&gt; new { p.A, p.B }</c>).
    /// The anonymous-type form raises trim warning IL2026 at the call site; <see cref="HasForeignKey{TDependent}(string[])"/> does not.
    /// </param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">The expression names anything but properties of the dependent.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="TDependent"/> is neither side of the relationship.</exception>
    public ReferenceReferenceBuilder<TEntity, TRelated> HasForeignKey<TDependent>(
        Expression<Func<TDependent, object?>> foreignKeyExpression
    )
        where TDependent : class =>
        SetForeignKey(typeof(TDependent), MemberExpressions.PropertyNames(foreignKeyExpression, allowComposite: true));

    /// <summary>Names the dependent and sets its foreign-key properties; a name no property has declares a shadow property.</summary>
    /// <typeparam name="TDependent">The dependent: <typeparamref name="TEntity"/> or <typeparamref name="TRelated"/>.</typeparam>
    /// <param name="foreignKeyPropertyNames">The foreign key's properties, in principal-key order.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TDependent"/> is neither side of the relationship.</exception>
    public ReferenceReferenceBuilder<TEntity, TRelated> HasForeignKey<TDependent>(params string[] foreignKeyPropertyNames)
        where TDependent : class => SetForeignKey(typeof(TDependent), BuilderNames.Properties(foreignKeyPropertyNames));

    /// <summary>Sets whether every dependent must have a principal; a required foreign key's columns are <c>not null</c>.</summary>
    /// <param name="required">Whether the relationship is required.</param>
    /// <returns>This builder.</returns>
    public ReferenceReferenceBuilder<TEntity, TRelated> IsRequired(bool required = true)
    {
        configuration.Required = required;
        return this;
    }

    /// <summary>Sets what deleting the principal, or severing the dependent, does to the dependent.</summary>
    /// <param name="deleteBehavior">The behaviour.</param>
    /// <returns>This builder.</returns>
    public ReferenceReferenceBuilder<TEntity, TRelated> OnDelete(DeleteBehavior deleteBehavior)
    {
        configuration.DeleteBehavior = deleteBehavior;
        return this;
    }

    /// <summary>Names the foreign-key constraint; the default is <c>FK_&lt;dependent table&gt;_&lt;principal table&gt;_&lt;columns&gt;</c>.</summary>
    /// <param name="name">The constraint's name.</param>
    /// <returns>This builder.</returns>
    public ReferenceReferenceBuilder<TEntity, TRelated> HasConstraintName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.ConstraintName = name;
        return this;
    }

    private ReferenceReferenceBuilder<TEntity, TRelated> SetForeignKey(Type dependent, IReadOnlyList<string> names)
    {
        if (dependent != typeof(TEntity) && dependent != typeof(TRelated))
            throw new InvalidOperationException(
                $"The dependent {dependent.Name} is neither {typeof(TEntity).Name} nor {typeof(TRelated).Name}, the two sides of the relationship."
            );
        configuration.DependentType = dependent;
        configuration.ForeignKeyNames = names;
        return this;
    }
}

/// <summary>Configures a many-to-many relationship's join entity type.</summary>
/// <typeparam name="TLeft">The type whose builder started the relationship.</typeparam>
/// <typeparam name="TRight">The other type.</typeparam>
[Experimental("DRDATA001")]
public sealed class CollectionCollectionBuilder<TLeft, TRight>
    where TLeft : class
    where TRight : class
{
    private readonly RelationshipConfiguration configuration;
    private readonly IModelConfiguration? model;

    internal CollectionCollectionBuilder(RelationshipConfiguration configuration, IModelConfiguration? model)
    {
        this.configuration = configuration;
        this.model = model;
    }

    /// <summary>Names the implicit join entity type, and so its table; the default joins the two types' names in ordinal order.</summary>
    /// <param name="joinEntityName">The join entity type's name.</param>
    /// <returns>This builder.</returns>
    public CollectionCollectionBuilder<TLeft, TRight> UsingEntity(string joinEntityName)
    {
        ArgumentException.ThrowIfNullOrEmpty(joinEntityName);
        configuration.JoinEntityName = joinEntityName;
        configuration.JoinEntityType = null;
        return this;
    }

    /// <summary>Joins through <typeparamref name="TJoin"/>, which this call adds to the model as <c>Entity&lt;TJoin&gt;()</c> does.</summary>
    /// <typeparam name="TJoin">The join entity type, with a foreign key to each side.</typeparam>
    /// <returns>A builder of the join entity type.</returns>
    public EntityTypeBuilder<TJoin> UsingEntity<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TJoin
    >()
        where TJoin : class
    {
        configuration.JoinEntityType = typeof(TJoin);
        configuration.JoinEntityName = null;
        return new EntityTypeBuilder<TJoin>(model?.GetOrAdd<TJoin>() ?? new EntityConfiguration<TJoin>(), model);
    }
}

/// <summary>Reads the navigation a builder lambda names, and checks lists of property names.</summary>
[Experimental("DRDATA001")]
internal static class BuilderNames
{
    /// <summary>The property a member access on the lambda's parameter names, conversions removed; null for no lambda.</summary>
    /// <exception cref="ArgumentException">The lambda is anything else; the message names the expression.</exception>
    public static string? Navigation(LambdaExpression? lambda)
    {
        if (lambda is null)
            return null;
        Expression body = lambda.Body;
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
            body = convert.Operand;
        if (body is MemberExpression { Member: PropertyInfo property } access && access.Expression == lambda.Parameters[0])
            return property.Name;
        throw new ArgumentException(
            $"The expression '{lambda}' must name a navigation property of the entity, as in 'o => o.Customer'.",
            nameof(lambda)
        );
    }

    /// <exception cref="ArgumentException">The list is empty or holds an empty name.</exception>
    public static string[] Properties(string[] propertyNames)
    {
        ArgumentNullException.ThrowIfNull(propertyNames);
        if (propertyNames.Length == 0)
            throw new ArgumentException("At least one property name is required.", nameof(propertyNames));
        foreach (string name in propertyNames)
            ArgumentException.ThrowIfNullOrEmpty(name, nameof(propertyNames));
        return [.. propertyNames];
    }
}
