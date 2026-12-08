using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Data.Metadata;

/// <summary>Reads and writes one navigation property of an entity, through delegates typed over both entity types.</summary>
[Experimental("DRDATA001")]
internal abstract class NavigationAccessor
{
    private protected NavigationAccessor(string declaringType, string name)
    {
        DeclaringType = declaringType;
        Name = name;
    }

    /// <summary>The CLR name of the type that declares the navigation.</summary>
    public string DeclaringType { get; }

    /// <summary>The navigation's property name.</summary>
    public string Name { get; }

    /// <summary>The navigation's value: the related entity, or the collection object.</summary>
    public abstract object? Get(object entity);

    /// <summary>Assigns the navigation.</summary>
    /// <exception cref="InvalidOperationException">The property has no setter.</exception>
    public abstract void Set(object entity, object? value);

    private protected InvalidOperationException NoSetter() => new($"The navigation {DeclaringType}.{Name} has no setter.");
}

/// <summary>A collection navigation: its members, and adding and removing them by reference.</summary>
[Experimental("DRDATA001")]
internal abstract class CollectionAccessor : NavigationAccessor
{
    private protected CollectionAccessor(string declaringType, string name)
        : base(declaringType, name) { }

    /// <summary>The collection's members; empty when the collection is null.</summary>
    public abstract IEnumerable<object> Members(object entity);

    /// <summary>
    /// Adds <paramref name="member"/> unless the collection already holds it, creating a null collection through the
    /// setter; returns whether it was added.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The collection is read-only or not an <see cref="ICollection{T}"/>, or it is null and has no setter.
    /// </exception>
    public abstract bool Add(object entity, object member);

    /// <summary>Removes <paramref name="member"/> by reference; returns whether the collection held it.</summary>
    /// <exception cref="InvalidOperationException">The collection is read-only or not an <see cref="ICollection{T}"/>.</exception>
    public abstract bool Remove(object entity, object member);

    /// <summary>Whether the collection holds <paramref name="member"/>, compared by reference.</summary>
    public abstract bool Contains(object entity, object member);

    /// <summary>A new empty collection, the one <see cref="Add"/> creates for a null collection: an <see cref="ICollection{T}"/>.</summary>
    public abstract object CreateCollection();
}

/// <summary>A reference navigation of <typeparamref name="TEntity"/> to <typeparamref name="TRelated"/>.</summary>
[Experimental("DRDATA001")]
internal sealed class ReferenceAccessor<TEntity, TRelated>(
    string name,
    Func<TEntity, TRelated?> getter,
    Action<TEntity, TRelated?>? setter
) : NavigationAccessor(typeof(TEntity).Name, name)
    where TEntity : class
    where TRelated : class
{
    public override object? Get(object entity) => getter((TEntity)entity);

    public override void Set(object entity, object? value)
    {
        if (setter is null)
            throw NoSetter();
        setter((TEntity)entity, (TRelated?)value);
    }
}

/// <summary>
/// A collection navigation of <typeparamref name="TEntity"/> declared as <typeparamref name="TCollection"/> of
/// <typeparamref name="TRelated"/>.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class CollectionAccessor<TEntity, TRelated, TCollection>(
    string name,
    Func<TEntity, TCollection?> getter,
    Action<TEntity, TCollection?>? setter,
    Func<TCollection> create
) : CollectionAccessor(typeof(TEntity).Name, name)
    where TEntity : class
    where TRelated : class
    where TCollection : class, IEnumerable<TRelated>
{
    public override object? Get(object entity) => getter((TEntity)entity);

    public override void Set(object entity, object? value)
    {
        if (setter is null)
            throw NoSetter();
        setter((TEntity)entity, (TCollection?)value);
    }

    public override IEnumerable<object> Members(object entity) => getter((TEntity)entity) ?? (IEnumerable<TRelated>)[];

    public override bool Add(object entity, object member)
    {
        TEntity typed = (TEntity)entity;
        TCollection? current = getter(typed);
        if (current is null)
        {
            if (setter is null)
                throw new InvalidOperationException(
                    $"The collection navigation {DeclaringType}.{Name} is null and has no setter; initialise it in the class."
                );
            current = create();
            setter(typed, current);
        }
        ICollection<TRelated> collection = Writable(current);
        TRelated item = (TRelated)member;
        if (Holds(collection, item))
            return false;
        collection.Add(item);
        return true;
    }

    public override bool Remove(object entity, object member)
    {
        if (getter((TEntity)entity) is not { } current)
            return false;
        ICollection<TRelated> collection = Writable(current);
        TRelated item = (TRelated)member;
        if (ByReference(collection, out HashSet<TRelated>? set))
            return set.Remove(item);
        if (collection is IList<TRelated> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item))
                {
                    list.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }
        return Holds(collection, item) && collection.Remove(item);
    }

    public override bool Contains(object entity, object member) =>
        getter((TEntity)entity) is { } current && Holds(current, (TRelated)member);

    public override object CreateCollection() => create();

    private ICollection<TRelated> Writable(TCollection current) =>
        current is ICollection<TRelated> { IsReadOnly: false } collection
            ? collection
            : throw new InvalidOperationException(
                $"The collection navigation {DeclaringType}.{Name} is read-only; give it a settable ICollection<T>."
            );

    private static bool Holds(IEnumerable<TRelated> collection, TRelated item)
    {
        if (collection is ICollection<TRelated> typed && ByReference(typed, out HashSet<TRelated>? set))
            return set.Contains(item);
        foreach (TRelated member in collection)
        {
            if (ReferenceEquals(member, item))
                return true;
        }
        return false;
    }

    // Only a set comparing by reference may answer by its comparer: any other compares by Equals, which an entity may override.
    private static bool ByReference(ICollection<TRelated> collection, [NotNullWhen(true)] out HashSet<TRelated>? set)
    {
        set = collection as HashSet<TRelated>;
        return set is not null && ReferenceEquals(set.Comparer, ReferenceEqualityComparer.Instance);
    }
}

