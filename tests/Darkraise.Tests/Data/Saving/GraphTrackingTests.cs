using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class GraphTrackingTests
{
    [Fact]
    public async Task Add_walks_the_graph()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        Rel.Order[] orders = [OrderWithLines(0, 1, 2), OrderWithLines(0, 1, 2)];
        var customer = new Rel.Customer { Name = "Ada", Orders = [.. orders] };

        context.Set<Rel.Customer>().Add(customer);

        IReadOnlyList<InternalEntry> pending = context.StateManager.Pending();
        Assert.Equal(7, pending.Count);
        Assert.All(pending, entry => Assert.Equal(EntityState.Added, entry.State));
        Assert.Same(customer, pending[0].Entity);
        foreach (Rel.Order order in orders)
        {
            Assert.Same(customer, order.Customer);
            Assert.All(order.Lines, line => Assert.Same(order, line.Order));
            Assert.All(order.Lines, line => Assert.False(context.StateManager.Find(line)!.InKeyIndex));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Attach_and_Update_follow_the_state_table(bool update)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        Rel.Order known = OrderWithLines(10, 1);
        var fresh = new Rel.Order { Id = 0 };
        var tracked = new Rel.Order { Id = 12, CustomerId = 1 };
        context.Add(tracked);
        var customer = new Rel.Customer { Id = 1, Orders = [known, fresh, tracked] };

        if (update)
            context.Set<Rel.Customer>().Update(customer);
        else
            context.Set<Rel.Customer>().Attach(customer);

        EntityState settled = update ? EntityState.Modified : EntityState.Unchanged;
        Assert.Equal(settled, context.Entry(customer).State);
        Assert.Equal(settled, context.Entry(known).State);
        Assert.Equal(settled, context.Entry(known.Lines[0]).State);
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);
        Assert.Equal(EntityState.Added, context.Entry(tracked).State);
        Assert.Equal(1, known.CustomerId);
        Assert.Same(customer, tracked.Customer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tracked_dependent_moves_to_the_walked_principal_holding_it(bool attach)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order();
        var passport = new Rel.Passport { Number = "P1" };
        context.Add(order);
        context.Add(passport);
        var customer = new Rel.Customer
        {
            Id = attach ? 7 : 0,
            Orders = [order],
            Passport = passport,
        };

        if (attach)
            context.Attach(customer);
        else
            context.Add(customer);

        Assert.Same(customer, order.Customer);
        Assert.Same(customer, passport.Customer);
        Assert.Equal(EntityState.Added, context.Entry(order).State);
        Assert.Equal(EntityState.Added, context.Entry(passport).State);
        if (attach)
        {
            Assert.Equal((7, 7), (order.CustomerId, passport.CustomerId));
        }
        else
        {
            InternalEntry principal = context.StateManager.Find(customer)!;
            foreach (object dependent in new object[] { order, passport })
            {
                InternalEntry entry = context.StateManager.Find(dependent)!;
                Assert.Same(principal, context.StateManager.Fixer.WaitingPrincipal(entry, entry.EntityType.ForeignKeys[0]));
            }
        }
    }

    [Fact]
    public async Task Failure_tracks_nothing()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var line = new Rel.Line { OrderId = 10, LineNo = 1 };
        context.Attach(line);
        var first = new Rel.Order { Id = 10 };
        var second = new Rel.Order { Id = 10 };
        var customer = new Rel.Customer { Id = 1, Orders = [first, second] };

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
            context.Set<Rel.Customer>().Attach(customer)
        );

        Assert.Equal(
            "Another instance of Order with the same key (Id) is already tracked. A context tracks one instance per key: "
                + "use the tracked instance, or detach it first.",
            refused.Message
        );
        Assert.Null(context.StateManager.Find(customer));
        Assert.Null(context.StateManager.Find(first));
        Assert.Null(context.StateManager.Find(second));
        Assert.Null(first.Customer);
        Assert.Null(second.Customer);
        Assert.Equal(0, first.CustomerId);
        Assert.Equal(0, second.CustomerId);
        Assert.Equal([first, second], customer.Orders);
        Assert.Null(line.Order);
        Assert.Empty(first.Lines);
        Assert.Equal(EntityState.Unchanged, context.Entry(line).State);
        Assert.Same(line, Assert.Single(context.StateManager.Entries).Entity);
    }

    [Fact]
    public async Task Remove_of_untracked_attaches_first()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        Rel.Order[] orders = [new() { Id = 10 }, new() { Id = 11 }];
        var customer = new Rel.Customer { Id = 1, Orders = [.. orders] };

        context.Set<Rel.Customer>().Remove(customer);

        Assert.Equal(EntityState.Deleted, context.Entry(customer).State);
        // The required relationship cascades (spec A9: the graph is attached first, then the delete behaviours apply).
        Assert.All(orders, order => Assert.Equal(EntityState.Deleted, context.Entry(order).State));
        Assert.All(orders, order => Assert.Same(customer, order.Customer));
        Assert.All(orders, order => Assert.Equal(1, order.CustomerId));
        Assert.Equal(3, context.StateManager.Entries.Count);

        await using var other = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var owner = new Rel.Customer { Id = 1 };
        var removed = new Rel.Order { Id = 10, Customer = owner };

        other.Set<Rel.Order>().Remove(removed);

        Assert.Equal(EntityState.Deleted, other.Entry(removed).State);
        Assert.Equal(EntityState.Unchanged, other.Entry(owner).State);
        Assert.Equal(1, removed.CustomerId);
        Assert.Same(removed, Assert.Single(owner.Orders));

        var unsaved = new Rel.Order { Customer = owner };

        other.Set<Rel.Order>().Remove(unsaved);

        Assert.Equal(EntityState.Detached, other.Entry(unsaved).State);
        Assert.Equal(2, other.StateManager.Entries.Count);
    }

    [Fact]
    public async Task Skip_collections_create_join_rows()
    {
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        Rel.Tag[] tags = [new() { Label = "a" }, new() { Label = "b" }];
        var post = new Rel.Post { Title = "p", Tags = [.. tags] };
        tags[0].Posts.Add(post);

        blog.Set<Rel.Post>().Add(post);

        InternalEntry[] added = RowsOf(blog, "PostTag");
        Assert.Equal(2, added.Length);
        Assert.All(added, row => Assert.Equal(EntityState.Added, row.State));
        Assert.All(added, row => Assert.False(row.InKeyIndex));
        Assert.All(tags, tag => Assert.Equal(EntityState.Added, blog.Entry(tag).State));

        await using var attached = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        Rel.Tag[] known = [new() { Id = 2 }, new() { Id = 3 }];
        var existing = new Rel.Post { Id = 1, Tags = [.. known] };

        attached.Set<Rel.Post>().Attach(existing);

        InternalEntry[] rows = RowsOf(attached, "PostTag");
        Assert.Equal(2, rows.Length);
        Assert.All(rows, row => Assert.Equal(EntityState.Unchanged, row.State));
        Assert.Equal(
            ["1,2", "1,3"],
            rows.Select(row => string.Join(",", ((JoinRow)row.Entity).Values.Select(v => v.ToInvariantText()))).Order()
        );
        Assert.All(known, tag => Assert.Same(existing, Assert.Single(tag.Posts)));

        await using var tagged = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(new ScriptedSource()));
        var label = new Rel.Label { Id = 5 };
        var article = new Rel.Article { Id = 4, Labels = [label] };

        tagged.Set<Rel.Article>().Attach(article);

        var link = (Rel.ArticleLabel)Assert.Single(RowsOf(tagged, nameof(Rel.ArticleLabel))).Entity;
        Assert.Equal((4, 5), (link.ArticleId, link.LabelId));
        Assert.Equal(EntityState.Unchanged, tagged.Entry(link).State);
        Assert.Same(article, Assert.Single(label.Articles));
    }

    [Fact]
    public async Task Update_adds_the_join_rows_it_reaches()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1), new StatementResult(1), new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(source));
        var tag = new Rel.Tag { Id = 2 };
        var post = new Rel.Post { Id = 1, Tags = [tag] };

        blog.Update(post);

        Assert.Equal(EntityState.Added, Assert.Single(RowsOf(blog, "PostTag")).State);
        Assert.Equal(EntityState.Modified, blog.Entry(tag).State);
        Assert.Equal(3, await blog.SaveChangesAsync());
        Assert.Single(source.Sent[0], sql => sql.StartsWith("INSERT INTO \"PostTag\"", StringComparison.Ordinal));

        // A pair the context already tracks keeps its row.
        await using var known = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var tracked = new Rel.Post { Id = 1, Tags = [new Rel.Tag { Id = 2 }] };
        known.Attach(tracked);
        known.Update(tracked);
        Assert.Equal(EntityState.Unchanged, Assert.Single(RowsOf(known, "PostTag")).State);
    }

    private static InternalEntry[] RowsOf(DbContext context, string name) =>
        [.. context.StateManager.Entries.Where(entry => entry.EntityType.DisplayName == name)];

    private static Rel.Order OrderWithLines(int id, params int[] lineNumbers)
    {
        var order = new Rel.Order { Id = id };
        foreach (int lineNo in lineNumbers)
            order.Lines.Add(new Rel.Line { OrderId = id, LineNo = lineNo });
        return order;
    }
}
