using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Model;

/// <summary>Server-less checks of the projected collections' builders, run in both hosts as rows of server <c>local</c>.</summary>
public static class CollectionChecks
{
    /// <summary>
    /// An entity list and array, and a list, a nullable list and an array of every scalar kind, built through the collection
    /// builders: under NativeAOT each instantiation must have been compiled ahead of time.
    /// </summary>
    public static Task Collections_build_without_runtime_generics(DatabaseServer server, CancellationToken cancellation)
    {
        RuntimeEntityType<Order> orders = new(nameof(Order), null, [], null, [], []);
        Order first = new() { Id = 1 };
        Order second = new() { Id = 2 };
        Check.True(
            Build(CollectionBuilders.ForEntity(orders, CollectionKind.List, null), [first, second])
                is List<Order> { Count: 2 } list
                && ReferenceEquals(list[0], first)
                && ReferenceEquals(list[1], second),
            "an entity list"
        );
        Check.True(
            Build(CollectionBuilders.ForEntity(orders, CollectionKind.Array, null), [first, second])
                is Order[] { Length: 2 } array
                && ReferenceEquals(array[0], first)
                && ReferenceEquals(array[1], second),
            "an entity array"
        );

        Value(ScalarKind.Boolean, true, false);
        Value(ScalarKind.Int16, (short)-3, (short)7);
        Value(ScalarKind.Int32, -5, 9);
        Value(ScalarKind.Int64, long.MinValue, long.MaxValue);
        Value(ScalarKind.Single, 1.5f, -2.25f);
        Value(ScalarKind.Double, 3.5, -0.125);
        Value(ScalarKind.Decimal, 12.34m, -0.01m);
        Reference(ScalarKind.String, "a", "b");
        Reference(ScalarKind.Bytes, new byte[] { 1 }, new byte[] { 2, 3 });
        Value(ScalarKind.Guid, new Guid("6f1c3c0e-2b1a-4d8e-9b0a-1f2e3d4c5b6a"), Guid.Empty);
        Value(ScalarKind.DateOnly, new DateOnly(2026, 12, 7), DateOnly.MinValue);
        Value(ScalarKind.TimeOnly, new TimeOnly(13, 45), TimeOnly.MaxValue);
        Value(ScalarKind.DateTime, new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc), DateTime.MinValue);
        Value(ScalarKind.DateTimeOffset, new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), DateTimeOffset.MinValue);
        Value(ScalarKind.TimeSpan, TimeSpan.FromMinutes(90), TimeSpan.Zero);
        return Task.CompletedTask;
    }

    private static void Value<T>(ScalarKind kind, T first, T second)
        where T : struct
    {
        Reference(kind, first, second);
        Check.True(
            Build(CollectionBuilders.ForScalar(kind, typeof(T?), CollectionKind.List), [first, null])
                is List<T?> { Count: 2 } list
                && EqualityComparer<T?>.Default.Equals(list[0], first)
                && list[1] is null,
            $"a list of {typeof(T).Name}?"
        );
    }

    private static void Reference<T>(ScalarKind kind, T first, T second)
    {
        Check.True(
            Build(CollectionBuilders.ForScalar(kind, typeof(T), CollectionKind.List), [first, second])
                is List<T> { Count: 2 } list
                && EqualityComparer<T>.Default.Equals(list[0], first)
                && EqualityComparer<T>.Default.Equals(list[1], second),
            $"a list of {typeof(T).Name}"
        );
        Check.True(
            Build(CollectionBuilders.ForScalar(kind, typeof(T), CollectionKind.Array), [second, first]) is T[] { Length: 2 } array
                && EqualityComparer<T>.Default.Equals(array[0], second)
                && EqualityComparer<T>.Default.Equals(array[1], first),
            $"an array of {typeof(T).Name}"
        );
    }

    private static object Build(CollectionBuilder builder, object?[] elements)
    {
        object buffer = builder.Create();
        foreach (object? element in elements)
            builder.Add(buffer, element);
        return builder.Complete(buffer);
    }
}
