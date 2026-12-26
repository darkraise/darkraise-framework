using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class IncludeShapingTests
{
    private static readonly DateTimeOffset On = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    // Customer (Id, Name), Order (Id, CustomerId, PlacedOn, Total), Line (OrderId, LineNo, Item), Profile (CustomerId, Bio).
    private static readonly object?[][] GraphRows =
    [
        [1, "Ann", 10, 1, On, 5m, 10, 1, "pen", 1, "bio"],
        [1, "Ann", 10, 1, On, 5m, 10, 2, "ink", 1, "bio"],
        [1, "Ann", 11, 1, On, 7m, null, null, null, 1, "bio"],
        [2, "Bob", null, null, null, null, null, null, null, null, null],
        [3, "Cy", 12, 3, On, 1m, 12, 1, "cap", null, null],
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tracking_graph()
    {
        var source = new ScriptedSource();
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, GraphRows)));

        List<Rel.Customer> customers = await Graph(shop).ToListAsync(Token);

        Assert.Equal([1, 2, 3], customers.Select(c => c.Id));
        Rel.Customer ann = customers[0];
        Assert.Equal([10, 11], ann.Orders.Select(o => o.Id));
        Assert.Equal([1, 2], ann.Orders.First().Lines.Select(l => l.LineNo));
        Assert.Empty(ann.Orders.Last().Lines);
        Assert.All(ann.Orders, order => Assert.Same(ann, order.Customer));
        Assert.Same(ann, ann.Profile!.Customer);
        Assert.Empty(customers[1].Orders);
        Assert.Null(customers[1].Profile);
        Assert.Equal([12], customers[2].Orders.Select(o => o.Id));

        // One object per key across the result: one entry each, and the rows of one order give one instance.
        Assert.Equal(3 + 3 + 3 + 1, shop.StateManager.Entries.Count);
        Assert.All(shop.StateManager.Entries, entry => Assert.Equal(EntityState.Unchanged, entry.State));

        foreach (Rel.Customer customer in customers)
        {
            Assert.True(Loaded(shop, customer, nameof(Rel.Customer.Orders)));
            Assert.True(Loaded(shop, customer, nameof(Rel.Customer.Profile)));
            Assert.False(Loaded(shop, customer, nameof(Rel.Customer.Passport)));
            Assert.All(customer.Orders, order => Assert.True(Loaded(shop, order, nameof(Rel.Order.Lines))));
        }
    }

    [Fact]
    public async Task Tracking_graph_streams()
    {
        var source = new ScriptedSource();
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, GraphRows)));

        await using IAsyncEnumerator<Rel.Customer> stream = Graph(shop).AsAsyncEnumerable().GetAsyncEnumerator(Token);

        // A root completes when the next row's key differs: the first customer needs its three rows and the fourth.
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(1, stream.Current.Id);
        Assert.Equal(2, stream.Current.Orders.Count);
        Assert.Equal(4, source.Reads);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(2, stream.Current.Id);
        Assert.Equal(5, source.Reads);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(3, stream.Current.Id);
        Assert.False(await stream.MoveNextAsync());
    }

    [Fact]
    public async Task First_reads_one_root_with_its_rows()
    {
        var source = new ScriptedSource();
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, GraphRows[..3])));

        Rel.Customer first = await Graph(shop).FirstAsync(Token);

        Assert.Equal(1, first.Id);
        Assert.Equal([10, 11], first.Orders.Select(o => o.Id));

        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, GraphRows[..4])));
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Graph(shop).SingleAsync(Token)
        );
        Assert.Equal("Sequence contains more than one element", error.Message);
    }

    [Fact]
    public async Task An_unreadable_join_row_names_its_join_entity()
    {
        var source = new ScriptedSource();
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(source));
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1, "a", 5, "x", "one", 5],
                    ]
                )
            )
        );

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            blog.Set<Rel.Post>().Include(p => p.Tags).ToListAsync(Token)
        );

        Assert.StartsWith("PostTag.PostsId (column PostsId, integer): ", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Skip_include_tracks_join_rows()
    {
        var source = new ScriptedSource();
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(source));
        // Post (Id, Title), Tag (Id, Label), PostTag (PostsId, TagsId).
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1, "a", 5, "x", 1, 5],
                        [1, "a", 6, "y", 1, 6],
                        [2, "b", 5, "x", 2, 5],
                        [3, "c", null, null, null, null],
                    ]
                )
            )
        );

        List<Rel.Post> posts = await blog.Set<Rel.Post>().Include(p => p.Tags).ToListAsync(Token);

        Assert.Equal([5, 6], posts[0].Tags.Select(t => t.Id));
        Assert.Same(posts[0].Tags.First(), Assert.Single(posts[1].Tags));
        Assert.Equal([1, 2], posts[0].Tags.First().Posts.Select(p => p.Id));
        Assert.Empty(posts[2].Tags);
        List<InternalEntry> rows = [.. blog.StateManager.Entries.Where(entry => entry.EntityType.Name == "PostTag")];
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.Equal(EntityState.Unchanged, row.State));
        Assert.All(posts, post => Assert.True(Loaded(blog, post, nameof(Rel.Post.Tags))));

        Rel.Tag x = posts[0].Tags.First();
        posts[0].Tags.Remove(x);
        blog.StateManager.DetectChanges();

        InternalEntry deleted = Assert.Single(blog.StateManager.Entries, entry => entry.State == EntityState.Deleted);
        Assert.Equal("PostTag", deleted.EntityType.Name);
        Assert.Equal(2, rows.Count(row => row.State == EntityState.Unchanged));
        Assert.Contains(deleted, rows);
        Assert.DoesNotContain(posts[0], x.Posts);
        Assert.Same(x, Assert.Single(posts[1].Tags));
    }

    [Fact]
    public async Task No_tracking_graph()
    {
        var source = new ScriptedSource();
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, GraphRows)));

        List<Rel.Customer> customers = await Graph(shop).AsNoTracking().ToListAsync(Token);

        Assert.Empty(shop.StateManager.Entries);
        Rel.Customer ann = customers[0];
        Assert.Equal([10, 11], ann.Orders.Select(o => o.Id));
        Assert.Equal([1, 2], ann.Orders.First().Lines.Select(l => l.LineNo));
        Assert.All(ann.Orders, order => Assert.Same(ann, order.Customer));
        Assert.All(ann.Orders.First().Lines, line => Assert.Same(ann.Orders.First(), line.Order));
        Assert.Same(ann, ann.Profile!.Customer);
        Assert.Empty(customers[1].Orders);
        Assert.Null(customers[1].Profile);

        // A reference included from many rows is a new object per row, holding the order that reached it.
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [10, 1, On, 5m, 1, "Ann"],
                        [11, 1, On, 7m, 1, "Ann"],
                    ]
                )
            )
        );
        List<Rel.Order> orders = await shop.Set<Rel.Order>().AsNoTracking().Include(o => o.Customer).ToListAsync(Token);

        Assert.NotSame(orders[0].Customer, orders[1].Customer);
        Assert.Equal(1, orders[1].Customer.Id);
        Assert.Same(orders[0], Assert.Single(orders[0].Customer.Orders));
        Assert.Same(orders[1], Assert.Single(orders[1].Customer.Orders));
        Assert.Empty(shop.StateManager.Entries);
    }

    [Fact]
    public async Task Multiple_collection_warning()
    {
        var log = new AqLog();
        var source = new ScriptedSource();
        await using var teams = new TeamContext(
            new DbContextOptionsBuilder<TeamContext>().UseProvider(new ScriptedProvider(source)).UseLogger(log).Options
        );

        for (int run = 0; run < 2; run++)
        {
            source.Enqueue(ScriptStep.Rows(new StatementResult(-1, [])));
            _ = await teams.Set<Team>().Include(t => t.Players).Include(t => t.Coaches).ToListAsync(Token);
        }

        string warning = Assert.Single(log.Lines(LogLevel.Warning));
        Assert.Equal(
            "The query of Team loads the collections Team.Players and Team.Coaches in one statement, whose rows repeat for each"
                + " combination of them; AsSplitQuery loads each collection in a statement of its own.",
            warning
        );

        // One collection per level, a nested one, or a behaviour written out: no Warning.
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, [])));
        _ = await teams.Set<Team>().Include(t => t.Players).ThenInclude(p => p.Medals).ToListAsync(Token);
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, [])));
        _ = await teams.Set<Team>().Include(t => t.Players).Include(t => t.Coaches).AsSingleQuery().ToListAsync(Token);
        Assert.Single(log.Lines(LogLevel.Warning));
    }

    private static IQueryable<Rel.Customer> Graph(Rel.ShopContext shop) =>
        shop.Set<Rel.Customer>().Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Profile);

    private static bool Loaded(DbContext context, object entity, string navigation)
    {
        InternalEntry entry = context.StateManager.Find(entity)!;
        return entry.Loaded[InternalEntry.LoadedSlot(entry.EntityType, navigation)];
    }

    public sealed class Team
    {
        public int Id { get; set; }

        public List<Player> Players { get; set; } = [];

        public List<Coach> Coaches { get; set; } = [];
    }

    public sealed class Player
    {
        public int Id { get; set; }

        public int TeamId { get; set; }

        public List<Medal> Medals { get; set; } = [];
    }

    public sealed class Coach
    {
        public int Id { get; set; }

        public int TeamId { get; set; }
    }

    public sealed class Medal
    {
        public int Id { get; set; }

        public int PlayerId { get; set; }
    }

    public sealed class TeamContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Team>();
            modelBuilder.Entity<Player>();
            modelBuilder.Entity<Coach>();
            modelBuilder.Entity<Medal>();
        }
    }
}
