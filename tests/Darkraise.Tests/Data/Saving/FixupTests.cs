using System.Collections.ObjectModel;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class FixupTests
{
    private static readonly DateTimeOffset Placed = new(2026, 12, 6, 1, 2, 3, TimeSpan.Zero);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Tracking_connects_both_ways_in_any_order(bool ordersFirst, bool query)
    {
        object?[][] customerRows =
        [
            [1, "Ada"],
            [2, "Bo"],
        ];
        object?[][] orderRows =
        [
            [10, 1, Placed, 5m],
            [11, 1, Placed, 6m],
            [12, 2, Placed, 7m],
        ];
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1, ordersFirst ? orderRows : customerRows)),
            ScriptStep.Rows(new StatementResult(1, ordersFirst ? customerRows : orderRows))
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));

        List<Rel.Customer> customers = [];
        List<Rel.Order> orders = [];
        foreach (bool loadOrders in new[] { ordersFirst, !ordersFirst })
        {
            if (loadOrders)
                orders = query ? await context.Set<Rel.Order>().ToListAsync() : AttachAll(context, OrdersOf(orderRows));
            else
                customers = query
                    ? await context.Set<Rel.Customer>().ToListAsync()
                    : AttachAll(context, CustomersOf(customerRows));
        }

        Assert.Equal([10, 11], customers[0].Orders.Select(o => o.Id).Order());
        Assert.Equal([12], customers[1].Orders.Select(o => o.Id));
        Assert.Same(customers[0], orders[0].Customer);
        Assert.Same(customers[0], orders[1].Customer);
        Assert.Same(customers[1], orders[2].Customer);
        Assert.All(orders, order => Assert.Equal(EntityState.Unchanged, context.Entry(order).State));
    }

    [Fact]
    public async Task No_tracking_connects_nothing_tracked()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [10, 1, Placed, 5m],
                    ]
                )
            )
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var customer = new Rel.Customer { Id = 1, Name = "Ada" };
        context.Set<Rel.Customer>().Attach(customer);

        Rel.Order order = Assert.Single(await context.Set<Rel.Order>().AsNoTracking().ToListAsync());

        Assert.Empty(customer.Orders);
        Assert.Null(order.Customer);
        Assert.Null(context.StateManager.Find(order));
    }

    [Fact]
    public async Task Pending_principal_key_keeps_the_dependent_unindexed()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [7],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [8],
                    ]
                )
            ),
            ScriptStep.Rows(new StatementResult(1), new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        var first = new Rel.Order { PlacedOn = Placed };
        var second = new Rel.Order { PlacedOn = Placed };
        context.Set<Rel.Order>().Add(first);
        context.Set<Rel.Order>().Add(second);
        var one = new Rel.Line { LineNo = 1, Order = first };
        var two = new Rel.Line { LineNo = 1, Order = second };

        context.Set<Rel.Line>().Add(one);
        context.Set<Rel.Line>().Add(two);

        InternalEntry oneEntry = context.StateManager.Find(one)!;
        InternalEntry twoEntry = context.StateManager.Find(two)!;
        Assert.Equal((EntityState.Added, false), (oneEntry.State, oneEntry.InKeyIndex));
        Assert.Equal((EntityState.Added, false), (twoEntry.State, twoEntry.InKeyIndex));
        Assert.Same(one, Assert.Single(first.Lines));
        Assert.Same(two, Assert.Single(second.Lines));
        var attached = new Rel.Line { LineNo = 2, Order = first };
        Assert.Equal(EntityState.Added, context.Set<Rel.Line>().Attach(attached).State);
        Assert.False(context.StateManager.Find(attached)!.InKeyIndex);
        context.Entry(attached).State = EntityState.Detached;
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
            context.Entry(new Rel.Line { LineNo = 3, Order = first }).State = EntityState.Unchanged
        );
        Assert.StartsWith(
            "Line.OrderId: the key holds the key of Order, which is generated",
            refused.Message,
            StringComparison.Ordinal
        );

        await context.SaveChangesAsync();

        Assert.Equal((7, 8), (first.Id, second.Id));
        Assert.Equal((7, 8), (one.OrderId, two.OrderId));
        Assert.Equal((EntityState.Unchanged, true), (oneEntry.State, oneEntry.InKeyIndex));
        Assert.Equal((EntityState.Unchanged, true), (twoEntry.State, twoEntry.InKeyIndex));
        var lines = (RuntimeEntityType<Rel.Line>)context.GetModel().FindEntityType(typeof(Rel.Line))!;
        Assert.True(context.StateManager.TryGetTracked(lines, Key(7, 1), out Rel.Line? tracked));
        Assert.Same(one, tracked);
        Assert.True(context.StateManager.TryGetTracked(lines, Key(8, 1), out tracked));
        Assert.Same(two, tracked);
    }

    [Fact]
    public async Task Known_principal_key_is_copied_before_indexing()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        Guid g1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        Guid g2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var s1 = new Rel.Shipment { Id = g1 };
        var s2 = new Rel.Shipment { Id = g2 };
        context.Set<Rel.Shipment>().Attach(s1);
        context.Set<Rel.Shipment>().Attach(s2);

        var p1 = new Rel.Parcel { ParcelNo = 1, Shipment = s1 };
        var p2 = new Rel.Parcel { ParcelNo = 1, Shipment = s2 };
        context.Set<Rel.Parcel>().Add(p1);
        context.Set<Rel.Parcel>().Add(p2);
        var manifest = new Rel.Manifest { Shipment = s1 };
        context.Set<Rel.Manifest>().Add(manifest);

        Assert.Equal((g1, 1), (p1.ShipmentId, p1.ParcelNo));
        Assert.Equal((g2, 1), (p2.ShipmentId, p2.ParcelNo));
        Assert.Equal(g1, manifest.ShipmentId);
        Assert.All(new object[] { p1, p2, manifest }, e => Assert.True(context.StateManager.Find(e)!.InKeyIndex));
        Assert.Same(p1, Assert.Single(s1.Parcels));
        Assert.Same(manifest, s1.Manifest);

        var o10 = new Rel.Order { Id = 10, CustomerId = 1 };
        var o11 = new Rel.Order { Id = 11, CustomerId = 1 };
        context.Set<Rel.Order>().Attach(o10);
        context.Set<Rel.Order>().Attach(o11);
        var l10 = new Rel.Line { LineNo = 1 };
        var l11 = new Rel.Line { LineNo = 1 };
        o10.Lines.Add(l10);
        o11.Lines.Add(l11);
        context.Set<Rel.Line>().Add(l10);
        context.Set<Rel.Line>().Add(l11);

        Assert.Equal((10, 1), (l10.OrderId, l10.LineNo));
        Assert.Equal((11, 1), (l11.OrderId, l11.LineNo));
        Assert.Same(o10, l10.Order);
        Assert.Same(o11, l11.Order);
        Assert.True(context.StateManager.Find(l10)!.InKeyIndex);

        var kept = new Rel.Line
        {
            OrderId = 10,
            LineNo = 2,
            Order = o10,
        };
        context.Set<Rel.Line>().Attach(kept);
        kept.Order = o11;
        context.Set<Rel.Line>().Update(kept);
        InvalidOperationException changed = Assert.Throws<InvalidOperationException>(() => context.StateManager.DetectChanges());
        Assert.StartsWith("Line.OrderId: a key property of a tracked entity changed", changed.Message, StringComparison.Ordinal);
        Assert.Equal(10, kept.OrderId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tracked_join_row_connects_its_ends(bool rowFirst)
    {
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var join = (RuntimeEntityType<JoinRow>)blog.GetModel().FindEntityType("PostTag")!;
        var post = new Rel.Post { Id = 1 };
        var tag = new Rel.Tag { Id = 2 };
        JoinRow row = join.Create();
        join.Binders[0].Set(row, ScalarValue.From(1));
        join.Binders[1].Set(row, ScalarValue.From(2));
        if (rowFirst)
            blog.StateManager.SetState(join, row, EntityState.Unchanged);
        blog.Set<Rel.Post>().Attach(post);
        blog.Set<Rel.Tag>().Attach(tag);
        if (!rowFirst)
            blog.StateManager.SetState(join, row, EntityState.Unchanged);

        Assert.Same(tag, Assert.Single(post.Tags));
        Assert.Same(post, Assert.Single(tag.Posts));

        await using var tagged = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(new ScriptedSource()));
        var article = new Rel.Article { Id = 1 };
        var label = new Rel.Label { Id = 2 };
        var link = new Rel.ArticleLabel { ArticleId = 1, LabelId = 2 };
        if (rowFirst)
            tagged.Set<Rel.ArticleLabel>().Attach(link);
        tagged.Set<Rel.Article>().Attach(article);
        tagged.Set<Rel.Label>().Attach(label);
        if (!rowFirst)
            tagged.Set<Rel.ArticleLabel>().Attach(link);

        Assert.Same(label, Assert.Single(article.Labels));
        Assert.Same(article, Assert.Single(label.Articles));
    }

    [Fact]
    public async Task Failed_fixup_leaves_nothing_tracked()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var customer = new Rel.Customer { Id = 1, Orders = new ReadOnlyCollection<Rel.Order>([]) };
        context.Set<Rel.Customer>().Attach(customer);
        var order = new Rel.Order { Id = 10, CustomerId = 1 };

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
            context.Set<Rel.Order>().Attach(order)
        );

        Assert.Equal(
            "The collection navigation Customer.Orders is read-only; give it a settable ICollection<T>.",
            refused.Message
        );
        Assert.Null(context.StateManager.Find(order));
        Assert.Null(order.Customer);
        Assert.Equal(10, order.Id);

        await using var later = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var first = new Rel.Order { Id = 10, CustomerId = 1 };
        later.Set<Rel.Order>().Attach(first);
        var owner = new Rel.Customer { Id = 1, Orders = new ReadOnlyCollection<Rel.Order>([]) };

        Assert.Throws<InvalidOperationException>(() => later.Set<Rel.Customer>().Attach(owner));

        Assert.Null(later.StateManager.Find(owner));
        Assert.Null(first.Customer);
        Assert.Equal(EntityState.Unchanged, later.Entry(first).State);
        var replacement = new Rel.Customer { Id = 1 };
        later.Set<Rel.Customer>().Attach(replacement);
        Assert.Same(replacement, first.Customer);
    }

    [Fact]
    public async Task A_member_added_back_reattaches_its_join_row()
    {
        var source = new ScriptedSource();
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(source));
        var tag = new Rel.Tag { Id = 2 };
        var post = new Rel.Post { Id = 1, Tags = [tag] };
        blog.Attach(post);
        InternalEntry row = Assert.Single(blog.StateManager.Entries, entry => entry.Entity is JoinRow);

        post.Tags.Remove(tag);
        blog.StateManager.DetectChanges();
        Assert.Equal(EntityState.Deleted, row.State);
        Assert.Empty(tag.Posts);
        post.Tags.Add(tag);
        blog.StateManager.DetectChanges();

        Assert.Same(row, Assert.Single(blog.StateManager.Entries, entry => entry.Entity is JoinRow));
        Assert.Equal(EntityState.Unchanged, row.State);
        Assert.Same(tag, Assert.Single(post.Tags));
        Assert.Same(post, Assert.Single(tag.Posts));
        Assert.Equal(0, await blog.SaveChangesAsync());
        Assert.Empty(source.Sent);

        // From the other side, whose own collection lost the pair through the first one's change.
        post.Tags.Remove(tag);
        blog.StateManager.DetectChanges();
        tag.Posts.Add(post);
        blog.StateManager.DetectChanges();

        Assert.Equal(EntityState.Unchanged, row.State);
        Assert.Same(tag, Assert.Single(post.Tags));
        Assert.Same(post, Assert.Single(tag.Posts));
        Assert.Equal(0, await blog.SaveChangesAsync());
    }

    [Theory]
    [InlineData(0, "Add")]
    [InlineData(0, "Update")]
    [InlineData(0, "=Added")]
    [InlineData(0, "Attach")]
    [InlineData(5, "Add")]
    [InlineData(5, "Attach")]
    public async Task A_key_assigned_between_two_calls_connects_the_dependents(int first, string op)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = first };
        context.Add(order);
        var line = new Rel.Line { OrderId = 10, LineNo = 1 };
        context.Attach(line);
        Assert.Null(line.Order);

        order.Id = 10;
        Apply(context, order, op);

        Assert.Same(order, line.Order);
        Assert.Same(line, Assert.Single(order.Lines));
        Assert.Equal(op == "Attach" ? EntityState.Unchanged : EntityState.Added, context.Entry(order).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(line).State);
    }

    [Fact]
    public async Task A_join_row_whose_key_is_assigned_between_two_calls_connects_its_ends()
    {
        await using var tagged = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(new ScriptedSource()));
        var article = new Rel.Article { Id = 1 };
        var label = new Rel.Label { Id = 2 };
        tagged.Attach(article);
        tagged.Attach(label);
        var link = new Rel.ArticleLabel();
        tagged.Add(link);

        (link.ArticleId, link.LabelId) = (1, 2);
        tagged.Add(link);

        Assert.Same(label, Assert.Single(article.Labels));
        Assert.Same(article, Assert.Single(label.Articles));
    }

    [Theory]
    [InlineData("Add")]
    [InlineData("Update")]
    [InlineData("=Added")]
    public async Task An_entry_waiting_for_a_principals_key_still_takes_it(string op)
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [7],
                    ]
                )
            ),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        var order = new Rel.Order { PlacedOn = Placed };
        var line = new Rel.Line { LineNo = 1, Order = order };
        context.Add(order);
        context.Add(line);

        Apply(context, line, op);

        Assert.False(context.StateManager.Find(line)!.InKeyIndex);
        Assert.Equal(2, await context.SaveChangesAsync());
        Assert.Equal((7, 7), (order.Id, line.OrderId));
        Assert.Same(order, line.Order);
        Assert.Same(line, Assert.Single(order.Lines));
        Assert.True(context.StateManager.Find(line)!.InKeyIndex);
    }

    [Theory]
    [InlineData("Update")]
    [InlineData("=Modified")]
    public async Task A_settled_entry_waiting_for_a_principals_key_still_takes_it(string op)
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [5],
                    ]
                )
            ),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        var first = new Rel.Customer { Id = 1 };
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(first);
        context.Attach(order);
        var fresh = new Rel.Customer { Name = "new" };
        order.Customer = fresh;
        context.StateManager.DetectChanges();

        Apply(context, order, op);

        Assert.Equal(2, await context.SaveChangesAsync());
        Assert.Equal((5, 5), (fresh.Id, order.CustomerId));
        Assert.Same(fresh, order.Customer);
        Assert.Same(order, Assert.Single(fresh.Orders));
        Assert.Empty(first.Orders);
    }

    [Theory]
    [InlineData("Add")]
    [InlineData("Update")]
    [InlineData("Attach")]
    [InlineData("=Added")]
    public async Task A_settled_entry_takes_the_key_its_principal_was_assigned(string op)
    {
        var source = new ScriptedSource(
            op == "Attach"
                ? ScriptStep.Rows(new StatementResult(1))
                : ScriptStep.Rows(new StatementResult(1), new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(new Rel.Customer { Id = 1 });
        context.Attach(order);
        var fresh = new Rel.Customer { Name = "new" };
        order.Customer = fresh;
        context.StateManager.DetectChanges();

        fresh.Id = 7;
        Apply(context, fresh, op);
        await context.SaveChangesAsync();

        Assert.Contains(
            source.Parameters,
            parameters => parameters.SequenceEqual([(ScalarKind.Int32, (object?)7), (ScalarKind.Int32, 10)])
        );
        Assert.Equal(7, order.CustomerId);
        Assert.Equal(EntityState.Unchanged, context.Entry(order).State);
    }

    [Fact]
    public async Task A_refused_key_reaches_no_dependent()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1), new StatementResult(1), new StatementResult(1)),
            ScriptStep.Ok()
        );
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source, chainedSaves: false));
        var settled = new Rel.Order { Id = 10, CustomerId = 1 };
        var added = new Rel.Order { Id = 11 };
        context.Attach(new Rel.Customer { Id = 1 });
        context.Attach(new Rel.Customer { Id = 7 });
        context.Attach(settled);
        var fresh = new Rel.Customer { Name = "new" };
        settled.Customer = fresh;
        added.Customer = fresh;
        context.Add(added);
        context.StateManager.DetectChanges();

        fresh.Id = 7;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Empty(source.Sent);
        fresh.Id = 8;
        await context.SaveChangesAsync();

        Assert.Equal((8, 8), (settled.CustomerId, added.CustomerId));
        Assert.Contains(
            source.Parameters,
            parameters => parameters.SequenceEqual([(ScalarKind.Int32, (object?)8), (ScalarKind.Int32, 10)])
        );
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Dependents_follow_a_changed_key_of_an_added_principal(bool settled, bool addedAgain)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        if (settled)
            context.Attach(order);
        var customer = new Rel.Customer { Id = 7 };
        customer.Orders.Add(order);
        context.Add(customer);
        context.StateManager.DetectChanges();
        Assert.Equal(7, order.CustomerId);

        foreach (int key in new[] { 8, 9 })
        {
            customer.Id = key;
            if (addedAgain)
                context.Add(customer);
            context.StateManager.DetectChanges();
            Assert.Equal(key, order.CustomerId);
        }
        Assert.Equal(settled ? EntityState.Modified : EntityState.Added, context.StateManager.Find(order)!.State);

        customer.Id = 0;
        context.StateManager.DetectChanges();
        customer.Id = 5;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(5, order.CustomerId);
        Assert.Same(customer, order.Customer);
        Assert.Same(order, Assert.Single(customer.Orders));
    }

    [Fact]
    public async Task Exchanged_keys_take_their_own_dependents()
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var first = new Rel.Post { Id = 7, Tags = { new Rel.Tag { Id = 1 } } };
        var second = new Rel.Post { Id = 8, Tags = { new Rel.Tag { Id = 2 } } };
        context.Add(first);
        context.Add(second);
        context.StateManager.DetectChanges();

        (first.Id, second.Id) = (8, 7);
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(["7, 2", "8, 1"], JoinRows(context));
    }

    // "both": the two posts ask for one new key.
    [Theory]
    [InlineData("added")]
    [InlineData("settled")]
    [InlineData("both")]
    public async Task A_refused_key_mixes_no_join_rows(string other)
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var first = new Rel.Post { Id = 7, Tags = { new Rel.Tag { Id = 1 } } };
        var second = new Rel.Post { Id = 8, Tags = { new Rel.Tag { Id = 2 } } };
        context.Add(first);
        if (other == "settled")
            context.Attach(second);
        else
            context.Add(second);
        context.StateManager.DetectChanges();

        first.Id = other == "both" ? 10 : 8;
        second.Id = other == "both" ? 10 : 8;
        for (int save = 0; save < 2; save++)
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        (first.Id, second.Id) = (9, 8);
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(["8, 2", "9, 1"], JoinRows(context));
    }

    // The second post's new key is refused, and the first asks for the key the second leaves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_key_in_a_chain_mixes_no_join_rows(bool inTwoSaves)
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var first = new Rel.Post { Id = 7, Tags = { new Rel.Tag { Id = 1 } } };
        var second = new Rel.Post { Id = 8, Tags = { new Rel.Tag { Id = 2 } } };
        context.Add(first);
        context.Add(second);
        context.Attach(new Rel.Post { Id = 10 });
        context.StateManager.DetectChanges();

        second.Id = 10;
        if (inTwoSaves)
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        first.Id = 8;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        second.Id = 9;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(["8, 1", "9, 2"], JoinRows(context));
    }

    [Fact]
    public async Task A_settled_entrys_refused_key_change_can_be_taken_back()
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var first = new Rel.Post { Id = 7, Tags = { new Rel.Tag { Id = 1 } } };
        var second = new Rel.Post { Id = 8, Tags = { new Rel.Tag { Id = 2 } } };
        context.Add(first);
        context.Attach(second);
        context.StateManager.DetectChanges();

        (first.Id, second.Id) = (8, 7);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        (first.Id, second.Id) = (7, 8);
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(["7, 1", "8, 2"], JoinRows(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tag_added_under_a_refused_key_stays_with_its_post(bool otherHasIt)
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var first = new Rel.Post { Id = 7, Tags = { new Rel.Tag { Id = 1 } } };
        var second = new Rel.Post { Id = 8, Tags = { new Rel.Tag { Id = 2 } } };
        context.Add(first);
        context.Add(second);
        context.StateManager.DetectChanges();

        first.Id = 8;
        first.Tags.Add(otherHasIt ? second.Tags.First() : new Rel.Tag { Id = 3 });
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        first.Id = 9;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(["8, 2", "9, 1", otherHasIt ? "9, 2" : "9, 3"], JoinRows(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_tag_added_while_keys_are_exchanged_stays_with_its_post(bool otherHasIt)
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var first = new Rel.Post { Id = 7, Tags = { new Rel.Tag { Id = 1 } } };
        var second = new Rel.Post { Id = 8, Tags = { new Rel.Tag { Id = 2 } } };
        context.Add(first);
        context.Add(second);
        context.StateManager.DetectChanges();

        (first.Id, second.Id) = (8, 7);
        first.Tags.Add(otherHasIt ? second.Tags.First() : new Rel.Tag { Id = 3 });
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(["7, 2", "8, 1", otherHasIt ? "8, 2" : "8, 3"], JoinRows(context));
    }

    [Fact]
    public async Task A_tag_removed_with_a_key_change_leaves_no_join_row()
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var gone = new Rel.Tag { Id = 1 };
        var post = new Rel.Post
        {
            Id = 7,
            Tags =
            {
                gone,
                new Rel.Tag { Id = 2 },
            },
        };
        context.Add(post);
        context.StateManager.DetectChanges();

        post.Id = 9;
        post.Tags.Remove(gone);
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(["9, 2"], JoinRows(context));
    }

    [Fact]
    public async Task A_duplicate_key_beside_a_changed_principal_key_is_refused_and_can_be_corrected()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var first = new Rel.Order { Id = 10 };
        var customer = new Rel.Customer { Id = 7, Orders = { first } };
        context.Add(customer);
        context.StateManager.DetectChanges();

        customer.Id = 8;
        var second = new Rel.Order { Id = 10 };
        customer.Orders.Add(second);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Null(context.StateManager.Find(second));
        second.Id = 11;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal((8, 8), (first.CustomerId, second.CustomerId));
        // Found through a navigation with its generated key set: Modified (R13), which the save writes.
        Assert.Equal(EntityState.Modified, context.StateManager.Find(second)!.State);
        Assert.Equal((true, true), (context.StateManager.Find(first)!.InKeyIndex, context.StateManager.Find(second)!.InKeyIndex));
    }

    // Both rows of label 2 exchange their keys, so the one added has no free key.
    [Fact]
    public async Task A_join_entity_added_where_an_exchange_puts_another_is_refused()
    {
        await using var context = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(new ScriptedSource()));
        var label = new Rel.Label { Id = 2 };
        var first = new Rel.Article { Id = 7, Labels = { label } };
        var second = new Rel.Article { Id = 8, Labels = { label } };
        context.Add(first);
        context.Add(second);
        context.StateManager.DetectChanges();

        (first.Id, second.Id) = (8, 7);
        var extra = new Rel.ArticleLabel { ArticleId = 8, LabelId = 2 };
        Assert.Throws<InvalidOperationException>(() => context.Add(extra));
        Assert.Null(context.StateManager.Find(extra));
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        InternalEntry[] rows = [.. context.StateManager.Entries.Where(entry => entry.Entity is Rel.ArticleLabel)];
        Assert.Equal([7, 8], rows.Select(entry => ((Rel.ArticleLabel)entry.Entity).ArticleId).Order());
        Assert.All(rows, entry => Assert.True(entry.InKeyIndex));
    }

    // The walk moves the order first, then fails on the profile, whose key cannot change.
    [Theory]
    [InlineData("waiting")]
    [InlineData("linked")]
    [InlineData("settled")]
    [InlineData("severed")]
    public async Task A_failed_walk_leaves_a_moved_dependent_as_it_was(string start)
    {
        await using var context = new StrictContext(Scripted.Options<StrictContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        var profile = new Rel.Profile { CustomerId = 1 };
        var settled = new Rel.Customer
        {
            Id = 1,
            Orders = { order },
            Profile = profile,
        };
        context.Attach(settled);
        var customer = new Rel.Customer { Id = start == "linked" ? 7 : 0 };
        if (start is "waiting" or "linked")
        {
            customer.Orders.Add(order);
            context.Add(customer);
        }
        else if (start == "severed")
        {
            settled.Orders.Remove(order);
        }
        context.StateManager.DetectChanges();
        InternalEntry entry = context.StateManager.Find(order)!;
        (EntityState State, ulong ToWrite) before = (entry.State, entry.ToWrite[0]);

        Assert.Throws<InvalidOperationException>(() => context.Add(new Rel.Customer { Orders = { order }, Profile = profile }));

        Assert.Equal(before, (entry.State, entry.ToWrite[0]));
        if (start == "severed")
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
            return;
        }
        if (start != "settled")
            customer.Id = 8;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(start == "settled" ? 1 : 8, order.CustomerId);
        Assert.Same(start == "settled" ? settled : customer, order.Customer);
    }

    // The shop, whose severed orders are not deleted but fail the save.
    public sealed class StrictContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Rel.ShopContext.Configure(modelBuilder, Options);
            modelBuilder
                .Entity<Rel.Customer>()
                .HasMany(customer => customer.Orders)
                .WithOne(order => order.Customer)
                .HasForeignKey(order => order.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    // The last customer's duplicate order fails the detection after it applied the order's move.
    [Theory]
    [InlineData("reference")]
    [InlineData("collection")]
    public async Task A_move_taken_back_after_a_refused_detection_is_not_saved(string side)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        var first = new Rel.Customer { Id = 1, Orders = { order } };
        var second = new Rel.Customer { Id = 2 };
        var third = new Rel.Customer { Id = 3 };
        context.Attach(first);
        context.Attach(second);
        context.Attach(third);

        if (side == "reference")
            order.Customer = second;
        else
            second.Orders.Add(order);
        var duplicate = new Rel.Order { Id = 10 };
        third.Orders.Add(duplicate);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        third.Orders.Remove(duplicate);
        second.Orders.Remove(order);
        order.Customer = first;
        context.StateManager.DetectChanges();

        Assert.Equal(1, order.CustomerId);
        Assert.Same(first, order.Customer);
        Assert.Same(order, Assert.Single(first.Orders));
        Assert.Empty(second.Orders);
    }

    [Fact]
    public async Task A_tag_taken_back_after_a_refused_detection_leaves_no_join_row()
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var tag = new Rel.Tag { Id = 1 };
        var first = new Rel.Post { Id = 7 };
        var second = new Rel.Post { Id = 8 };
        context.Attach(tag);
        context.Attach(first);
        context.Attach(second);

        first.Tags.Add(tag);
        var duplicate = new Rel.Tag { Id = 1 };
        second.Tags.Add(duplicate);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        first.Tags.Remove(tag);
        second.Tags.Remove(duplicate);
        context.StateManager.DetectChanges();

        Assert.Empty(JoinRows(context));
    }

    [Fact]
    public async Task A_label_removed_from_a_copied_article_leaves_no_join_row()
    {
        await using var context = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(new ScriptedSource()));
        var label = new Rel.Label { Id = 1 };
        var article = new Rel.Article { Id = 7, Labels = { label } };
        context.Attach(article);
        var row = (Rel.ArticleLabel)context.StateManager.Entries.Single(entry => entry.Entity is Rel.ArticleLabel).Entity;

        context.Entry(article).State = EntityState.Added;
        context.Entry(row).State = EntityState.Added;
        article.Id = 9;
        article.Labels.Remove(label);
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.DoesNotContain(context.StateManager.Entries, entry => entry.Entity is Rel.ArticleLabel);
    }

    [Fact]
    public async Task Removing_a_copied_customer_takes_its_orders()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 7 };
        var customer = new Rel.Customer { Id = 7, Orders = { order } };
        context.Attach(customer);

        context.Entry(customer).State = EntityState.Added;
        context.Entry(order).State = EntityState.Added;
        customer.Id = 9;
        context.Remove(customer);

        Assert.Equal(EntityState.Detached, context.Entry(order).State);
    }

    [Fact]
    public async Task A_key_an_added_customer_left_is_not_its_own_any_more()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        var fresh = new Rel.Customer { Id = 7 };
        context.Attach(new Rel.Customer { Id = 1, Orders = { order } });
        context.Add(fresh);

        fresh.Id = 9;
        order.CustomerId = 7;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(7, order.CustomerId);
        Assert.Null(order.Customer);
        Assert.Empty(fresh.Orders);
    }

    [Fact]
    public async Task An_order_given_a_customers_new_key_follows_it_from_the_save_on()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        var customer = new Rel.Customer { Id = 7 };
        context.Attach(order);
        context.Add(customer);

        customer.Id = 9;
        order.CustomerId = 9;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();
        Assert.Same(customer, order.Customer);
        customer.Id = 10;
        context.StateManager.DetectChanges();

        Assert.Equal(10, order.CustomerId);
    }

    // "cleared": the customer had a key, lost it and got a refused one; else the refused key is its first.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_order_added_under_a_refused_key_follows_its_customer(bool cleared)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var early = new Rel.Order { Id = 10 };
        var late = new Rel.Order { Id = 11 };
        var customer = new Rel.Customer { Id = cleared ? 7 : 0, Orders = { early } };
        context.Attach(new Rel.Customer { Id = 5 });
        context.Add(customer);
        context.StateManager.DetectChanges();
        customer.Id = 0;
        context.StateManager.DetectChanges();

        customer.Id = 5;
        customer.Orders.Add(late);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        customer.Id = 6;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal((6, 6), (early.CustomerId, late.CustomerId));
        Assert.Same(customer, late.Customer);
    }

    [Theory]
    [InlineData("Remove")]
    [InlineData("=Detached")]
    public async Task Removing_the_entity_of_a_refused_key_takes_only_its_own_dependents(string op)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var own = new Rel.Order { Id = 10 };
        var others = new Rel.Order { Id = 20, CustomerId = 8 };
        var first = new Rel.Customer { Id = 7, Orders = { own } };
        var second = new Rel.Customer { Id = 8, Orders = { others } };
        context.Add(first);
        context.Attach(second);
        context.StateManager.DetectChanges();

        first.Id = 8;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        if (op == "Remove")
            context.Remove(first);
        else
            context.Entry(first).State = EntityState.Detached;

        Assert.Equal(EntityState.Unchanged, context.Entry(others).State);
        Assert.Same(second, others.Customer);
        Assert.Same(others, Assert.Single(second.Orders));
        Assert.Equal(EntityState.Detached, context.Entry(own).State);
    }

    [Fact]
    public async Task A_customer_and_its_order_given_one_new_key_stay_connected()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10 };
        var customer = new Rel.Customer { Id = 7, Orders = { order } };
        context.Add(customer);
        context.StateManager.DetectChanges();

        customer.Id = 8;
        order.CustomerId = 8;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(8, order.CustomerId);
        Assert.Same(customer, order.Customer);
        Assert.Same(order, Assert.Single(customer.Orders));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dependents_wait_out_a_null_key(bool settled)
    {
        await using var context = new CodeContext(Scripted.Options<CodeContext>(new ScriptedSource()));
        var book = new Book { Id = 1, ShelfCode = "z" };
        if (settled)
            context.Attach(book);
        var shelf = new Shelf { Code = "a", Books = { book } };
        context.Add(shelf);
        context.StateManager.DetectChanges();
        Assert.Equal("a", book.ShelfCode);

        shelf.Code = null!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        shelf.Code = "b";
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal("b", book.ShelfCode);
        Assert.Same(shelf, book.Shelf);
        Assert.Equal(settled ? EntityState.Modified : EntityState.Added, context.Entry(book).State);
    }

    public sealed class Shelf
    {
        public string Code { get; set; } = "";

        public ICollection<Book> Books { get; set; } = new List<Book>();
    }

    public sealed class Book
    {
        public int Id { get; set; }

        public string ShelfCode { get; set; } = "";

        public Shelf Shelf { get; set; } = null!;
    }

    public sealed class CodeContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Shelf>().HasKey(shelf => shelf.Code);
            modelBuilder.Entity<Book>();
            modelBuilder
                .Entity<Shelf>()
                .HasMany(shelf => shelf.Books)
                .WithOne(book => book.Shelf)
                .HasForeignKey(book => book.ShelfCode);
        }
    }

    private static string[] JoinRows(Rel.BlogContext context) =>
        [
            .. context
                .StateManager.Entries.Where(entry => entry.EntityType.Name.Contains("PostTag", StringComparison.Ordinal))
                .Select(entry => context.StateManager.TrackerOf(entry.EntityType).GetCompositeKey(entry).ToInvariantText())
                .Order(StringComparer.Ordinal),
        ];

    [Fact]
    public async Task A_changed_key_passes_through_a_dependents_own_key()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var line = new Rel.Line { LineNo = 1 };
        var order = new Rel.Order
        {
            Id = 7,
            CustomerId = 1,
            Lines = { line },
        };
        context.Add(order);
        context.StateManager.DetectChanges();

        order.Id = 8;
        context.StateManager.DetectChanges();
        context.StateManager.PrepareAddedKeys();

        Assert.Equal(8, line.OrderId);
        Assert.Equal(Key(8, 1), context.StateManager.Find(line)!.IndexedCompositeKey);
    }

    [Theory]
    [InlineData("Attach")]
    [InlineData("=Unchanged")]
    [InlineData("=Modified")]
    public async Task A_waiting_entry_settles_once_its_principals_key_is_assigned(string op)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order();
        var line = new Rel.Line { LineNo = 1, Order = order };
        context.Add(order);
        context.Add(line);
        Assert.Throws<InvalidOperationException>(() => Apply(context, line, op));
        Assert.Equal(EntityState.Added, context.StateManager.Find(line)!.State);

        order.Id = 7;
        Apply(context, line, op);

        Assert.Equal(7, line.OrderId);
        InternalEntry entry = context.StateManager.Find(line)!;
        Assert.Equal((op == "=Modified" ? EntityState.Modified : EntityState.Unchanged, true), (entry.State, entry.InKeyIndex));
        Assert.Same(order, line.Order);
        Assert.Same(line, Assert.Single(order.Lines));
    }

    public static TheoryData<bool, string, EntityState, string> TrackedChanges()
    {
        TheoryData<bool, string, EntityState, string> cases = [];
        foreach (bool required in new[] { false, true })
        {
            foreach (string change in new[] { "reference", "collection", "key", "reference null", "collection removal" })
            {
                foreach (EntityState start in new[] { EntityState.Unchanged, EntityState.Modified })
                {
                    cases.Add(required, change, start, "Update");
                    cases.Add(required, change, start, "=Modified");
                    if (change != "key")
                        cases.Add(required, change, start, "Attach");
                }
                cases.Add(required, change, EntityState.Added, "Add");
                cases.Add(required, change, EntityState.Added, "Update");
                cases.Add(required, change, EntityState.Added, "=Added");
            }
        }
        return cases;
    }

    // The dependent 10 of principal 1 moves to principal 2, or leaves its principal, and a state change follows before any
    // detection: the change is still there for the save, which writes it, and both sides agree afterwards.
    [Theory]
    [MemberData(nameof(TrackedChanges))]
    public async Task A_state_change_keeps_a_pending_relationship_change(
        bool required,
        string change,
        EntityState start,
        string op
    )
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using DbContext context = required
            ? new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source))
            : new Rel.TreeContext(Scripted.Options<Rel.TreeContext>(source));
        IFamily family = required ? new Shop() : new Tree();
        family.Track(context, start);
        bool leaves = change is "reference null" or "collection removal";

        family.Change(change);
        family.Apply(context, op);
        int written = await context.SaveChangesAsync();

        Assert.False(family.FirstHoldsChild);
        Assert.Equal(!leaves, family.SecondHoldsChild);
        Assert.Equal(leaves ? null : 2, family.ParentId);
        bool added = start == EntityState.Added;
        if (leaves && required && added)
        {
            Assert.Equal((0, 0), (written, source.RoundTrips));
            return;
        }
        Assert.Equal(1, written);
        string sql = Assert.Single(source.Sent[0]);
        Assert.StartsWith(
            leaves && required ? "DELETE"
                : added ? "INSERT"
                : "UPDATE",
            sql,
            StringComparison.Ordinal
        );
        if (!(leaves && required))
            Assert.Contains((ScalarKind.Int32, (object?)(leaves ? null : 2)), source.Parameters[0]);
        Assert.Equal(leaves && required ? EntityState.Detached : EntityState.Unchanged, family.State(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Attach_takes_a_changed_key_as_the_rows(bool required)
    {
        var source = new ScriptedSource();
        await using DbContext context = required
            ? new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source))
            : new Rel.TreeContext(Scripted.Options<Rel.TreeContext>(source));
        IFamily family = required ? new Shop() : new Tree();
        family.Track(context, EntityState.Modified);

        family.Change("key");
        family.Apply(context, "Attach");

        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal((2, false, true), (family.ParentId, family.FirstHoldsChild, family.SecondHoldsChild));
    }

    [Fact]
    public async Task A_refused_connection_restores_the_tracked_entry()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 7 };
        context.Attach(order);
        var customer = new Rel.Customer { Orders = new ReadOnlyCollection<Rel.Order>([]) };
        context.Add(customer);
        InternalEntry entry = context.StateManager.Find(customer)!;

        customer.Id = 7;
        foreach (string op in new[] { "Add", "Attach", "=Modified" })
        {
            Assert.Throws<InvalidOperationException>(() => Apply(context, customer, op));

            Assert.Equal((EntityState.Added, false), (entry.State, entry.InKeyIndex));
            Assert.Null(entry.Snapshot);
            Assert.Equal(0UL, entry.ToWrite[0]);
            Assert.Null(order.Customer);
        }
        customer.Orders = [];
        context.Add(customer);

        Assert.True(entry.InKeyIndex);
        Assert.Same(customer, order.Customer);
        Assert.Same(order, Assert.Single(customer.Orders));
    }

    [Fact]
    public async Task A_refused_entry_gets_the_key_it_held_back()
    {
        await using var context = new RegionContext(Scripted.Options<RegionContext>(new ScriptedSource()));
        var left = new Left { Region = 1, Id = 5 };
        var right = new Right { Region = 2, Id = 6 };
        context.Attach(left);
        context.Attach(right);
        context.Attach(new Both { Id = 3 });
        var refused = new Both
        {
            Id = 3,
            Region = 9,
            Left = left,
            Right = right,
        };

        Assert.Throws<InvalidOperationException>(() => context.Add(refused));

        Assert.Equal((9, 0, 0), (refused.Region, refused.LeftId, refused.RightId));
    }

    [Fact]
    public async Task A_refused_snapshot_puts_a_copied_key_back()
    {
        await using var context = new RegionContext(Scripted.Options<RegionContext>(new ScriptedSource()));
        var left = new Left { Region = 1, Id = 5 };
        context.Attach(left);
        var refused = new Both
        {
            Id = 3,
            Region = 9,
            Left = left,
            Kind = (RegionKind)7,
        };

        Assert.Throws<InvalidOperationException>(() => context.Attach(refused));

        Assert.Equal((9, 0), (refused.Region, refused.LeftId));
        Assert.Null(context.StateManager.Find(refused));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_deleted_entity_leaves_its_principals(bool dependentsFirst)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1), new StatementResult(1)), ScriptStep.Ok());
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        var kept = new Rel.Order { Id = 11, CustomerId = 1 };
        var passport = new Rel.Passport { Id = 20, CustomerId = 1 };
        var customer = new Rel.Customer { Id = 1 };
        foreach (
            object entity in dependentsFirst ? (object[])[order, kept, passport, customer] : [customer, order, kept, passport]
        )
            context.StateManager.Track(TypeOf(context, entity), entity, TrackOperation.Attach);

        context.Remove(order);
        context.Remove(passport);
        Assert.Equal(2, await context.SaveChangesAsync());

        Assert.Same(kept, Assert.Single(customer.Orders));
        Assert.Null(customer.Passport);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(2, context.StateManager.Entries.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_deleted_graph_keeps_its_own_navigations(bool dependentsFirst)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1), new StatementResult(1)), ScriptStep.Ok());
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        var customer = new Rel.Customer { Id = 1 };
        foreach (object entity in dependentsFirst ? (object[])[order, customer] : [customer, order])
            context.StateManager.Track(TypeOf(context, entity), entity, TrackOperation.Attach);

        context.Remove(customer);
        Assert.Equal(2, await context.SaveChangesAsync());

        Assert.Empty(context.StateManager.Entries);
        Assert.Same(order, Assert.Single(customer.Orders));
        Assert.Same(customer, order.Customer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_deleted_entity_leaves_both_ends_of_its_joins(bool tagFirst)
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1), new StatementResult(1)), ScriptStep.Ok());
        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(source));
        var tag = new Rel.Tag { Id = 2 };
        var post = new Rel.Post { Id = 1 };
        if (tagFirst)
            blog.Attach(tag);
        post.Tags.Add(tag);
        blog.Attach(post);
        Assert.Same(post, Assert.Single(tag.Posts));

        blog.Remove(post);
        Assert.Equal(2, await blog.SaveChangesAsync());

        Assert.Empty(tag.Posts);
        Assert.Same(tag, Assert.Single(blog.StateManager.Entries).Entity);
        Assert.Equal(0, await blog.SaveChangesAsync());

        var rows = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var tagged = new Rel.TaggedContext(Scripted.Options<Rel.TaggedContext>(rows));
        var label = new Rel.Label { Id = 5 };
        var article = new Rel.Article { Id = 4, Labels = [label] };
        tagged.Attach(article);
        var link = (Rel.ArticleLabel)Assert.Single(tagged.StateManager.Entries, e => e.Entity is Rel.ArticleLabel).Entity;

        tagged.Remove(link);
        Assert.Equal(1, await tagged.SaveChangesAsync());

        Assert.Empty(article.Labels);
        Assert.Empty(label.Articles);
        Assert.Equal(0, await tagged.SaveChangesAsync());
    }

    [Theory]
    [InlineData("Remove")]
    [InlineData("=Deleted")]
    [InlineData("=Detached")]
    public async Task A_removed_added_entity_leaves_its_principals(string op)
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var customer = new Rel.Customer { Id = 1 };
        context.Attach(customer);
        var pending = new Rel.Customer();
        context.Add(pending);
        foreach (Rel.Customer principal in new[] { customer, pending })
        {
            var order = new Rel.Order { Customer = principal };
            var passport = new Rel.Passport { Customer = principal };
            context.Add(order);
            context.Add(passport);
            Assert.Same(order, Assert.Single(principal.Orders));

            Apply(context, order, op);
            Apply(context, passport, op);

            Assert.Empty(principal.Orders);
            Assert.Null(principal.Passport);
            Assert.Same(principal, order.Customer);
        }
        context.StateManager.DetectChanges();
        Assert.Equal(2, context.StateManager.Entries.Count);

        await using var blog = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        var tag = new Rel.Tag { Id = 2 };
        blog.Attach(tag);
        foreach (int id in new[] { 0, 1 })
        {
            var post = new Rel.Post { Id = id, Tags = [tag] };
            // The fix-up fills the other side of a join only once both keys are known.
            if (id == 0)
                tag.Posts.Add(post);
            blog.Add(post);
            Assert.Same(post, Assert.Single(tag.Posts));

            Apply(blog, post, op);

            Assert.Empty(tag.Posts);
            Assert.Same(tag, Assert.Single(post.Tags));
            Assert.Same(tag, Assert.Single(blog.StateManager.Entries).Entity);
        }
        blog.StateManager.DetectChanges();
        Assert.Single(blog.StateManager.Entries);
    }

    [Fact]
    public async Task A_pending_delete_does_not_come_back()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(order);
        context.Remove(order);
        var customer = new Rel.Customer { Id = 1 };

        context.Attach(customer);

        Assert.Empty(customer.Orders);
        Assert.Null(order.Customer);

        await using var oneWay = new OneWayContext(Scripted.Options<OneWayContext>(new ScriptedSource()));
        var leaf = new Leaf { Id = 10 };
        var branch = new Branch { Id = 1, Leaves = [leaf] };
        oneWay.Attach(branch);
        branch.Leaves.Remove(leaf);

        oneWay.Remove(leaf);

        Assert.Empty(branch.Leaves);
        oneWay.StateManager.DetectChanges();
        Assert.Empty(branch.Leaves);
        Assert.Equal(EntityState.Deleted, oneWay.Entry(leaf).State);
    }

    [Fact]
    public async Task A_read_only_collection_does_not_stop_a_saved_delete()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        var order = new Rel.Order { Id = 10 };
        var customer = new Rel.Customer { Id = 1, Orders = [order] };
        context.Attach(customer);
        customer.Orders = new ReadOnlyCollection<Rel.Order>([order]);

        context.Remove(order);
        Assert.Equal(1, await context.SaveChangesAsync());

        Assert.Equal(EntityState.Detached, context.Entry(order).State);
        Assert.Equal(0, await context.SaveChangesAsync());
    }

    private static void Apply<TEntity>(DbContext context, TEntity entity, string op)
        where TEntity : class
    {
        switch (op)
        {
            case "Add":
                context.Add(entity);
                break;
            case "Attach":
                context.Attach(entity);
                break;
            case "Update":
                context.Update(entity);
                break;
            case "Remove":
                context.Remove(entity);
                break;
            default:
                context.Entry(entity).State = Enum.Parse<EntityState>(op[1..]);
                break;
        }
    }

    private static CompositeKey Key(int orderId, int lineNo) => new([ScalarValue.From(orderId), ScalarValue.From(lineNo)]);

    private static List<Rel.Customer> AttachAll(Rel.ShopContext context, List<Rel.Customer> customers)
    {
        foreach (Rel.Customer customer in customers)
            context.Attach(customer);
        return customers;
    }

    private static List<Rel.Order> AttachAll(Rel.ShopContext context, List<Rel.Order> orders)
    {
        foreach (Rel.Order order in orders)
            context.Attach(order);
        return orders;
    }

    private static List<Rel.Customer> CustomersOf(object?[][] rows) =>
        [.. rows.Select(row => new Rel.Customer { Id = (int)row[0]!, Name = (string)row[1]! })];

    private static List<Rel.Order> OrdersOf(object?[][] rows) =>
        [
            .. rows.Select(row => new Rel.Order
            {
                Id = (int)row[0]!,
                CustomerId = (int)row[1]!,
                PlacedOn = (DateTimeOffset)row[2]!,
                Total = (decimal)row[3]!,
            }),
        ];

    private static RuntimeEntityType TypeOf(DbContext context, object entity) =>
        context.GetModel().FindEntityType(entity.GetType())!;

    /// <summary>Principals 1 and 2 and a dependent 10 of the first, of an optional or a required relationship.</summary>
    private interface IFamily
    {
        int? ParentId { get; }

        bool FirstHoldsChild { get; }

        bool SecondHoldsChild { get; }

        void Track(DbContext context, EntityState start);

        void Change(string change);

        void Apply(DbContext context, string op);

        EntityState State(DbContext context);
    }

    private sealed class Tree : IFamily
    {
        private readonly Rel.Folder first = new() { Id = 1 };
        private readonly Rel.Folder second = new() { Id = 2 };
        private readonly Rel.Folder child = new() { Id = 10, ParentId = 1 };

        public int? ParentId =>
            child.ParentId is { } id && child.Parent?.Id == id ? id
            : child.Parent is null ? child.ParentId
            : -1;

        public bool FirstHoldsChild => first.Children.Contains(child) || child.Parent == first;

        public bool SecondHoldsChild => second.Children.Contains(child) && child.Parent == second;

        public void Track(DbContext context, EntityState start)
        {
            context.Attach(first);
            context.Attach(second);
            context.Entry(child).State = start;
            Assert.Same(first, child.Parent);
        }

        public void Change(string change)
        {
            switch (change)
            {
                case "reference":
                    child.Parent = second;
                    break;
                case "collection":
                    first.Children.Remove(child);
                    second.Children.Add(child);
                    break;
                case "key":
                    child.ParentId = 2;
                    break;
                case "reference null":
                    child.Parent = null;
                    break;
                default:
                    first.Children.Remove(child);
                    break;
            }
        }

        public void Apply(DbContext context, string op) => FixupTests.Apply(context, child, op);

        public EntityState State(DbContext context) => context.Entry(child).State;
    }

    private sealed class Shop : IFamily
    {
        private readonly Rel.Customer first = new() { Id = 1 };
        private readonly Rel.Customer second = new() { Id = 2 };
        private readonly Rel.Order child = new()
        {
            Id = 10,
            CustomerId = 1,
            PlacedOn = Placed,
        };

        // A deleted orphan keeps its key, so a lost reference counts as no parent.
        public int? ParentId =>
            child.Customer is null ? null
            : child.Customer.Id == child.CustomerId ? child.CustomerId
            : -1;

        public bool FirstHoldsChild => first.Orders.Contains(child) || child.Customer == first;

        public bool SecondHoldsChild => second.Orders.Contains(child) && child.Customer == second;

        public void Track(DbContext context, EntityState start)
        {
            context.Attach(first);
            context.Attach(second);
            context.Entry(child).State = start;
            Assert.Same(first, child.Customer);
        }

        public void Change(string change)
        {
            switch (change)
            {
                case "reference":
                    child.Customer = second;
                    break;
                case "collection":
                    first.Orders.Remove(child);
                    second.Orders.Add(child);
                    break;
                case "key":
                    child.CustomerId = 2;
                    break;
                case "reference null":
                    child.Customer = null!;
                    break;
                default:
                    first.Orders.Remove(child);
                    break;
            }
        }

        public void Apply(DbContext context, string op) => FixupTests.Apply(context, child, op);

        public EntityState State(DbContext context) => context.Entry(child).State;
    }

    public sealed class Branch
    {
        public int Id { get; set; }

        public List<Leaf> Leaves { get; set; } = [];
    }

    public sealed class Leaf
    {
        public int Id { get; set; }

        public int? BranchId { get; set; }
    }

    /// <summary>A collection whose dependents have no navigation back.</summary>
    public sealed class OneWayContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Branch>().HasMany(b => b.Leaves).WithOne().HasForeignKey(l => l.BranchId);
            modelBuilder.Entity<Leaf>();
        }
    }

    public sealed class Left
    {
        public int Region { get; set; }

        public int Id { get; set; }
    }

    public sealed class Right
    {
        public int Region { get; set; }

        public int Id { get; set; }
    }

    public enum RegionKind
    {
        None,
    }

    public sealed class Both
    {
        public int Id { get; set; }

        public int Region { get; set; }

        public int LeftId { get; set; }

        public int RightId { get; set; }

        public RegionKind Kind { get; set; }

        public Left? Left { get; set; }

        public Right? Right { get; set; }
    }

    /// <summary>Two composite foreign keys that share the column <c>Region</c>.</summary>
    public sealed class RegionContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Left>().HasKey(nameof(FixupTests.Left.Region), nameof(FixupTests.Left.Id));
            modelBuilder.Entity<Right>().HasKey(nameof(FixupTests.Right.Region), nameof(FixupTests.Right.Id));
            modelBuilder.Entity<Both>().Property(b => b.Kind).HasConversion<string>();
            modelBuilder.Entity<Both>().HasOne(b => b.Left).WithMany().HasForeignKey(nameof(Both.Region), nameof(Both.LeftId));
            modelBuilder.Entity<Both>().HasOne(b => b.Right).WithMany().HasForeignKey(nameof(Both.Region), nameof(Both.RightId));
        }
    }
}
