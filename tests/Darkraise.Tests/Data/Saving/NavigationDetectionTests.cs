using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class NavigationDetectionTests
{
    private static readonly DateTimeOffset Placed = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

    private const string UpdateOrder = "UPDATE \"Order\" SET \"CustomerId\" = $1 WHERE \"Id\" = $2";

    [Theory]
    [InlineData("reference")]
    [InlineData("foreign key")]
    [InlineData("collection add")]
    [InlineData("optional removal")]
    [InlineData("new principal")]
    public async Task Each_navigation_change_is_reflected(string change)
    {
        switch (change)
        {
            case "reference":
            case "foreign key":
            {
                var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
                await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
                (Rel.Customer first, Rel.Customer second, Rel.Order order) = Moved(context);

                if (change == "reference")
                    order.Customer = second;
                else
                    order.CustomerId = 2;
                context.StateManager.DetectChanges();

                Assert.Equal(2, order.CustomerId);
                Assert.Same(second, order.Customer);
                Assert.Empty(first.Orders);
                Assert.Same(order, Assert.Single(second.Orders));
                Assert.Equal(EntityState.Modified, context.Entry(order).State);
                Assert.Equal(EntityState.Unchanged, context.Entry(first).State);
                Assert.Equal(EntityState.Unchanged, context.Entry(second).State);

                Assert.Equal(1, await context.SaveChangesAsync());
                Assert.Equal([UpdateOrder], source.Sent[0]);
                Assert.Equal([(ScalarKind.Int32, (object?)2), (ScalarKind.Int32, 10)], source.Parameters[0]);
                break;
            }
            case "collection add":
            {
                var source = new ScriptedSource(
                    ScriptStep.Rows(
                        new StatementResult(
                            1,
                            [
                                [11],
                            ]
                        )
                    )
                );
                await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
                var customer = new Rel.Customer { Id = 1 };
                context.Attach(customer);
                var order = new Rel.Order { PlacedOn = Placed };

                customer.Orders.Add(order);
                context.StateManager.DetectChanges();

                Assert.Equal(EntityState.Added, context.Entry(order).State);
                Assert.Equal(1, order.CustomerId);
                Assert.Same(customer, order.Customer);
                Assert.Equal(EntityState.Unchanged, context.Entry(customer).State);

                Assert.Equal(1, await context.SaveChangesAsync());
                Assert.StartsWith("INSERT INTO \"Order\"", Assert.Single(source.Sent[0]), StringComparison.Ordinal);
                Assert.Contains((ScalarKind.Int32, (object?)1), source.Parameters[0]);
                Assert.Equal(11, order.Id);
                break;
            }
            case "optional removal":
            {
                var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
                await using var context = new Rel.TreeContext(Scripted.Options<Rel.TreeContext>(source));
                var root = new Rel.Folder { Id = 1 };
                var child = new Rel.Folder { Id = 2, ParentId = 1 };
                context.Attach(root);
                context.Attach(child);
                Assert.Same(root, child.Parent);

                root.Children.Remove(child);
                context.StateManager.DetectChanges();

                Assert.Null(child.ParentId);
                Assert.Null(child.Parent);
                Assert.Empty(root.Children);
                Assert.Equal(EntityState.Modified, context.Entry(child).State);
                Assert.Equal(EntityState.Unchanged, context.Entry(root).State);

                Assert.Equal(1, await context.SaveChangesAsync());
                Assert.Equal(["UPDATE \"Folder\" SET \"ParentId\" = $1 WHERE \"Id\" = $2"], source.Sent[0]);
                Assert.Equal([(ScalarKind.Int32, (object?)null), (ScalarKind.Int32, 2)], source.Parameters[0]);
                break;
            }
            default:
            {
                // The provider-neutral path: the customer's insert alone, then the order's update with its read-back key.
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

                Assert.Equal(EntityState.Added, context.Entry(fresh).State);
                Assert.Equal(EntityState.Modified, context.Entry(order).State);
                Assert.Same(fresh, order.Customer);
                Assert.Same(order, Assert.Single(fresh.Orders));
                Assert.Empty(first.Orders);

                Assert.Equal(2, await context.SaveChangesAsync());
                Assert.Equal("BEGIN", source.Sent[0][0]);
                Assert.StartsWith("INSERT INTO \"Customer\"", Assert.Single(source.Sent[0].Skip(1)), StringComparison.Ordinal);
                Assert.Equal([UpdateOrder], source.Sent[1]);
                Assert.Equal([(ScalarKind.Int32, (object?)5), (ScalarKind.Int32, 10)], source.Parameters[1]);
                Assert.Equal(["COMMIT"], source.Sent[2]);
                Assert.Equal((5, 5), (fresh.Id, order.CustomerId));
                Assert.Equal(EntityState.Unchanged, context.Entry(fresh).State);
                Assert.Equal(EntityState.Unchanged, context.Entry(order).State);
                break;
            }
        }
    }

    [Fact]
    public async Task Navigation_wins_when_both_changed()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var a = new Rel.Customer { Id = 1 };
        var b = new Rel.Customer { Id = 2 };
        var c = new Rel.Customer { Id = 3 };
        var order = new Rel.Order { Id = 10, CustomerId = 3 };
        context.Attach(a);
        context.Attach(b);
        context.Attach(c);
        context.Attach(order);

        order.Customer = b;
        order.CustomerId = a.Id;
        context.StateManager.DetectChanges();

        Assert.Equal(2, order.CustomerId);
        Assert.Same(b, order.Customer);
        Assert.Same(order, Assert.Single(b.Orders));
        Assert.Empty(a.Orders);
        Assert.Empty(c.Orders);
    }

    [Fact]
    public async Task Discovered_entity_with_generated_key_set()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var customer = new Rel.Customer { Id = 1 };
        var tracked = new Rel.Order { Id = 9, CustomerId = 1 };
        context.Attach(customer);
        context.Attach(tracked);
        var known = new Rel.Order { Id = 12, PlacedOn = Placed };
        var fresh = new Rel.Order { PlacedOn = Placed };
        var line = new Rel.Line { LineNo = 3 };

        customer.Orders.Add(known);
        customer.Orders.Add(fresh);
        tracked.Lines.Add(line);
        context.StateManager.DetectChanges();

        Assert.Equal(EntityState.Modified, context.Entry(known).State);
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);
        Assert.Equal(EntityState.Added, context.Entry(line).State);
        Assert.Equal((1, 1), (known.CustomerId, fresh.CustomerId));
        Assert.Same(customer, known.Customer);
        Assert.Same(customer, fresh.Customer);
        Assert.Equal(9, line.OrderId);
        Assert.Same(tracked, line.Order);
        Assert.Equal(EntityState.Unchanged, context.Entry(customer).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(tracked).State);
    }

    [Fact]
    public async Task Skip_removal_deletes_the_join_row()
    {
        await using var context = new Rel.BlogContext(Scripted.Options<Rel.BlogContext>(new ScriptedSource()));
        Rel.Tag[] tags = [new() { Id = 2 }, new() { Id = 3 }];
        var post = new Rel.Post { Id = 1, Tags = [.. tags] };
        var other = new Rel.Tag { Id = 5 };
        context.Attach(post);
        context.Attach(other);
        InternalEntry[] before = RowsOf(context);
        Assert.Equal(2, before.Length);

        post.Tags.Remove(tags[0]);
        context.StateManager.DetectChanges();

        Assert.Equal(EntityState.Deleted, Assert.Single(before, row => Joins(row, 1, 2)).State);
        Assert.Equal(EntityState.Unchanged, Assert.Single(before, row => Joins(row, 1, 3)).State);
        Assert.Empty(tags[0].Posts);
        Assert.Same(post, Assert.Single(tags[1].Posts));

        var fresh = new Rel.Tag { Label = "new" };
        post.Tags.Add(other);
        post.Tags.Add(fresh);
        context.StateManager.DetectChanges();

        InternalEntry[] after = RowsOf(context);
        Assert.Equal(4, after.Length);
        Assert.Equal(EntityState.Added, Assert.Single(after, row => Joins(row, 1, 5)).State);
        InternalEntry pending = Assert.Single(after, row => !row.InKeyIndex);
        Assert.Equal(EntityState.Added, pending.State);
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);
        Assert.Same(post, Assert.Single(other.Posts));
        Assert.Same(post, Assert.Single(fresh.Posts));
        Assert.Equal(EntityState.Deleted, Assert.Single(after, row => Joins(row, 1, 2)).State);
    }

    // Customers 1 and 2 and order 10 of customer 1, attached.
    private static (Rel.Customer First, Rel.Customer Second, Rel.Order Order) Moved(DbContext context)
    {
        var first = new Rel.Customer { Id = 1 };
        var second = new Rel.Customer { Id = 2 };
        var order = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(first);
        context.Attach(second);
        context.Attach(order);
        Assert.Same(first, order.Customer);
        return (first, second, order);
    }

    private static InternalEntry[] RowsOf(DbContext context) =>
        [.. context.StateManager.Entries.Where(entry => entry.EntityType.DisplayName == "PostTag")];

    private static bool Joins(InternalEntry row, int post, int tag) =>
        ((JoinRow)row.Entity).Values is [var left, var right] && left == ScalarValue.From(post) && right == ScalarValue.From(tag);
}
