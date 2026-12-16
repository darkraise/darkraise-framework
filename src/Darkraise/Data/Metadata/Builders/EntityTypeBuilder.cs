using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>
/// Configures how an entity type maps to its table. Calls for the same target configure the same facets, the later call
/// winning per facet; property names are checked against the mapped properties when the model is built.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
public sealed class EntityTypeBuilder<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
>
    where TEntity : class
{
    private readonly EntityConfiguration<TEntity> configuration;
    private readonly IModelConfiguration? model;

    internal EntityTypeBuilder(EntityConfiguration<TEntity> configuration, IModelConfiguration? model = null)
    {
        this.configuration = configuration;
        this.model = model;
    }

    /// <summary>Maps the entity type to a table, keeping the schema of a <c>[Table]</c> annotation.</summary>
    /// <param name="name">The table's name.</param>
    /// <returns>This builder.</returns>
    public EntityTypeBuilder<TEntity> ToTable(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.Table = name;
        return this;
    }

    /// <summary>Maps the entity type to a table in a schema.</summary>
    /// <param name="name">The table's name.</param>
    /// <param name="schema">The table's schema; null for the default schema.</param>
    /// <returns>This builder.</returns>
    // ToTable(name, null) names the default schema, not a missing table configuration.
    [OverloadResolutionPriority(1)]
    public EntityTypeBuilder<TEntity> ToTable(string name, string? schema)
    {
        ToTable(name);
        configuration.Schema = schema;
        configuration.SchemaSet = true;
        return this;
    }

    /// <summary>Configures the entity type's table, keeping its name and schema.</summary>
    /// <param name="buildAction">Configures the table.</param>
    /// <returns>This builder.</returns>
    public EntityTypeBuilder<TEntity> ToTable(Action<TableBuilder<TEntity>> buildAction)
    {
        ArgumentNullException.ThrowIfNull(buildAction);
        buildAction(new TableBuilder<TEntity>(configuration));
        return this;
    }

    /// <summary>Maps the entity type to a table, keeping the schema of a <c>[Table]</c> annotation, and configures it.</summary>
    /// <param name="name">The table's name.</param>
    /// <param name="buildAction">Configures the table.</param>
    /// <returns>This builder.</returns>
    public EntityTypeBuilder<TEntity> ToTable(string name, Action<TableBuilder<TEntity>> buildAction)
    {
        ArgumentNullException.ThrowIfNull(buildAction);
        return ToTable(name).ToTable(buildAction);
    }

    /// <summary>Maps the entity type to a table in a schema and configures it.</summary>
    /// <param name="name">The table's name.</param>
    /// <param name="schema">The table's schema; null for the default schema.</param>
    /// <param name="buildAction">Configures the table.</param>
    /// <returns>This builder.</returns>
    public EntityTypeBuilder<TEntity> ToTable(string name, string? schema, Action<TableBuilder<TEntity>> buildAction)
    {
        ArgumentNullException.ThrowIfNull(buildAction);
        return ToTable(name, schema).ToTable(buildAction);
    }

    /// <summary>
    /// Makes the entity type keyless: it is read like an entity, never tracked, saved or found. A <c>[Key]</c> annotation
    /// is ignored; <c>HasKey</c> as well fails the model build.
    /// </summary>
    /// <returns>This builder.</returns>
    public EntityTypeBuilder<TEntity> HasNoKey()
    {
        configuration.Keyless = true;
        return this;
    }

    /// <summary>
    /// Maps a keyless entity type to a view in the default schema, replacing its table mapping; null maps it to nothing,
    /// so it is read only through raw SQL.
    /// </summary>
    /// <param name="name">The view's name, or null for no view.</param>
    /// <returns>This builder.</returns>
    public EntityTypeBuilder<TEntity> ToView(string? name) => ToView(name, null);

    /// <summary>
    /// Maps a keyless entity type to a view, replacing its table mapping; a null name maps it to nothing, so it is read
    /// only through raw SQL.
    /// </summary>
    /// <param name="name">The view's name, or null for no view.</param>
    /// <param name="schema">The view's schema; null for the default schema.</param>
    /// <returns>This builder.</returns>
    public EntityTypeBuilder<TEntity> ToView(string? name, string? schema)
    {
        if (name is not null)
            ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.ViewSet = true;
        configuration.View = name;
        configuration.ViewSchema = schema;
        return this;
    }

    /// <summary>Sets the primary key, replacing any key configured before.</summary>
    /// <param name="keyExpression">
    /// A property (<c>o =&gt; o.Id</c>) or an anonymous type of properties in key order (<c>o =&gt; new { o.A, o.B }</c>).
    /// The anonymous-type form raises trim warning IL2026 at the call site; <see cref="HasKey(string[])"/> does not.
    /// </param>
    /// <returns>A builder of the key.</returns>
    /// <exception cref="ArgumentException">The expression names anything but properties of the entity.</exception>
    public KeyBuilder HasKey(Expression<Func<TEntity, object?>> keyExpression) =>
        SetKey(MemberExpressions.PropertyNames(keyExpression, allowComposite: true));

    /// <summary>Sets the primary key, replacing any key configured before.</summary>
    /// <param name="propertyNames">The key's properties, in key order.</param>
    /// <returns>A builder of the key.</returns>
    public KeyBuilder HasKey(params string[] propertyNames) => SetKey(Names(propertyNames));

    /// <summary>Configures a mapped property.</summary>
    /// <typeparam name="TProperty">The property's type.</typeparam>
    /// <param name="propertyExpression">The property, as <c>o =&gt; o.Name</c>.</param>
    /// <returns>A builder of the property.</returns>
    /// <exception cref="ArgumentException">The expression names anything but a property of the entity.</exception>
    public PropertyBuilder<TProperty> Property<TProperty>(Expression<Func<TEntity, TProperty>> propertyExpression)
    {
        string name = MemberExpressions.PropertyNames(propertyExpression, allowComposite: false)[0];
        PropertyConfiguration property = configuration.GetOrAddProperty(name);
        property.NamedBinder =
            (Func<BinderSource, ColumnBinder<TEntity>>)(static source => ColumnBinders.CreateNamed<TEntity, TProperty>(source));
        return new PropertyBuilder<TProperty>(property);
    }

    /// <summary>
    /// Configures a property by name: a CLR property of the entity, or a shadow property the entity type maps to a column
    /// but the class does not declare.
    /// </summary>
    /// <typeparam name="TProperty">The property's type.</typeparam>
    /// <param name="propertyName">The property's name.</param>
    /// <returns>A builder of the property.</returns>
    public PropertyBuilder<TProperty> Property<TProperty>(string propertyName)
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        PropertyConfiguration property = configuration.GetOrAddProperty(propertyName);
        property.DeclaredType = typeof(TProperty);
        property.NamedBinder =
            (Func<BinderSource, ColumnBinder<TEntity>>)(static source => ColumnBinders.CreateNamed<TEntity, TProperty>(source));
        return new PropertyBuilder<TProperty>(property);
    }

    /// <summary>
    /// Starts configuring a relationship in which <typeparamref name="TEntity"/> references one <typeparamref name="TRelated"/>;
    /// <typeparamref name="TRelated"/> joins the model as <c>Entity&lt;TRelated&gt;()</c> adds it.
    /// </summary>
    /// <typeparam name="TRelated">The related type.</typeparam>
    /// <param name="navigationExpression">The reference navigation (<c>o =&gt; o.Customer</c>); null for none.</param>
    /// <returns>A builder that names the inverse side.</returns>
    /// <exception cref="ArgumentException">The expression names anything but a property of the entity.</exception>
    public ReferenceNavigationBuilder<TEntity, TRelated> HasOne<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TRelated
    >(Expression<Func<TEntity, TRelated?>>? navigationExpression = null)
        where TRelated : class
    {
        RelationshipConfiguration relationship = configuration.GetOrAddRelationship(
            BuilderNames.Navigation(navigationExpression),
            isCollection: false,
            typeof(TRelated)
        );
        model?.GetOrAdd<TRelated>();
        return new ReferenceNavigationBuilder<TEntity, TRelated>(relationship);
    }

    /// <summary>
    /// Starts configuring a relationship in which <typeparamref name="TEntity"/> holds many <typeparamref name="TRelated"/>;
    /// <typeparamref name="TRelated"/> joins the model as <c>Entity&lt;TRelated&gt;()</c> adds it.
    /// </summary>
    /// <typeparam name="TRelated">The related type.</typeparam>
    /// <param name="navigationExpression">The collection navigation (<c>c =&gt; c.Orders</c>); null for none.</param>
    /// <returns>A builder that names the inverse side.</returns>
    /// <exception cref="ArgumentException">The expression names anything but a property of the entity.</exception>
    public CollectionNavigationBuilder<TEntity, TRelated> HasMany<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TRelated
    >(Expression<Func<TEntity, IEnumerable<TRelated>?>>? navigationExpression = null)
        where TRelated : class
    {
        RelationshipConfiguration relationship = configuration.GetOrAddRelationship(
            BuilderNames.Navigation(navigationExpression),
            isCollection: true,
            typeof(TRelated)
        );
        model?.GetOrAdd<TRelated>();
        return new CollectionNavigationBuilder<TEntity, TRelated>(relationship, model);
    }

    /// <summary>Configures an index; calling it again for the same properties configures the same index.</summary>
    /// <param name="indexExpression">
    /// A property (<c>o =&gt; o.Placed</c>) or an anonymous type of properties in index order. The anonymous-type form
    /// raises trim warning IL2026 at the call site; <see cref="HasIndex(string[])"/> does not.
    /// </param>
    /// <returns>A builder of the index.</returns>
    /// <exception cref="ArgumentException">The expression names anything but properties of the entity.</exception>
    public IndexBuilder HasIndex(Expression<Func<TEntity, object?>> indexExpression) =>
        new(configuration.GetOrAddIndex(MemberExpressions.PropertyNames(indexExpression, allowComposite: true)));

    /// <summary>Configures an index; calling it again for the same properties configures the same index.</summary>
    /// <param name="propertyNames">The indexed properties, in index order.</param>
    /// <returns>A builder of the index.</returns>
    public IndexBuilder HasIndex(params string[] propertyNames) => new(configuration.GetOrAddIndex(Names(propertyNames)));

    private KeyBuilder SetKey(IReadOnlyList<string> propertyNames)
    {
        KeyConfiguration key = new(propertyNames);
        configuration.Key = key;
        return new KeyBuilder(key);
    }

    private static string[] Names(string[] propertyNames) => BuilderNames.Properties(propertyNames);
}
