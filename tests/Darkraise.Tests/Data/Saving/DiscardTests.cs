using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

/// <summary><c>Entry(e).State = Unchanged</c> discards the entity's own edits, as EF Core's does.</summary>
public sealed class DiscardTests
{
    private static readonly DateTimeOffset Placed = new(2026, 12, 17, 1, 2, 3, TimeSpan.Zero);

    [Theory]
    [InlineData("reference", false)]
    [InlineData("reference", true)]
    [InlineData("key", false)]
    [InlineData("key", true)]
    [InlineData("new principal", false)]
    [InlineData("new principal", true)]
    [InlineData("null", false)]
    public async Task A_discarded_edit_is_restored(string change, bool detected)
    {
        var source = new ScriptedSource();
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var first = new Rel.Customer { Id = 1 };
        var second = new Rel.Customer { Id = 2 };
        var order = new Rel.Order
        {
            Id = 10,
            CustomerId = 1,
            Total = 5m,
            PlacedOn = Placed,
        };
        context.Attach(first);
        context.Attach(second);
        context.Attach(order);

        order.Total = 9m;
        switch (change)
        {
            case "reference":
                order.Customer = second;
                break;
            case "key":
                order.CustomerId = 2;
                break;
            case "new principal":
                order.Customer = new Rel.Customer { Id = 3 };
                break;
            default:
                order.Customer = null!;
                break;
        }
        if (detected)
            Assert.Equal(EntityState.Modified, context.Entry(order).State);
        Rel.Customer left = order.Customer;
        context.Entry(order).State = EntityState.Unchanged;

        Assert.Equal((5m, 1), (order.Total, order.CustomerId));
        Assert.Same(first, order.Customer);
        Assert.Same(order, Assert.Single(first.Orders));
        Assert.Empty(second.Orders);
        if (change == "new principal")
        {
            Assert.Empty(left.Orders);
            context.Entry(left).State = EntityState.Detached;
        }
        Assert.Equal(EntityState.Unchanged, context.Entry(order).State);
        Assert.Equal(0UL, context.StateManager.Find(order)!.ToWrite[0]);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);