/// <summary>
/// Builds the accessor of one navigation property of <typeparamref name="TEntity"/>: the target's entity type calls it back
/// with its own type argument, so both are known without constructing a generic type.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class NavigationAccessorBuilder<TEntity>(PropertyInfo property) : IRelatedTypeVisitor<TEntity>
    where TEntity : class
{
    /// <summary>The accessor <see cref="Visit"/> built.</summary>
    public NavigationAccessor? Accessor { get; private set; }

    /// <exception cref="ArgumentException">
    /// The property is neither of type <typeparamref name="TRelated"/> nor one of the seven supported collections of it.
    /// </exception>
    public void Visit<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TRelated
    >(RuntimeEntityType<TRelated> related)
        where TRelated : class
    {
        Type type = property.PropertyType;
        if (type == typeof(TRelated))
        {
            Accessor = new ReferenceAccessor<TEntity, TRelated>(property.Name, Getter<TRelated?>(), Setter<TRelated?>());
            return;
        }
        Accessor =
            type.IsGenericType && type.GenericTypeArguments[0] == typeof(TRelated)
                ? CollectionOf<TRelated>(type.GetGenericTypeDefinition())
                : null;
        if (Accessor is null)
            throw new ArgumentException(
                $"{typeof(TEntity).Name}.{property.Name} is neither a {typeof(TRelated).Name} nor a supported collection of it.",
                nameof(related)
            );
    }

    private CollectionAccessor? CollectionOf<TRelated>(Type definition)
        where TRelated : class
    {
        if (definition == typeof(ICollection<>))
            return Collection<TRelated, ICollection<TRelated>>(Set<TRelated>);
        if (definition == typeof(ISet<>))
            return Collection<TRelated, ISet<TRelated>>(Set<TRelated>);
        if (definition == typeof(HashSet<>))
            return Collection<TRelated, HashSet<TRelated>>(Set<TRelated>);
        if (definition == typeof(IEnumerable<>))
            return Collection<TRelated, IEnumerable<TRelated>>(Set<TRelated>);
        if (definition == typeof(IReadOnlyCollection<>))
            return Collection<TRelated, IReadOnlyCollection<TRelated>>(Set<TRelated>);
        if (definition == typeof(IList<>))
            return Collection<TRelated, IList<TRelated>>(static () => new List<TRelated>());
        if (definition == typeof(List<>))
            return Collection<TRelated, List<TRelated>>(static () => new List<TRelated>());
        return null;
    }

    private static HashSet<TRelated> Set<TRelated>()
        where TRelated : class => new(ReferenceEqualityComparer.Instance);

    private CollectionAccessor<TEntity, TRelated, TCollection> Collection<TRelated, TCollection>(Func<TCollection> create)
        where TRelated : class
        where TCollection : class, IEnumerable<TRelated> =>
        new(property.Name, Getter<TCollection?>(), Setter<TCollection?>(), create);

    private Func<TEntity, T> Getter<T>() =>
        property.GetMethod?.CreateDelegate<Func<TEntity, T>>()
        ?? throw new ArgumentException($"{typeof(TEntity).Name}.{property.Name} has no getter.", nameof(property));

    private Action<TEntity, T>? Setter<T>() => property.SetMethod?.CreateDelegate<Action<TEntity, T>>();
}
