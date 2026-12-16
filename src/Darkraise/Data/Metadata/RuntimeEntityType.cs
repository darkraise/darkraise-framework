using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>An entity type of a built model.</summary>
[Experimental("DRDATA001")]
internal abstract class RuntimeEntityType
{
    private protected RuntimeEntityType(
        Type clrType,
        string table,
        string? schema,
        IReadOnlyList<RuntimeProperty> properties,
        RuntimeKey? key,
        IReadOnlyList<RuntimeIndex> indexes,
        bool hasView,
        string? view,
        string? viewSchema,
        string? name
    )
    {
        ClrType = clrType;
        Name = name ?? clrType.FullName ?? clrType.Name;
        DisplayName = name ?? clrType.Name;
        Table = table;
        Schema = schema;
        Properties = properties;
        Key = key;
        Indexes = indexes;
        HasView = hasView;
        View = view;
        ViewSchema = viewSchema;
    }

    public Type ClrType { get; }

    /// <summary>
    /// The name unique in the model, which orders and prints it: the CLR type's full name, or a join entity's own name.
    /// </summary>
    public string Name { get; }

    /// <summary>The name messages print: the CLR type's short name, or a join entity's own name.</summary>
    public string DisplayName { get; }

    public string Table { get; }

    public string? Schema { get; }

    /// <summary>
    /// The mapped properties, shadow ones included: the key's in key order, then the rest ordinally by name.
    /// </summary>
    public IReadOnlyList<RuntimeProperty> Properties
    {
        get;
        private protected set
        {
            field = value;
            tokens = null;
        }
    }

    private IReadOnlyList<RuntimeProperty>? tokens;

    /// <summary>The concurrency tokens that are not key properties, in property order; empty for a type with none.</summary>
    public IReadOnlyList<RuntimeProperty> Tokens =>
        tokens ??= [.. Properties.Where(property => property.IsConcurrencyToken && Key?.Properties.Contains(property) != true)];

    /// <summary>The row version; null for a type with none.</summary>
    public RuntimeProperty? RowVersion => Tokens.FirstOrDefault(property => property.IsRowVersion);

    /// <summary>The number of shadow properties: the length of an entity's shadow values.</summary>
    public int ShadowCount { get; private protected set; }

    /// <summary>The primary key; null for a keyless type.</summary>
    public RuntimeKey? Key { get; }

    public bool IsKeyless => Key is null;

    /// <summary>
    /// The key of a keyed type. Tracking, saving and finding reach only keyed types; a keyless type here is refused as
    /// read only.
    /// </summary>
    /// <exception cref="InvalidOperationException">The type is keyless.</exception>
    public RuntimeKey RequiredKey => Key ?? throw ReadOnly();

    /// <summary>Refuses a keyless type: it is never tracked, saved or found.</summary>
    /// <exception cref="InvalidOperationException">The type is keyless.</exception>
    public void ThrowIfKeyless()
    {
        if (Key is null)
            throw ReadOnly();
    }

    private InvalidOperationException ReadOnly() => new($"The entity type {ClrType.Name} has no key, so it is read only.");

    /// <summary>Whether <c>ToView</c> mapped the type, a null name included; such a type has no table.</summary>
    public bool HasView { get; }

    /// <summary>Whether the type maps to <see cref="Table"/>: it was not mapped to a view.</summary>
    public bool HasTable => !HasView;

    /// <summary>Whether <c>HasTrigger</c> declared a trigger on the table.</summary>
    public bool HasTriggers { get; internal set; }

    /// <summary>The view's name; null when <see cref="HasView"/> is false or <c>ToView(null)</c> was called.</summary>
    public string? View { get; }

    public string? ViewSchema { get; }

    /// <remarks>The relationship stage adds one per foreign key while the model is built.</remarks>
    public IReadOnlyList<RuntimeIndex> Indexes { get; internal set; }

    /// <summary>The relationships in which this type is the dependent.</summary>
    public IReadOnlyList<RuntimeForeignKey> ForeignKeys { get; internal set; } = [];

    /// <summary>The relationships in which this type is the principal.</summary>
    public IReadOnlyList<RuntimeForeignKey> ReferencingForeignKeys { get; internal set; } = [];

