using System.Reflection;
using Darkraise.Data.Metadata;
using Darkraise.Data.Testing.Model.Relationships;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class NavigationAccessorTests
{
    public sealed class HoldsICollectionOf
    {
        public ICollection<Order>? Orders { get; set; }
    }

    public sealed class HoldsISet
    {
        public ISet<Order>? Orders { get; set; }
    }

    public sealed class HoldsHashSet
    {
        public HashSet<Order>? Orders { get; set; }
    }

    public sealed class HoldsIEnumerable
    {
        public IEnumerable<Order>? Orders { get; set; }
    }

    public sealed class HoldsIReadOnly
    {
        public IReadOnlyCollection<Order>? Orders { get; set; }
    }

    public sealed class HoldsIList
    {
        public IList<Order>? Orders { get; set; }
    }

    public sealed class HoldsList
    {
        public List<Order>? Orders { get; set; }
    }

    public sealed class GetOnlyInitialised
    {
        public List<Order> Orders { get; } = [];
    }

    public sealed class GetOnlyNull
    {
        public ICollection<Order>? Orders { get; }
    }

    private static RuntimeEntityType<T> Type<T>()
        where T : class => new(typeof(T).Name, null, [], null, [], []);

    private static NavigationAccessor Accessor<TEntity, TRelated>(string name)
        where TEntity : class
        where TRelated : class
    {
        PropertyInfo property = typeof(TEntity).GetProperty(name)!;
        return Type<TEntity>().CreateNavigationAccessor(property, Type<TRelated>());
    }

    private static CollectionAccessor Orders<TEntity>()
        where TEntity : class => Assert.IsAssignableFrom<CollectionAccessor>(Accessor<TEntity, Order>("Orders"));

    [Fact]
    public void Reference_accessor_reads_and_writes()
    {
        NavigationAccessor accessor = Accessor<Order, Customer>(nameof(Order.Customer));
        Order order = new();
        Customer customer = new();

        accessor.Set(order, customer);

        Assert.Same(customer, accessor.Get(order));
        Assert.Same(customer, order.Customer);
        Assert.IsNotAssignableFrom<CollectionAccessor>(accessor);
    }

    [Theory]
    [InlineData("ICollection", true)]
    [InlineData("ISet", true)]
    [InlineData("HashSet", true)]
    [InlineData("IEnumerable", true)]
    [InlineData("IReadOnlyCollection", true)]
    [InlineData("IList", false)]
    [InlineData("List", false)]
    public void Missing_collection_is_created_by_declared_type(string declared, bool referenceSet)
    {
        (object entity, CollectionAccessor accessor) = declared switch
        {
            "ICollection" => ((object)new HoldsICollectionOf(), Orders<HoldsICollectionOf>()),
            "ISet" => (new HoldsISet(), Orders<HoldsISet>()),
            "HashSet" => (new HoldsHashSet(), Orders<HoldsHashSet>()),
            "IEnumerable" => (new HoldsIEnumerable(), Orders<HoldsIEnumerable>()),
            "IReadOnlyCollection" => (new HoldsIReadOnly(), Orders<HoldsIReadOnly>()),
            "IList" => (new HoldsIList(), Orders<HoldsIList>()),
            _ => (new HoldsList(), Orders<HoldsList>()),
        };
        Order member = new();
        Assert.Null(accessor.Get(entity));
        Assert.Empty(accessor.Members(entity));

        Assert.True(accessor.Add(entity, member));
        Assert.False(accessor.Add(entity, member));

        object created = accessor.Get(entity)!;
        if (referenceSet)
        {
            HashSet<Order> set = Assert.IsType<HashSet<Order>>(created);
            Assert.Same(ReferenceEqualityComparer.Instance, set.Comparer);
        }
        else
        {
            Assert.IsType<List<Order>>(created);
        }
        Assert.Same(member, Assert.Single(accessor.Members(entity)));
        Assert.True(accessor.Contains(entity, member));
        Assert.True(accessor.Remove(entity, member));
        Assert.False(accessor.Contains(entity, member));
        Assert.Empty(accessor.Members(entity));
    }

    [Fact]
    public void Initialised_getter_only_collection_is_used_in_place()
    {
        CollectionAccessor accessor = Orders<GetOnlyInitialised>();
        GetOnlyInitialised entity = new();
        List<Order> original = entity.Orders;
        Order member = new();

        Assert.True(accessor.Add(entity, member));

        Assert.Same(original, entity.Orders);
        Assert.Same(member, Assert.Single(original));
    }

    [Fact]
    public void Read_only_collection_throws_at_first_add()
    {
        CollectionAccessor accessor = Orders<Customer>();
        Customer customer = new() { Orders = Array.Empty<Order>() };

        InvalidOperationException readOnly = Assert.Throws<InvalidOperationException>(() => accessor.Add(customer, new Order()));
        Assert.Equal(
            "The collection navigation Customer.Orders is read-only; give it a settable ICollection<T>.",
            readOnly.Message
        );

        InvalidOperationException missing = Assert.Throws<InvalidOperationException>(() =>
            Orders<GetOnlyNull>().Add(new GetOnlyNull(), new Order())
        );
        Assert.Equal(
            "The collection navigation GetOnlyNull.Orders is null and has no setter; initialise it in the class.",
            missing.Message
        );
    }
}
