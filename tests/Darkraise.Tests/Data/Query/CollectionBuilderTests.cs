using System.Collections;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class CollectionBuilderTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private enum Shade
    {
        Light,
        Dark,
    }

    public static TheoryData<ScalarKind, Type, object?, object?> Scalars() =>
        new()
        {
            { ScalarKind.Boolean, typeof(bool), true, false },
            { ScalarKind.Int16, typeof(short), (short)-3, (short)7 },
            { ScalarKind.Int32, typeof(int), -5, 9 },
            { ScalarKind.Int64, typeof(long), long.MinValue, long.MaxValue },
            { ScalarKind.Single, typeof(float), 1.5f, -2.25f },
            { ScalarKind.Double, typeof(double), 3.5, -0.125 },
            { ScalarKind.Decimal, typeof(decimal), 12.34m, -0.01m },
            { ScalarKind.String, typeof(string), "a", "b" },
            { ScalarKind.Bytes, typeof(byte[]), new byte[] { 1 }, new byte[] { 2, 3 } },
            { ScalarKind.Guid, typeof(Guid), new Guid("6f1c3c0e-2b1a-4d8e-9b0a-1f2e3d4c5b6a"), Guid.Empty },
            { ScalarKind.DateOnly, typeof(DateOnly), new DateOnly(2026, 12, 7), DateOnly.MinValue },
            { ScalarKind.TimeOnly, typeof(TimeOnly), new TimeOnly(13, 45), TimeOnly.MaxValue },
            { ScalarKind.DateTime, typeof(DateTime), new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc), DateTime.MinValue },
            {
                ScalarKind.DateTimeOffset,
                typeof(DateTimeOffset),
                new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero),
                DateTimeOffset.MinValue
            },
            { ScalarKind.TimeSpan, typeof(TimeSpan), TimeSpan.FromMinutes(90), TimeSpan.Zero },
        };

    [Fact]
    public void Every_scalar_kind_has_a_row()
    {
        Assert.Equal(Enum.GetValues<ScalarKind>().Order(), Scalars().Select(row => row.Data.Item1).Order());
    }

    [Theory]
    [MemberData(nameof(Scalars))]
    public void Scalar_lists_of_every_kind(ScalarKind kind, Type type, object? first, object? second)
    {
        object list = Build(CollectionBuilders.ForScalar(kind, type, CollectionKind.List), first, second);
        Assert.Equal(typeof(List<>).MakeGenericType(type), list.GetType());
        Assert.Equal([first, second], ((IEnumerable)list).Cast<object?>());

        object array = Build(CollectionBuilders.ForScalar(kind, type, CollectionKind.Array), second, first);
        Assert.Equal(type.MakeArrayType(), array.GetType());
        Assert.Equal([second, first], ((IEnumerable)array).Cast<object?>());

        Type nullable = type.IsValueType ? typeof(Nullable<>).MakeGenericType(type) : type;
        object withNull = Build(CollectionBuilders.ForScalar(kind, nullable, CollectionKind.List), first, null);
        Assert.Equal(typeof(List<>).MakeGenericType(nullable), withNull.GetType());
        Assert.Equal([first, null], ((IEnumerable)withNull).Cast<object?>());

        object nullableArray = Build(CollectionBuilders.ForScalar(kind, nullable, CollectionKind.Array), null, second);
        Assert.Equal(nullable.MakeArrayType(), nullableArray.GetType());
        Assert.Equal([null, second], ((IEnumerable)nullableArray).Cast<object?>());
    }

    [Fact]
    public void Scalar_builders_refuse_enums_navigations_and_a_wrong_type()
    {
        Assert.Throws<NotSupportedException>(() =>
            CollectionBuilders.ForScalar(ScalarKind.Int32, typeof(Shade), CollectionKind.List)
        );
        Assert.Throws<NotSupportedException>(() =>
            CollectionBuilders.ForScalar(ScalarKind.Int32, typeof(Shade?), CollectionKind.Array)
        );
        Assert.Throws<NotSupportedException>(() =>
            CollectionBuilders.ForScalar(ScalarKind.String, typeof(Shade), CollectionKind.List)
        );
        Assert.Throws<ArgumentException>(() => CollectionBuilders.ForScalar(ScalarKind.Int32, typeof(long), CollectionKind.List));
        Assert.Throws<ArgumentException>(() =>
            CollectionBuilders.ForScalar(ScalarKind.Int32, typeof(int), CollectionKind.Navigation)
        );
    }

    [Fact]
    public void Entity_collections()
    {
        using Rel.ShopContext shop = new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);
        RuntimeModel model = shop.GetModel();
        RuntimeEntityType order = model.FindEntityType(typeof(Rel.Order))!;
        RuntimeNavigation orders = model.FindEntityType(typeof(Rel.Customer))!.FindNavigation(nameof(Rel.Customer.Orders))!;
        Rel.Order first = new() { Id = 1 };
        Rel.Order second = new() { Id = 2 };

        List<Rel.Order> list = Assert.IsType<List<Rel.Order>>(
            Build(CollectionBuilders.ForEntity(order, CollectionKind.List, null), first, second)
        );
        Assert.Equal([first, second], list);
        Rel.Order[] array = Assert.IsType<Rel.Order[]>(
            Build(CollectionBuilders.ForEntity(order, CollectionKind.Array, null), first, second)
        );
        Assert.Equal([first, second], array);

        object created = ((CollectionAccessor)orders.Accessor).CreateCollection();
        object navigation = Build(CollectionBuilders.ForEntity(order, CollectionKind.Navigation, orders), first, second);
        Assert.IsAssignableFrom<ICollection<Rel.Order>>(navigation);
        Assert.Equal(created.GetType(), navigation.GetType());
        Assert.Equal(new HashSet<Rel.Order>([first, second]), ((ICollection<Rel.Order>)navigation).ToHashSet());

        Assert.Empty(Assert.IsType<List<Rel.Order>>(Build(CollectionBuilders.ForEntity(order, CollectionKind.List, null))));
        Assert.Empty(Assert.IsType<Rel.Order[]>(Build(CollectionBuilders.ForEntity(order, CollectionKind.Array, null))));
        object empty = Build(CollectionBuilders.ForEntity(order, CollectionKind.Navigation, orders));
        Assert.Equal(created.GetType(), empty.GetType());
        Assert.Empty((ICollection<Rel.Order>)empty);

        Assert.Throws<ArgumentException>(() => CollectionBuilders.ForEntity(order, CollectionKind.Navigation, null));
        RuntimeNavigation reference = model.FindEntityType(typeof(Rel.Order))!.FindNavigation(nameof(Rel.Order.Customer))!;
        Assert.Throws<ArgumentException>(() => CollectionBuilders.ForEntity(order, CollectionKind.Navigation, reference));
    }

    private static object Build(CollectionBuilder builder, params object?[] elements)
    {
        object buffer = builder.Create();
        foreach (object? element in elements)
            builder.Add(buffer, element);
        return builder.Complete(buffer);
    }
}