    /// <summary>The reference and collection navigations, ordinally by name.</summary>
    public IReadOnlyList<RuntimeNavigation> Navigations { get; internal set; } = [];

    /// <summary>The many-to-many navigations, ordinally by name.</summary>
    public IReadOnlyList<RuntimeSkipNavigation> SkipNavigations { get; internal set; } = [];

    /// <summary>The navigation named <paramref name="name"/>, compared ordinally; null when there is none.</summary>
    public RuntimeNavigation? FindNavigation(string name)
    {
        foreach (RuntimeNavigation navigation in Navigations)
            if (string.Equals(navigation.Name, name, StringComparison.Ordinal))
                return navigation;
        return null;
    }

    /// <summary>
    /// Adds the shadow foreign-key properties the relationship stage declared, each at its place among the properties
    /// after the key, renumbering the properties and the shadow values.
    /// </summary>
    internal abstract void AddShadowProperties(IReadOnlyList<RuntimeProperty> shadows);

    // Numbers each shadow property's value in property order.
    private protected void NumberShadows()
    {
        int count = 0;
        foreach (RuntimeProperty property in Properties)
            if (property.IsShadow)
                property.ShadowIndex = count++;
        ShadowCount = count;
    }

    /// <summary>Calls <paramref name="visitor"/> with this entity type as its typed <c>RuntimeEntityType&lt;TEntity&gt;</c>.</summary>
    public abstract void Accept(IEntityTypeVisitor visitor);

    /// <summary>
    /// Calls <paramref name="visitor"/> with this entity type as its typed <c>RuntimeEntityType&lt;TRelated&gt;</c>, for
    /// code that already holds the other type's argument.
    /// </summary>
    public abstract void AcceptRelated<TEntity>(IRelatedTypeVisitor<TEntity> visitor)
        where TEntity : class;

    /// <summary>The accessor of <paramref name="property"/>, a navigation of this type to <paramref name="target"/>.</summary>
    /// <exception cref="ArgumentException">
    /// The property is neither of the target's type nor a supported collection of it, or has no getter.
    /// </exception>
    public abstract NavigationAccessor CreateNavigationAccessor(PropertyInfo property, RuntimeEntityType target);

    /// <summary>Whether <paramref name="value"/> is an entity of this type.</summary>
    public abstract bool IsInstance(object value);

    /// <summary>Writes the value of the property at <paramref name="index"/> of <paramref name="entity"/> as a parameter.</summary>
    /// <param name="entity">An entity of this type (<see cref="IsInstance"/>).</param>
    /// <param name="index">The index of a property that is not a shadow property.</param>
    /// <param name="writer">The command's parameter writer.</param>
    public abstract void WriteProperty(object entity, int index, ParameterWriter writer);
}

/// <summary>Code that needs an entity type's type argument, reached from a <see cref="RuntimeEntityType"/> by <c>Accept</c>.</summary>
[Experimental("DRDATA001")]
internal interface IEntityTypeVisitor
{
    void Visit<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type)
        where TEntity : class;
}

/// <summary>
/// Code that needs the type arguments of two entity types: <typeparamref name="TEntity"/>, which it is generic over, and
/// the one whose <see cref="RuntimeEntityType.AcceptRelated{TEntity}"/> calls it back.
/// </summary>
/// <typeparam name="TEntity">The entity type the visitor was made for.</typeparam>
[Experimental("DRDATA001")]
internal interface IRelatedTypeVisitor<TEntity>
    where TEntity : class
{
    void Visit<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TRelated
    >(RuntimeEntityType<TRelated> related)
        where TRelated : class;
}

