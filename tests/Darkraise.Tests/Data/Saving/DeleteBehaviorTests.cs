using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Saving;

public sealed class DeleteBehaviorTests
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
                context.StateManager.Deletes.CheckBeforeSave(context.StateManager.Pending());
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
        if (behavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade)
        {
            Assert.Equal(EntityState.Deleted, context.StateManager.Find(first)!.State);
            return;
        }
        Assert.Equal(EntityState.Unchanged, context.StateManager.Find(first)!.State);
        Assert.Equal(1, first.CustomerId);
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Equal(Severed, error.Message);
        Assert.Empty(source.Sent);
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
