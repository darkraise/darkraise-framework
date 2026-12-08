using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Query;

/// <summary>The collection a projected sequence completes to.</summary>
[Experimental("DRDATA001")]
internal enum CollectionKind
{
    /// <summary>A <see cref="List{T}"/>; a bare sequence member receives it too.</summary>
    List,

    /// <summary>An array.</summary>
    Array,

    /// <summary>The collection a collection navigation creates for itself.</summary>
    Navigation,
}

/// <summary>Collects the elements of one projected sequence and completes them to its collection.</summary>
[Experimental("DRDATA001")]
internal abstract class CollectionBuilder
{
    /// <summary>An empty buffer.</summary>
    public abstract object Create();

    /// <summary>Appends <paramref name="element"/> to <paramref name="buffer"/>.</summary>
    public abstract void Add(object buffer, object? element);

    /// <summary>The collection <paramref name="buffer"/> holds: the list, the array, or the navigation's own collection.</summary>
    public abstract object Complete(object buffer);
}

/// <summary>
/// Makes the builders of projected sequences with every type argument named statically: an entity's inside its type's
/// generic visit, a scalar's by a closed switch over <see cref="ScalarKind"/>, so NativeAOT compiles each one.
/// </summary>
[Experimental("DRDATA001")]
internal static class CollectionBuilders
{
    /// <summary>The builder of a collection of <paramref name="element"/>'s entities.</summary>
    /// <param name="element">The element's entity type.</param>
    /// <param name="kind">The collection to build.</param>
    /// <param name="navigation">The collection navigation whose collection is built; required for <see cref="CollectionKind.Navigation"/>.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="kind"/> is <see cref="CollectionKind.Navigation"/> and <paramref name="navigation"/> is null or not a
    /// collection navigation.
    /// </exception>
    public static CollectionBuilder ForEntity(RuntimeEntityType element, CollectionKind kind, RuntimeNavigation? navigation)
    {
        ArgumentNullException.ThrowIfNull(element);
        CollectionAccessor? accessor = null;
        if (kind == CollectionKind.Navigation)
            accessor =
                navigation?.Accessor as CollectionAccessor
                ?? throw new ArgumentException(
                    "A navigation's collection is built for a collection navigation.",
                    nameof(navigation)
                );
        EntityBuilders builders = new(kind, accessor);
        element.Accept(builders);
        return builders.Created!;
    }

    /// <summary>The builder of a collection of <paramref name="elementType"/>, the CLR type of <paramref name="scalar"/>.</summary>
    /// <param name="scalar">The element's scalar kind.</param>
    /// <param name="elementType">The element's CLR type: the kind's type, or its <see cref="Nullable{T}"/> form for a value type.</param>
    /// <param name="kind">The collection to build: a list or an array.</param>
    /// <exception cref="NotSupportedException"><paramref name="elementType"/> is an enum.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="elementType"/> is not <paramref name="scalar"/>'s CLR type, or <paramref name="kind"/> is
    /// <see cref="CollectionKind.Navigation"/>.
    /// </exception>
    public static CollectionBuilder ForScalar(ScalarKind scalar, Type elementType, CollectionKind kind)
    {
        ArgumentNullException.ThrowIfNull(elementType);
        if ((Nullable.GetUnderlyingType(elementType) ?? elementType).IsEnum)
            throw new NotSupportedException(
                $"A collection of the enum {elementType.Name} cannot be built: a projected collection holds entities or scalars."
            );
        if (kind == CollectionKind.Navigation)
            throw new ArgumentException("A collection of scalars is a list or an array.", nameof(kind));
        CollectionBuilder? builder = scalar switch
        {
            ScalarKind.Boolean => Value<bool>(elementType, kind),
            ScalarKind.Int16 => Value<short>(elementType, kind),
            ScalarKind.Int32 => Value<int>(elementType, kind),
            ScalarKind.Int64 => Value<long>(elementType, kind),
            ScalarKind.Single => Value<float>(elementType, kind),
            ScalarKind.Double => Value<double>(elementType, kind),
            ScalarKind.Decimal => Value<decimal>(elementType, kind),
            ScalarKind.String => Reference<string>(elementType, kind),
            ScalarKind.Bytes => Reference<byte[]>(elementType, kind),
            ScalarKind.Guid => Value<Guid>(elementType, kind),
            ScalarKind.DateOnly => Value<DateOnly>(elementType, kind),
            ScalarKind.TimeOnly => Value<TimeOnly>(elementType, kind),
            ScalarKind.DateTime => Value<DateTime>(elementType, kind),
            ScalarKind.DateTimeOffset => Value<DateTimeOffset>(elementType, kind),
            ScalarKind.TimeSpan => Value<TimeSpan>(elementType, kind),
            _ => throw new ArgumentOutOfRangeException(nameof(scalar), scalar, "Not a scalar kind."),
        };
        return builder
            ?? throw new ArgumentException(
                $"{elementType.Name} is not the CLR type of the scalar kind {scalar}.",
                nameof(elementType)
            );
    }

    private static CollectionBuilder? Value<T>(Type elementType, CollectionKind kind)
        where T : struct =>
        elementType == typeof(T) ? Of<T>(kind)
        : elementType == typeof(T?) ? Of<T?>(kind)
        : null;

    private static CollectionBuilder? Reference<T>(Type elementType, CollectionKind kind)
        where T : class => elementType == typeof(T) ? Of<T>(kind) : null;

    private static CollectionBuilder Of<T>(CollectionKind kind) =>
        kind == CollectionKind.Array ? new ArrayBuilder<T>() : new ListBuilder<T>();

    private sealed class EntityBuilders(CollectionKind kind, CollectionAccessor? accessor) : IEntityTypeVisitor
    {
        public CollectionBuilder? Created { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class =>
            Created = kind switch
            {
                CollectionKind.Navigation => new NavigationBuilder<TEntity>(accessor!),
                CollectionKind.Array => new ArrayBuilder<TEntity>(),
                _ => new ListBuilder<TEntity>(),
            };
    }

    private sealed class ListBuilder<T> : CollectionBuilder
    {
        public override object Create() => new List<T>();

        public override void Add(object buffer, object? element) => ((List<T>)buffer).Add((T)element!);

        public override object Complete(object buffer) => buffer;
    }

    private sealed class ArrayBuilder<T> : CollectionBuilder
    {
        public override object Create() => new List<T>();

        public override void Add(object buffer, object? element) => ((List<T>)buffer).Add((T)element!);

        public override object Complete(object buffer) => ((List<T>)buffer).ToArray();
    }

    private sealed class NavigationBuilder<T>(CollectionAccessor accessor) : CollectionBuilder
        where T : class
    {
        public override object Create() => accessor.CreateCollection();

        public override void Add(object buffer, object? element) => ((ICollection<T>)buffer).Add((T)element!);

        public override object Complete(object buffer) => buffer;
    }
}
