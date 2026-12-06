using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class NavigationDiscoveryTests
{
    public sealed class ShopContext;

    public sealed class Buyer
    {
        public int Id { get; set; }

        public ICollection<Purchase> Purchases { get; set; } = [];
    }

    public sealed class Purchase
    {
        public int Id { get; set; }

        public int BuyerId { get; set; }

        public Buyer Buyer { get; set; } = null!;
    }

    public sealed class Pet
    {
        public int Id { get; set; }

        public Buyer? Owner { get; set; }

        public Buyer? Keeper => Owner;
    }

    public sealed class Locked
    {
        public int Id { get; set; }

        public Buyer Owner { get; } = new();
    }

    public static class A
    {
        public sealed class Item
        {
            public int Id { get; set; }
        }
    }

    public static class B
    {
        public sealed class Item
        {
            public int Id { get; set; }
        }
    }

    [Fact]
    public void Entity_and_collection_properties_are_navigations()
    {
        ModelBuilder model = new();
        model.Entity<Buyer>();
        model.Entity<Purchase>();

        RuntimeModel built = Build(model);

        RuntimeEntityType buyer = built.FindEntityType(typeof(Buyer))!;
        RuntimeEntityType purchase = built.FindEntityType(typeof(Purchase))!;
        RuntimeNavigation purchases = Assert.Single(buyer.Navigations);
        Assert.Equal("Purchases", purchases.Name);
        Assert.True(purchases.IsCollection);
        Assert.Same(buyer, purchases.DeclaringType);
        Assert.Same(purchase, purchases.TargetType);
        Assert.IsType<CollectionAccessor<Buyer, Purchase, ICollection<Purchase>>>(purchases.Accessor);
        Assert.Same(purchases, buyer.FindNavigation("Purchases"));

        RuntimeNavigation toBuyer = Assert.Single(purchase.Navigations);
        Assert.Equal("Buyer", toBuyer.Name);
        Assert.False(toBuyer.IsCollection);
        Assert.Same(buyer, toBuyer.TargetType);
        Assert.IsType<ReferenceAccessor<Purchase, Buyer>>(toBuyer.Accessor);
        Assert.Null(purchase.FindNavigation("Purchases"));

        Assert.Equal(["Id"], buyer.Properties.Select(property => property.Name));
        Assert.Equal(["Id", "BuyerId"], purchase.Properties.Select(property => property.Name));
        Assert.Empty(buyer.ForeignKeys);
        Assert.Empty(buyer.ReferencingForeignKeys);
        Assert.Empty(buyer.SkipNavigations);
    }

    [Fact]
    public void Navigation_to_a_type_outside_the_model_fails()
    {
        ModelBuilder model = new();
        model.Entity<Purchase>();

        string[] lines = Fail(model);

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("- ShopContext: Purchase.Buyer: ", lines[1], StringComparison.Ordinal);
        Assert.EndsWith(
            " Fix: map a supported type, or mark the property [NotMapped]; if it is a navigation, add a DbSet<T> property or call modelBuilder.Entity<T>().",
            lines[1],
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Computed_getter_is_not_a_navigation()
    {
        ModelBuilder model = new();
        model.Entity<Buyer>();
        model.Entity<Purchase>();
        model.Entity<Pet>();

        RuntimeEntityType pet = Build(model).FindEntityType(typeof(Pet))!;

        Assert.Equal(["Owner"], pet.Navigations.Select(navigation => navigation.Name));
        Assert.Equal(["Id"], pet.Properties.Select(property => property.Name));

        ModelBuilder locked = new();
        locked.Entity<Buyer>();
        locked.Entity<Purchase>();
        locked.Entity<Locked>();
        string line = Assert.Single(Fail(locked)[1..]);
        Assert.Equal(
            "- ShopContext: Locked.Owner: the property is get-only, so a row read cannot set it. Fix: add a setter (private set; is enough), or mark the property [NotMapped].",
            line
        );
    }

    [Fact]
    public void Names_order_the_model()
    {
        ModelBuilder model = new();
        model.Entity<B.Item>().ToTable("b_item");
        model.Entity<A.Item>().ToTable("a_item");

        RuntimeModel built = Build(model);

        Assert.Equal([typeof(A.Item), typeof(B.Item)], built.EntityTypes.Select(entity => entity.ClrType));
        RuntimeEntityType first = built.EntityTypes[0];
        Assert.Equal(typeof(A.Item).FullName, first.Name);
        Assert.Equal("Item", first.DisplayName);
        Assert.Same(first, built.FindEntityType(typeof(A.Item).FullName!));
        Assert.Null(built.FindEntityType("Item"));
        Assert.Equal(
            $"Entity {typeof(A.Item).FullName} table a_item\n"
                + "  Property Id column Id integer not null kind Int32 generated OnAdd\n"
                + "  Key PK_a_item (Id)\n"
                + $"Entity {typeof(B.Item).FullName} table b_item\n"
                + "  Property Id column Id integer not null kind Int32 generated OnAdd\n"
                + "  Key PK_b_item (Id)\n",
            built.ToDebugString()
        );
    }

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());

    private static string[] Fail(ModelBuilder model) =>
        Assert.Throws<InvalidOperationException>(() => Build(model)).Message.Split('\n');
}