/// <summary>A built entity type with its typed binders.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class RuntimeEntityType<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : RuntimeEntityType
    where TEntity : class
{
    /// <exception cref="ArgumentException">
    /// The binders do not match the properties one to one, a shadow property's being a <see cref="ShadowBinder{TEntity}"/>.
    /// </exception>
    public RuntimeEntityType(
        string table,
        string? schema,
        IReadOnlyList<RuntimeProperty> properties,
        RuntimeKey? key,
        IReadOnlyList<RuntimeIndex> indexes,
        IReadOnlyList<ColumnBinder<TEntity>> binders,
        bool hasView = false,
        string? view = null,
        string? viewSchema = null,
        string? name = null
    )
        : base(typeof(TEntity), table, schema, properties, key, indexes, hasView, view, viewSchema, name)
    {
        if (binders.Count != properties.Count)
            throw new ArgumentException($"{typeof(TEntity).Name}: one binder per property is required.", nameof(binders));
        for (int i = 0; i < binders.Count; i++)
            if (properties[i].IsShadow != binders[i] is ShadowBinder<TEntity>)
                throw new ArgumentException(
                    $"{typeof(TEntity).Name}.{properties[i].Name}: a shadow property needs a shadow binder, and only it.",
                    nameof(binders)
                );
        keyIndexes = key is null ? [] : [.. key.Properties.Select(property => property.Index)];
        SetBinders(binders);
    }

    private ColumnBinder<TEntity>[] binderArray = [];
    private ShadowBinder<TEntity>?[] shadowBinders = [];
    private readonly int[] keyIndexes;

    /// <summary>One binder per property, at the property's index.</summary>
    public IReadOnlyList<ColumnBinder<TEntity>> Binders { get; private set; } = [];

    // Key properties come first, so adding a shadow property after them leaves the key's indexes unchanged.
    internal override void AddShadowProperties(IReadOnlyList<RuntimeProperty> shadows)
    {
        if (shadows.Count == 0)
            return;
        Dictionary<RuntimeProperty, ColumnBinder<TEntity>> binderOf = [];
        for (int i = 0; i < Properties.Count; i++)
            binderOf.Add(Properties[i], binderArray[i]);
        foreach (RuntimeProperty shadow in shadows)
            binderOf.Add(shadow, ColumnBinders.Shadow<TEntity>(typeof(TEntity).Name, shadow));
        int keyCount = keyIndexes.Length;
        RuntimeProperty[] properties =
        [
            .. Properties.Take(keyCount),
            .. Properties.Skip(keyCount).Concat(shadows).OrderBy(property => property.Name, StringComparer.Ordinal),
        ];
        for (int i = 0; i < properties.Length; i++)
            properties[i].Index = i;
        Properties = properties;
        SetBinders([.. properties.Select(property => binderOf[property])]);
    }

    private void SetBinders(IReadOnlyList<ColumnBinder<TEntity>> binders)
    {
        Binders = binders;
        binderArray = [.. binders];
        shadowBinders = [.. binders.Select(binder => binder as ShadowBinder<TEntity>)];
        NumberShadows();
    }

    /// <summary>New shadow values, each a shadow property's default; empty when the type has no shadow property.</summary>
    public ScalarValue[] CreateShadow()
    {
        if (ShadowCount == 0)
            return [];
        ScalarValue[] shadow = new ScalarValue[ShadowCount];
        foreach (ShadowBinder<TEntity>? binder in shadowBinders)
            if (binder is not null)
                shadow[binder.Property.ShadowIndex] = binder.Default;
        return shadow;
    }

    /// <summary>A new entity, from its public parameterless constructor.</summary>
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Callers hold the entity type, not its type argument; keeping it an instance member keeps every per-entity operation on the entity type."
    )]
    public TEntity Create() => Activator.CreateInstance<TEntity>();

    /// <summary>The number of <see cref="ulong"/> words <c>Compare</c> writes: one bit per property.</summary>
    public int ChangeWords => (binderArray.Length + 63) / 64;

    /// <summary>Whether the key has more than one property; read only for a keyed type.</summary>
    public bool HasCompositeKey => keyIndexes.Length > 1;

    /// <summary>Every property's value in property order, each byte array copied; each shadow property at its default.</summary>
    /// <exception cref="InvalidOperationException">An enum stored as text holds a value with no member name.</exception>
    public ScalarValue[] Snapshot(TEntity entity) => Snapshot(entity, null);

    /// <summary>
    /// Every property's value in property order, each byte array copied, a shadow property's read from
    /// <paramref name="shadow"/> (its default when <paramref name="shadow"/> is null).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="shadow"/> is not one value per shadow property.</exception>
    /// <exception cref="InvalidOperationException">An enum stored as text holds a value with no member name.</exception>
    public ScalarValue[] Snapshot(TEntity entity, ScalarValue[]? shadow)
    {
        CheckShadow(shadow);
        ScalarValue[] values = new ScalarValue[binderArray.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = shadowBinders[i] is { } binder ? binder.Snapshot(shadow) : binderArray[i].Snapshot(entity);
        return values;
    }

    /// <summary>
    /// Clears <paramref name="changed"/>, then sets bit <c>i % 64</c> of word <c>i / 64</c> for each property <c>i</c>
    /// whose value differs from <paramref name="snapshot"/>; allocates nothing.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="snapshot"/> is not one value per property, or <paramref name="changed"/> is shorter than
    /// <see cref="ChangeWords"/>.
    /// </exception>
    public void Compare(TEntity entity, ScalarValue[] snapshot, Span<ulong> changed) => Compare(entity, null, snapshot, changed);

    /// <summary>
    /// As <see cref="Compare(TEntity, ScalarValue[], Span{ulong})"/>, a shadow property's value read from
    /// <paramref name="shadow"/> (its default when <paramref name="shadow"/> is null).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="shadow"/> is not one value per shadow property, <paramref name="snapshot"/> is not one value per
    /// property, or <paramref name="changed"/> is shorter than <see cref="ChangeWords"/>.
    /// </exception>
    public void Compare(TEntity entity, ScalarValue[]? shadow, ScalarValue[] snapshot, Span<ulong> changed)
    {
        CheckShadow(shadow);
        if (snapshot.Length != binderArray.Length)
            throw new ArgumentException($"{typeof(TEntity).Name}: the snapshot holds one value per property.", nameof(snapshot));
        if (changed.Length < ChangeWords)
            throw new ArgumentException($"{typeof(TEntity).Name}: {ChangeWords} change words are required.", nameof(changed));
        changed.Clear();
        for (int i = 0; i < binderArray.Length; i++)
        {
            bool matches = shadowBinders[i] is { } binder
                ? binder.Matches(shadow, in snapshot[i])
                : binderArray[i].Matches(entity, in snapshot[i]);
            if (!matches)
                changed[i >> 6] |= 1UL << (i & 63);
        }
    }

    private void CheckShadow(ScalarValue[]? shadow)
    {
        if (shadow is not null && shadow.Length != ShadowCount)
            throw new ArgumentException(
                $"{typeof(TEntity).Name}: the shadow values hold one value per shadow property.",
                nameof(shadow)
            );
    }

    /// <summary>The value of the single key property, a byte array copied.</summary>
    /// <exception cref="InvalidOperationException">The key is composite.</exception>
    public ScalarValue GetKey(TEntity entity)
    {
        if (HasCompositeKey)
            throw CompositeMismatch(composite: true);
        return binderArray[keyIndexes[0]].Snapshot(entity);
    }

    /// <summary>The key's values in key order, each byte array copied.</summary>
    /// <exception cref="InvalidOperationException">The key has one property.</exception>
    public CompositeKey GetCompositeKey(TEntity entity)
    {
        if (!HasCompositeKey)
            throw CompositeMismatch(composite: false);
        ScalarValue[] values = new ScalarValue[keyIndexes.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = binderArray[keyIndexes[i]].Snapshot(entity);
        return new CompositeKey(values);
    }

    public override void Accept(IEntityTypeVisitor visitor) => visitor.Visit(this);

    public override void AcceptRelated<TOther>(IRelatedTypeVisitor<TOther> visitor) => visitor.Visit(this);

    public override bool IsInstance(object value) => value is TEntity;

    public override void WriteProperty(object entity, int index, ParameterWriter writer) =>
        binderArray[index].Write((TEntity)entity, writer);

    public override NavigationAccessor CreateNavigationAccessor(PropertyInfo property, RuntimeEntityType target)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(target);
        NavigationAccessorBuilder<TEntity> builder = new(property);
        target.AcceptRelated(builder);
        return builder.Accessor!;
    }

    /// <summary>The property indexes of the key, in key order.</summary>
    internal ReadOnlySpan<int> KeyIndexes => keyIndexes;

    internal static InvalidOperationException CompositeMismatch(bool composite) =>
        new(
            composite
                ? $"The key of {typeof(TEntity).Name} is composite: read it as a CompositeKey."
                : $"The key of {typeof(TEntity).Name} has one property: read it as a ScalarValue."
        );
}
