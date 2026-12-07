using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class ExplicitLoadingTests
{
    private const string Customers = "SELECT \"t0\".\"Id\", \"t0\".\"Name\" FROM \"Customer\" AS \"t0\" WHERE \"t0\".\"Id\" = $1";

    private const string OrdersOfCustomer =
        "SELECT \"t1\".\"Id\", \"t1\".\"CustomerId\", \"t1\".\"PlacedOn\", \"t1\".\"Total\" FROM \"Customer\" AS \"t0\""
        + " INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\" WHERE \"t0\".\"Id\" = $1";

    private static readonly DateTimeOffset On = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Load_reference_collection_and_skip()
    {
        var source = new ScriptedSource();
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var order = new Rel.Order
        {
            Id = 10,
            CustomerId = 1,
            PlacedOn = On,
            Total = 5m,
        };
        shop.Attach(order);

        // A reference on the dependent: the principal by the foreign key's value.
        source.Enqueue(Rows([1, "Ann"]));
        ReferenceEntry<Rel.Order, Rel.Customer> customerOfOrder = shop.Entry(order).Reference(o => o.Customer);
        Assert.False(customerOfOrder.IsLoaded);
        await customerOfOrder.LoadAsync(Token);

        Assert.Equal(Customers, Assert.Single(source.Sent[^1]));
        Assert.Equal((ScalarKind.Int32, (object?)1), Assert.Single(source.Parameters[^1]));
        Rel.Customer ann = order.Customer;
        Assert.Equal("Ann", ann.Name);
        Assert.True(customerOfOrder.IsLoaded);
        Assert.Same(ann, customerOfOrder.CurrentValue);
        Assert.Equal(EntityState.Unchanged, shop.Entry(ann).State);
        Assert.Same(order, Assert.Single(ann.Orders));

        // A reference on the principal of a one-to-one: the dependent by the entry's key.
        source.Enqueue(Rows([1, "bio"]));
        ReferenceEntry<Rel.Customer, Rel.Profile> profile = shop.Entry(ann).Reference(c => c.Profile);
        await profile.LoadAsync(Token);

        Assert.Equal(
            "SELECT \"t1\".\"CustomerId\", \"t1\".\"Bio\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Profile\" AS \"t1\""
                + " ON \"t0\".\"Id\" = \"t1\".\"CustomerId\" WHERE \"t0\".\"Id\" = $1 AND \"t1\".\"CustomerId\" IS NOT NULL",
            Assert.Single(source.Sent[^1])
        );
        Assert.Equal("bio", ann.Profile!.Bio);
        Assert.Same(ann, ann.Profile.Customer);
        Assert.True(profile.IsLoaded);

        // A collection: the dependents through the navigation from the entry's key; the attached order keeps its instance.
        source.Enqueue(Rows([10, 1, On, 5m], [11, 1, On, 7m]));
        CollectionEntry<Rel.Customer, Rel.Order> orders = shop.Entry(ann).Collection(c => c.Orders);
        Assert.False(orders.IsLoaded);
        await orders.LoadAsync(Token);

        Assert.Equal(OrdersOfCustomer, Assert.Single(source.Sent[^1]));
        Assert.Equal([10, 11], ann.Orders.Select(o => o.Id).Order());
        Assert.Contains(order, ann.Orders);
        Assert.All(ann.Orders, o => Assert.Same(ann, o.Customer));
        Assert.True(orders.IsLoaded);
        Assert.Same(ann.Orders, orders.CurrentValue);

        // Query() is the load's query, which composes and runs as any query.
        source.Enqueue(Rows([11, 1, On, 7m]));
        List<Rel.Order> large = await orders.Query().Where(o => o.Total > 6m).ToListAsync(Token);

        Assert.Equal(OrdersOfCustomer + " AND \"t1\".\"Total\" > $2", Assert.Single(source.Sent[^1]));
        Assert.Equal(11, Assert.Single(large).Id);

        // CurrentValue sets the navigation.
        var bob = new Rel.Customer { Id = 2, Name = "Bob" };
        customerOfOrder.CurrentValue = bob;
        Assert.Same(bob, order.Customer);
        var replaced = new List<Rel.Order>();
        orders.CurrentValue = replaced;
        Assert.Same(replaced, ann.Orders);

        // A skip navigation: the targets and their join rows, tracked and fixed up.
        var blogSource = new ScriptedSource();
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(blogSource));
        var post = new Rel.Post { Id = 1, Title = "a" };
        blog.Attach(post);
        blogSource.Enqueue(Rows([1, "a", 5, "x", 1, 5], [1, "a", 6, "y", 1, 6]));
        CollectionEntry<Rel.Post, Rel.Tag> tags = blog.Entry(post).Collection(p => p.Tags);
        await tags.LoadAsync(Token);

        Assert.Equal([5, 6], post.Tags.Select(t => t.Id).Order());
        Assert.All(post.Tags, tag => Assert.Same(post, Assert.Single(tag.Posts)));
        Assert.Equal(2, blog.StateManager.Entries.Count(entry => entry.EntityType.Name == "PostTag"));
        Assert.All(blog.StateManager.Entries, entry => Assert.Equal(EntityState.Unchanged, entry.State));
        Assert.True(tags.IsLoaded);

        blogSource.Enqueue(Rows([6, "y"]));
        List<Rel.Tag> named = await tags.Query().Where(t => t.Label == "y").ToListAsync(Token);
        Assert.Equal(
            "SELECT \"t2\".\"Id\", \"t2\".\"Label\" FROM \"Post\" AS \"t0\" INNER JOIN (\"PostTag\" AS \"t1\" INNER JOIN \"Tag\""
                + " AS \"t2\" ON \"t1\".\"TagsId\" = \"t2\".\"Id\") ON \"t0\".\"Id\" = \"t1\".\"PostsId\""
                + " WHERE \"t0\".\"Id\" = $1 AND \"t2\".\"Label\" = $2",
            Assert.Single(blogSource.Sent[^1])
        );
        Assert.Same(post.Tags.Single(t => t.Id == 6), Assert.Single(named));
        Assert.Equal(0, source.Remaining);
        Assert.Equal(0, blogSource.Remaining);
    }

    [Fact]
    public async Task Load_rules()
    {
        var source = new ScriptedSource();
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var ann = new Rel.Customer { Id = 1, Name = "Ann" };
        shop.Attach(ann);

        // Once loaded, a load sends nothing.
        source.Enqueue(Rows([10, 1, On, 5m]));
        await shop.Entry(ann).Collection(c => c.Orders).LoadAsync(Token);
        await shop.Entry(ann).Collection(c => c.Orders).LoadAsync(Token);
        Assert.Equal(1, source.RoundTrips);

        // IsLoaded can be set, and then the load sends nothing either.
        shop.Entry(ann).Reference(c => c.Passport).IsLoaded = true;
        await shop.Entry(ann).Reference(c => c.Passport).LoadAsync(Token);
        Assert.Equal(1, source.RoundTrips);

        // A detached entity has nothing to load into.
        var detached = new Rel.Customer { Id = 9 };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Entry(detached).Collection(c => c.Orders).LoadAsync(Token)
        );
        Assert.Throws<InvalidOperationException>(() => shop.Entry(detached).Collection(c => c.Orders).Query());
        Assert.Throws<InvalidOperationException>(() => shop.Entry(detached).Reference(c => c.Profile).IsLoaded = true);
        Assert.False(shop.Entry(detached).Reference(c => c.Profile).IsLoaded);

        // A null foreign key, or an added entity's unassigned generated key, sends nothing and marks the load done.
        var note = new Rel.Note();
        shop.Add(note);
        ReferenceEntry<Rel.Note, Rel.Customer> noteCustomer = shop.Entry(note).Reference(n => n.Customer);
        await noteCustomer.LoadAsync(Token);
        Assert.True(noteCustomer.IsLoaded);
        Assert.Null(note.Customer);
        (string nothing, IReadOnlyList<object?> values) = shop.QueryProvider.TranslateForTest(
            noteCustomer.Query().Expression,
            TerminalOperator.ToList
        );
        Assert.Equal("SELECT \"t0\".\"Id\", \"t0\".\"Name\" FROM \"Customer\" AS \"t0\" WHERE $1", nothing);
        Assert.Equal([false], values);
        var added = new Rel.Customer { Name = "New" };
        shop.Add(added);
        await shop.Entry(added).Collection(c => c.Orders).LoadAsync(Token);
        Assert.True(shop.Entry(added).Collection(c => c.Orders).IsLoaded);
        Assert.Equal(1, source.RoundTrips);

        // An added order whose foreign key names an existing customer loads it, as in EF Core.
        var placed = new Rel.Order { CustomerId = 2, PlacedOn = On };
        shop.Add(placed);
        source.Enqueue(Rows([2, "Bob"]));
        await shop.Entry(placed).Reference(o => o.Customer).LoadAsync(Token);
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(Customers, Assert.Single(source.Sent[^1]));
        Assert.Equal("Bob", placed.Customer.Name);
        Assert.Same(placed, Assert.Single(placed.Customer.Orders));
        Assert.Equal(EntityState.Added, shop.Entry(placed).State);

        // The expression names a navigation of the right kind.
        Assert.Throws<ArgumentException>(() => shop.Entry(placed).Reference(o => o.Lines.FirstOrDefault()));
        Assert.Throws<ArgumentException>(() => shop.Entry(ann).Reference(c => c.Name));
    }

    [Fact]
    public async Task Property_entry()
    {
        var source = new ScriptedSource(Rows([3, 1]), ScriptStep.Rows(new StatementResult(1)));
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        Rel.Note note = Assert.Single(await shop.Set<Rel.Note>().ToListAsync(Token));
        EntityEntry entry = shop.Entry(note);

        PropertyEntry customerId = entry.Property("CustomerId");
        Assert.Equal(1, customerId.CurrentValue);
        Assert.Equal(1, customerId.OriginalValue);
        Assert.False(customerId.IsModified);
        Assert.Equal(3, entry.Property("Id").CurrentValue);

        customerId.CurrentValue = 2;
        Assert.Equal(2, customerId.CurrentValue);
        Assert.Equal(1, customerId.OriginalValue);
        Assert.True(customerId.IsModified);
        Assert.False(entry.Property("Id").IsModified);
        Assert.Equal(EntityState.Modified, entry.State);

        Assert.Equal(1, await shop.SaveChangesAsync(Token));
        Assert.Equal("UPDATE \"Note\" SET \"CustomerId\" = $1 WHERE \"Id\" = $2", Assert.Single(source.Sent[^1]));
        Assert.Equal(2, customerId.OriginalValue);
        Assert.False(customerId.IsModified);

        customerId.CurrentValue = null;
        Assert.Null(customerId.CurrentValue);
        Assert.Throws<ArgumentException>(() => customerId.CurrentValue = "two");
        Assert.Throws<InvalidOperationException>(() => entry.Property("Missing"));
        Assert.Throws<InvalidOperationException>(() => shop.Entry(new Rel.Note()).Property("CustomerId").CurrentValue);

        // A refused key leaves the entity as it was, so the context can still save.
        Assert.Throws<InvalidOperationException>(() => entry.Property("Id").CurrentValue = 4);
        Assert.Equal(3, note.Id);
        Assert.Equal(3, entry.Property("Id").CurrentValue);
        Assert.False(entry.Property("Id").IsModified);
    }

    private static ScriptStep Rows(params object?[][] rows) => ScriptStep.Rows(new StatementResult(-1, rows));
}
