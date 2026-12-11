using System.Collections.ObjectModel;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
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
        InvalidOperationException changed = Assert.Throws<InvalidOperationException>(() => context.Set<Rel.Line>().Update(kept));
        Assert.StartsWith("Line.OrderId: a key property of a tracked entity changed", changed.Message, StringComparison.Ordinal);
        Assert.Equal(10, kept.OrderId);
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(kept)!.State);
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
}