        order.Total = 6m;
        source.Enqueue(ScriptStep.Rows(new StatementResult(1)));
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(["UPDATE \"Order\" SET \"Total\" = $1 WHERE \"Id\" = $2"], source.Sent[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_edit_discarded_after_a_refused_save_is_restored(bool throughCollections)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        (Rel.Customer first, Rel.Customer second, Rel.Order order, Rel.Customer refuser) = FixupTests.Seed(context, 3);

        if (throughCollections)
        {
            first.Orders.Remove(order);
            second.Orders.Add(order);
        }
        else
            order.Customer = second;
        await FixupTests.RefuseAsync(context, refuser);
        context.Entry(order).State = EntityState.Unchanged;

        FixupTests.AssertOwned(context, order, EntityState.Unchanged, first, second);
        Assert.Equal(0, await context.SaveChangesAsync());
    }

    [Fact]
    public async Task A_discarded_optional_change_is_restored()
    {
        var source = new ScriptedSource();
        await using var context = new Rel.TreeContext(Scripted.Options<Rel.TreeContext>(source));
        var root = new Rel.Folder { Id = 1 };
        var child = new Rel.Folder { Id = 2, ParentId = 1 };
        context.Attach(root);
        context.Attach(child);

        root.Children.Remove(child);
        context.StateManager.DetectChanges();
        Assert.Equal((null, EntityState.Modified), (child.ParentId, context.Entry(child).State));
        context.Entry(child).State = EntityState.Unchanged;

        Assert.Equal(1, child.ParentId);
        Assert.Same(root, child.Parent);
        Assert.Same(child, Assert.Single(root.Children));
        Assert.Equal(0, await context.SaveChangesAsync());
    }

    [Fact]
    public async Task A_discarded_severing_is_taken_back()
    {
        var source = new ScriptedSource();
        await using var context = new RestrictContext(Scripted.Options<RestrictContext>(source));
        var customer = new Rel.Customer { Id = 1 };
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(customer);
        context.Attach(order);
        order.Customer = null!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        context.Entry(order).State = EntityState.Unchanged;

        Assert.Same(customer, order.Customer);
        Assert.Same(order, Assert.Single(customer.Orders));
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Theory]
    [InlineData("move")]
    [InlineData("null")]
    [InlineData("removal")]
    [InlineData("key and collections")]
    [InlineData("key and collection")]
    public async Task A_discarded_edit_of_both_sides_is_restored(string change)
    {
        var source = new ScriptedSource();
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var first = new Rel.Customer { Id = 1 };
        var second = new Rel.Customer { Id = 2 };
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(first);
        context.Attach(second);
        context.Attach(order);

        if (change != "key and collection")
            first.Orders.Remove(order);
        if (change.StartsWith("key", StringComparison.Ordinal))
        {
            order.CustomerId = 2;
            second.Orders.Add(order);
        }
        else if (change == "move")
        {
            order.Customer = second;
            second.Orders.Add(order);
        }
        else if (change == "null")
        {
            order.Customer = null!;
        }
        context.Entry(order).State = EntityState.Unchanged;

        Assert.Same(first, order.Customer);
        Assert.Same(order, Assert.Single(first.Orders));
        Assert.Empty(second.Orders);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal((1, EntityState.Unchanged), (order.CustomerId, context.Entry(order).State));
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task A_discarded_one_to_one_edit_of_both_sides_is_restored()
    {
        var source = new ScriptedSource();
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var first = new Rel.Customer { Id = 1 };
        var second = new Rel.Customer { Id = 2 };
        var note = new Rel.Profile { CustomerId = 1 };
        var held = new Rel.Profile { CustomerId = 2 };
        context.Attach(first);
        context.Attach(second);
        context.Attach(note);
        context.Attach(held);

        first.Profile = null;
        second.Profile = note;
        note.Customer = second;
        context.Entry(note).State = EntityState.Unchanged;

        Assert.Equal((note, held), (first.Profile, second.Profile));
        Assert.Equal((first, second), (note.Customer, held.Customer));
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task An_entity_added_only_to_another_collection_keeps_that_change()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var second = new Rel.Customer { Id = 2 };
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(new Rel.Customer { Id = 1 });
        context.Attach(second);
        context.Attach(order);

        second.Orders.Add(order);
        context.Entry(order).State = EntityState.Unchanged;

        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal((2, second), (order.CustomerId, order.Customer));
    }

    [Fact]
    public async Task A_moved_child_keeps_its_change_when_its_principal_is_restored()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var first = new Rel.Customer { Id = 1, Name = "Ada" };
        var second = new Rel.Customer { Id = 2, Name = "Bo" };
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(first);
        context.Attach(second);
        context.Attach(order);

        first.Name = "changed";
        first.Orders.Remove(order);
        second.Orders.Add(order);
        context.Entry(first).State = EntityState.Unchanged;
        context.Entry(second).State = EntityState.Unchanged;

        Assert.Equal("Ada", first.Name);
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(["UPDATE \"Order\" SET \"CustomerId\" = $1 WHERE \"Id\" = $2"], source.Sent[0]);
        Assert.Equal([(ScalarKind.Int32, (object?)2), (ScalarKind.Int32, 10)], source.Parameters[0]);
        Assert.Same(second, order.Customer);
    }

    [Fact]
    public async Task Attach_keeps_the_values()
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1, Label = "a" };
        context.Stamp.Attach(stamp);

        stamp.Label = "b";
        Assert.Equal(EntityState.Modified, context.Entry(stamp).State);
        context.Stamp.Attach(stamp);

        Assert.Equal("b", stamp.Label);
        Assert.Equal(EntityState.Unchanged, context.Entry(stamp).State);
        Assert.Equal(0, await context.SaveChangesAsync());
        context.Remove(stamp);
        stamp.Label = "c";
        context.Entry(stamp).State = EntityState.Unchanged;
        Assert.Equal("c", stamp.Label);
        Assert.Equal(0, await context.SaveChangesAsync());
    }

    [Fact]
    public async Task A_restored_array_is_not_the_originals()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var blob = new Blob { Id = 1, Data = [1, 2] };
        context.Blob.Attach(blob);

        blob.Data = [3];
        context.Entry(blob).State = EntityState.Unchanged;
        Assert.Equal([1, 2], blob.Data);
        blob.Data[0] = 9;

        Assert.Equal(1, await context.SaveChangesAsync());
    }

    /// <summary>The shop with <c>Restrict</c> between a customer and its orders.</summary>
    public sealed class RestrictContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Rel.ShopContext.Configure(modelBuilder, Options);
            modelBuilder
                .Entity<Rel.Order>()
                .HasOne(order => order.Customer)
                .WithMany(customer => customer.Orders)
                .OnDelete(Darkraise.Data.Metadata.DeleteBehavior.Restrict);
        }
    }
}
