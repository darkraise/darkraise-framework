using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed partial class DeleteBehaviorTests
{
    private const string Severed =
        "The association between Customer and Order through Orders has been severed, and the relationship is required.";

    public static TheoryData<DeleteBehavior, bool> Cases()
    {
        var cases = new TheoryData<DeleteBehavior, bool>();
        foreach (DeleteBehavior behavior in Enum.GetValues<DeleteBehavior>())
        {
            cases.Add(behavior, false);
            if (behavior != DeleteBehavior.SetNull)
                cases.Add(behavior, true);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Remove_principal_by_behaviour(DeleteBehavior behavior, bool required)
    {
        var source = new ScriptedSource();
        await using DbContext context = Create(behavior, required, source);
        var first = new Order { Id = 10 };
        var second = new Order { Id = 11 };
        var customer = new Customer { Id = 1, Orders = [first, second] };
        context.Attach(customer);
        var fresh = new Order { Customer = customer };
        context.Add(fresh);
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);

        context.Remove(customer);

        Assert.Equal(EntityState.Deleted, context.Entry(customer).State);
        if (behavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade)
        {
            Assert.Equal(EntityState.Deleted, context.StateManager.Find(first)!.State);
            Assert.Equal(EntityState.Deleted, context.StateManager.Find(second)!.State);
            Assert.Null(context.StateManager.Find(fresh));
            return;
        }
        if (behavior == DeleteBehavior.ClientNoAction || required)
        {
            foreach (Order order in (Order[])[first, second])
            {
                Assert.Equal(EntityState.Unchanged, context.StateManager.Find(order)!.State);
                Assert.Equal(1, order.CustomerId);
                Assert.Same(customer, order.Customer);
            }
            Assert.Equal(EntityState.Added, context.StateManager.Find(fresh)!.State);
            Assert.Equal(3, customer.Orders.Count);
            if (behavior == DeleteBehavior.ClientNoAction)
            {
                // The one exception: the dependents are sent as tracked for the server's constraint to decide.
                source.Enqueue(
                    ScriptStep.Rows(
                        new StatementResult(
                            1,
                            [
                                [12],
                            ]
                        ),
                        new StatementResult(1)
                    ),
                    ScriptStep.Ok()
                );
                Assert.Equal(2, await context.SaveChangesAsync());
                Assert.Contains("DELETE FROM \"Customer\" WHERE \"Id\" = $1", source.Sent[0]);
                Assert.Equal(EntityState.Detached, context.Entry(customer).State);
                Assert.All((Order[])[first, second, fresh], order => Assert.Equal((1, null), (order.CustomerId, order.Customer)));
                return;
            }
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                context.SaveChangesAsync()
            );
            Assert.Equal(Severed, error.Message);
            Assert.Empty(source.Sent);
            Assert.Equal(EntityState.Deleted, context.StateManager.Find(customer)!.State);
            Assert.Equal(EntityState.Unchanged, context.StateManager.Find(first)!.State);
            return;
        }

        foreach (Order order in (Order[])[first, second])
        {
            Assert.Equal(EntityState.Modified, context.StateManager.Find(order)!.State);
            Assert.Null(order.CustomerId);
            Assert.Null(order.Customer);
        }
        Assert.Equal(EntityState.Added, context.StateManager.Find(fresh)!.State);
        Assert.Null(fresh.CustomerId);
        Assert.Null(fresh.Customer);
        Assert.Empty(customer.Orders);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Severing_by_behaviour(DeleteBehavior behavior, bool required)
    {
        var source = new ScriptedSource();
        await using DbContext context = Create(behavior, required, source);
        var first = new Order { Id = 10 };
        var second = new Order { Id = 11 };
        var customer = new Customer { Id = 1, Orders = [first, second] };
        context.Attach(customer);

        customer.Orders.Remove(first);
        context.StateManager.DetectChanges();

        Assert.Same(second, Assert.Single(customer.Orders));
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(second)!.State);
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(customer)!.State);
        Assert.Null(first.Customer);
        if (!required)
        {
            Assert.Equal(EntityState.Modified, context.StateManager.Find(first)!.State);
            Assert.Null(first.CustomerId);
            return;
        }
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(first)!.State);
        Assert.Equal(1, first.CustomerId);
        if (behavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade)
        {
            // The orphan is deleted by the save.
            source.Enqueue(ScriptStep.Rows(new StatementResult(1)));
            Assert.Equal(1, await context.SaveChangesAsync());
            Assert.StartsWith("DELETE", Assert.Single(Assert.Single(source.Sent)), StringComparison.Ordinal);
            Assert.Equal(EntityState.Detached, context.Entry(first).State);
            return;
        }
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Equal(Severed, error.Message);
        Assert.Empty(source.Sent);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Detach_added_principal_by_behaviour(DeleteBehavior behavior, bool required)
    {
        var source = new ScriptedSource();
        await using DbContext context = Create(behavior, required, source);
        var customer = new Customer();
        var fresh = new Order { Customer = customer };
        context.Add(fresh);

        context.Entry(customer).State = EntityState.Detached;

        Assert.Null(context.StateManager.Find(customer));
        if (behavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade)
        {
            Assert.Equal(0, await context.SaveChangesAsync());
            Assert.Empty(context.StateManager.Entries);
            return;
        }
        Assert.Null(fresh.Customer);
        Assert.Null(fresh.CustomerId);
        if (required && behavior != DeleteBehavior.ClientNoAction)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    context.SaveChangesAsync()
                );
                Assert.Equal(Severed, error.Message);
            }
            Assert.Empty(source.Sent);
            return;
        }
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [12],
                    ]
                )
            )
        );
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Contains((ScalarKind.Int32, (object?)null), source.Parameters[0]);
    }

    [Fact]
    public async Task Removed_untracked_graph_without_keys_leaves_nothing()
    {
        await using DbContext context = Create(DeleteBehavior.Cascade, required: true, new ScriptedSource());
        var customer = new Customer { Orders = [new Order(), new Order()] };

        context.Remove(customer);

        Assert.Empty(context.StateManager.Entries);
        Assert.Equal(0, await context.SaveChangesAsync());
    }

    [Fact]
    public async Task Severed_from_a_pending_principal_does_not_rejoin_the_old_one()
    {
        var source = new ScriptedSource();
        await using DbContext context = Create(DeleteBehavior.Restrict, required: true, source);
        var order = new Order { Id = 10 };
        var customer = new Customer { Id = 1, Orders = [order] };
        context.Attach(customer);
        order.Customer = new Customer();
        context.StateManager.DetectChanges();

        order.Customer = null;
        context.StateManager.DetectChanges();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Equal(Severed, error.Message);
        Assert.Null(order.Customer);
        Assert.Empty(source.Sent);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_null_foreign_key_severs(DeleteBehavior behavior, bool required)
    {
        foreach (bool navigationFirst in new[] { false, true })
        {
            var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)));
            await using DbContext context = Create(behavior, required, source);
            var order = new Order { Id = 10 };
            var customer = new Customer { Id = 1, Orders = [order] };
            context.Attach(customer);

            if (navigationFirst)
            {
                order.Customer = null;
                _ = context.Entry(order).State;
            }
            order.CustomerId = null;

            if (required && behavior is not (DeleteBehavior.Cascade or DeleteBehavior.ClientCascade))
            {
                InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    context.SaveChangesAsync()
                );
                Assert.Equal(Severed, error.Message);
                Assert.Empty(source.Sent);

                order.CustomerId = 1;
                _ = context.Entry(order).State;
                Assert.Same(customer, order.Customer);
                context.StateManager.Deletes.CheckBeforeSave(context.StateManager.Pending());
                continue;
            }
            Assert.Equal(1, await context.SaveChangesAsync());
            Assert.StartsWith(required ? "DELETE" : "UPDATE", Assert.Single(source.Sent[0]), StringComparison.Ordinal);
            Assert.Empty(customer.Orders);
            Assert.Null(order.Customer);
        }
    }

    [Fact]
    public async Task Severed_required_fails_before_io()
    {
        var source = new ScriptedSource();
        await using DbContext context = Create(DeleteBehavior.ClientSetNull, required: true, source);
        var order = new Order { Id = 10 };
        var customer = new Customer { Id = 1, Orders = [order] };
        context.Attach(customer);
        customer.Orders.Remove(order);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        Assert.Equal(Severed, error.Message);
        Assert.Empty(source.Sent);
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(order)!.State);
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(customer)!.State);
        Assert.Equal(1, order.CustomerId);
        Assert.Null(order.Customer);
        Assert.Empty(customer.Orders);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());

        // Taking the principal back ends the severing: the order holds the same key, so nothing is left to write.
        customer.Orders.Add(order);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Same(customer, order.Customer);
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task Cascade_marks_dependents_deleted()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var line = new Rel.Line { LineNo = 1 };
        var first = new Rel.Order { Id = 10, Lines = [line] };
        var second = new Rel.Order { Id = 11 };
        var customer = new Rel.Customer { Id = 1, Orders = [first, second] };
        context.Attach(customer);
        var fresh = new Rel.Line { LineNo = 2 };
        second.Lines.Add(fresh);
        context.StateManager.DetectChanges();
        Assert.Equal(EntityState.Added, context.Entry(fresh).State);

        context.Remove(customer);

        Assert.Equal(EntityState.Deleted, context.StateManager.Find(customer)!.State);
        Assert.Equal(EntityState.Deleted, context.StateManager.Find(first)!.State);
        Assert.Equal(EntityState.Deleted, context.StateManager.Find(second)!.State);
        Assert.Equal(EntityState.Deleted, context.StateManager.Find(line)!.State);
        Assert.Null(context.StateManager.Find(fresh));
        context.StateManager.Deletes.CheckBeforeSave(context.StateManager.Pending());
    }

    [Fact]
    public async Task Messages_hold_no_values()
    {
        var source = new ScriptedSource();
        await using DbContext context = Create(DeleteBehavior.Restrict, required: true, source);
        var severed = new Order { Id = 4711 };
        var kept = new Order { Id = 4712 };
        var customer = new Customer { Id = 4713, Orders = [severed, kept] };
        context.Attach(customer);

        customer.Orders.Remove(severed);
        InvalidOperationException bySevering = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.SaveChangesAsync()
        );
        customer.Orders.Add(severed);
        context.Remove(customer);
        InvalidOperationException byDeletion = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.SaveChangesAsync()
        );

        foreach (InvalidOperationException error in (InvalidOperationException[])[bySevering, byDeletion])
        {
            Assert.Equal(Severed, error.Message);
            Assert.DoesNotContain("4711", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("4712", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("4713", error.Message, StringComparison.Ordinal);
        }
        Assert.Empty(source.Sent);
    }

    [Fact]
    public async Task Failed_walk_leaves_no_deletion()
    {
        await using var context = new SeatContext(Scripted.Options<SeatContext>(new ScriptedSource()));
        var person = new Person { Id = 1 };
        var seat = new Seat { Id = 1, Person = person };
        person.Seat = seat;
        context.Attach(person);
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(seat)!.State);

        // The new seat displaces the tracked one (a required Cascade orphan), then its two marks conflict.
        var replacement = new Seat
        {
            Id = 2,
            Person = person,
            Marks = [new Mark { Id = 5 }, new Mark { Id = 5 }],
        };
        Assert.Throws<InvalidOperationException>(() => context.Attach(replacement));

        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(seat)!.State);
        Assert.Same(seat, person.Seat);
        Assert.Same(person, seat.Person);
        Assert.Null(context.StateManager.Find(replacement));
    }

    [Fact]
    public async Task Failed_remove_walk_cascades_nothing()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var tracked = new Rel.Order { Id = 10, CustomerId = 1 };
        context.Attach(tracked);

        // The walk attaches the customer's graph before the customer takes Remove: its two new orders conflict on their
        // key first, so the cascade to the tracked order must never run.
        var customer = new Rel.Customer
        {
            Id = 1,
            Orders = [new Rel.Order { Id = 20, CustomerId = 1 }, new Rel.Order { Id = 20, CustomerId = 1 }],
        };
        Assert.Throws<InvalidOperationException>(() => context.Remove(customer));

        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(tracked)!.State);
        Assert.Null(context.StateManager.Find(customer));
        Assert.Equal(1, tracked.CustomerId);
    }

    [Fact]
    public async Task Removed_dependent_connects_by_key()
    {
        await using var context = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(new ScriptedSource()));
        var customer = new Rel.Customer { Id = 1 };
        context.Attach(customer);
        var removed = new Rel.Order { Id = 10, CustomerId = 1 };
        var deleted = new Rel.Order { Id = 11, CustomerId = 1 };

        context.Remove(removed);
        context.Entry(deleted).State = EntityState.Deleted;

        Assert.Equal(EntityState.Deleted, context.StateManager.Find(removed)!.State);
        Assert.Equal(EntityState.Deleted, context.StateManager.Find(deleted)!.State);
        Assert.Same(customer, removed.Customer);
        Assert.Same(customer, deleted.Customer);
        Assert.Equal(2, customer.Orders.Count);
    }

    public sealed class Person
    {
        public int Id { get; set; }

        public Seat? Seat { get; set; }
    }

    public sealed class Seat
    {
        public int Id { get; set; }

        public int PersonId { get; set; }

        public Person Person { get; set; } = null!;

        public List<Mark> Marks { get; set; } = [];
    }

    public sealed class Mark
    {
        public int Id { get; set; }

        public int SeatId { get; set; }

        public Seat Seat { get; set; } = null!;
    }

    public sealed class SeatContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder
                .Entity<Person>()
                .HasOne(person => person.Seat)
                .WithOne(seat => seat.Person)
                .HasForeignKey<Seat>(seat => seat.PersonId);
            modelBuilder.Entity<Seat>();
            modelBuilder.Entity<Mark>();
        }
    }

    public sealed class Customer
    {
        public int Id { get; set; }

        public List<Order> Orders { get; set; } = [];
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public int? CustomerId { get; set; }

        public Customer? Customer { get; set; }
    }

    private static DbContext Create(DeleteBehavior behavior, bool required, ScriptedSource source) =>
        behavior switch
        {
            DeleteBehavior.ClientSetNull => Create<ClientSetNullCase>(required, source),
            DeleteBehavior.Restrict => Create<RestrictCase>(required, source),
            DeleteBehavior.SetNull => Create<SetNullCase>(required, source),
            DeleteBehavior.Cascade => Create<CascadeCase>(required, source),
            DeleteBehavior.ClientCascade => Create<ClientCascadeCase>(required, source),
            DeleteBehavior.NoAction => Create<NoActionCase>(required, source),
            _ => Create<ClientNoActionCase>(required, source),
        };

    // The model is cached per context type, so each behaviour and requiredness is a context type of its own.
    private static DbContext Create<TBehavior>(bool required, ScriptedSource source)
        where TBehavior : IBehavior =>
        required
            ? new CaseContext<TBehavior, RequiredCase>(Scripted.Options<CaseContext<TBehavior, RequiredCase>>(source))
            : new CaseContext<TBehavior, OptionalCase>(Scripted.Options<CaseContext<TBehavior, OptionalCase>>(source));

    public interface IBehavior
    {
        static abstract DeleteBehavior Value { get; }
    }

    public interface IRequiredness
    {
        static abstract bool Value { get; }
    }

    public sealed class ClientSetNullCase : IBehavior
    {
        public static DeleteBehavior Value => DeleteBehavior.ClientSetNull;
    }

    public sealed class RestrictCase : IBehavior
    {
        public static DeleteBehavior Value => DeleteBehavior.Restrict;
    }

    public sealed class SetNullCase : IBehavior
    {
        public static DeleteBehavior Value => DeleteBehavior.SetNull;
    }

    public sealed class CascadeCase : IBehavior
    {
        public static DeleteBehavior Value => DeleteBehavior.Cascade;
    }

    public sealed class ClientCascadeCase : IBehavior
    {
        public static DeleteBehavior Value => DeleteBehavior.ClientCascade;
    }

    public sealed class NoActionCase : IBehavior
    {
        public static DeleteBehavior Value => DeleteBehavior.NoAction;
    }

    public sealed class ClientNoActionCase : IBehavior
    {
        public static DeleteBehavior Value => DeleteBehavior.ClientNoAction;
    }

    public sealed class RequiredCase : IRequiredness
    {
        public static bool Value => true;
    }

    public sealed class OptionalCase : IRequiredness
    {
        public static bool Value => false;
    }

    public sealed class CaseContext<TBehavior, TRequired>(DbContextOptions options) : DbContext(options)
        where TBehavior : IBehavior
        where TRequired : IRequiredness
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder
                .Entity<Customer>()
                .HasMany(customer => customer.Orders)
                .WithOne(order => order.Customer)
                .IsRequired(TRequired.Value)
                .OnDelete(TBehavior.Value);
            modelBuilder.Entity<Order>();
        }
    }
}
