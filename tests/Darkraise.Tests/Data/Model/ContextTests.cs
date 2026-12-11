using Darkraise.Data;
using Darkraise.Data.Metadata;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class ContextTests
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class Order
    {
        public int Id { get; set; }
    }

    public sealed class CountingContext(DbContextOptions options) : DbContext(options)
    {
        public int ModelCreations { get; private set; }

        public int SetReads { get; private set; }

        public DbSet<Customer> Customers
        {
            get
            {
                SetReads++;
                return Set<Customer>();
            }
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder) => ModelCreations++;
    }

    public sealed class OnceContext(DbContextOptions options) : DbContext(options)
    {
        private static int modelCreations;

        public static int ModelCreations => Volatile.Read(ref modelCreations);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Interlocked.Increment(ref modelCreations);
            modelBuilder.Entity<Customer>();
        }
    }

    public sealed class OtherContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Customer>();
    }

    public sealed class NoProviderContext(DbContextOptions options) : DbContext(options);

    public sealed class Unrelated(DbContextOptions options) : DbContext(options);

    public sealed class Mismatched(DbContextOptions options) : DbContext(options);

    public class BaseContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Customer>();
    }

    public sealed class DerivedContext(DbContextOptions options) : BaseContext(options);

    public sealed class DisposedContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Customer>();
    }

    [Fact]
    public void Construction_runs_nothing()
    {
        CountingContext context = new(Options<CountingContext>());
        Assert.Equal((0, 0), (context.ModelCreations, context.SetReads));

        Assert.Same(context.Set<Customer>(), context.Set<Customer>());
        Assert.Equal((0, 0), (context.ModelCreations, context.SetReads));
    }

    [Fact]
    public void Model_is_built_once_per_type()
    {
        RuntimeModel first = new OnceContext(Options<OnceContext>()).GetModel();
        RuntimeModel second = new OnceContext(Options<OnceContext>()).GetModel();
        RuntimeModel other = new OtherContext(Options<OtherContext>()).GetModel();

        Assert.Same(first, second);
        Assert.Equal(1, OnceContext.ModelCreations);
        Assert.NotSame(first, other);
        Assert.Equal([typeof(Customer)], first.EntityTypes.Select(entity => entity.ClrType));
        OnceContext context = new(Options<OnceContext>());
        Assert.Same(first.FindEntityType(typeof(Customer)), context.Set<Customer>().GetEntityType());
    }

    [Fact]
    public void Context_checks()
    {
        InvalidOperationException noProvider = Assert.Throws<InvalidOperationException>(() =>
            new NoProviderContext(new DbContextOptionsBuilder<NoProviderContext>().Options).GetModel()
        );
        Assert.Contains("provider's Use method", noProvider.Message);

        string unrelated = Assert
            .Throws<InvalidOperationException>(() => new Mismatched(Options<Unrelated>()).GetModel())
            .Message;
        Assert.Contains(nameof(Mismatched), unrelated);
        Assert.Contains(nameof(Unrelated), unrelated);

        DerivedContext asBase = new(Options<BaseContext>());
        Assert.NotNull(asBase.GetModel());
        string second = Assert
            .Throws<InvalidOperationException>(() => new DerivedContext(Options<DerivedContext>()).GetModel())
            .Message;
        Assert.Contains(nameof(BaseContext), second);
        Assert.Contains(nameof(DerivedContext), second);

        string outside = Assert.Throws<InvalidOperationException>(() => asBase.Set<Order>().GetEntityType()).Message;
        Assert.Contains(nameof(Order), outside);
        Assert.Contains(nameof(BaseContext), outside);
        Assert.Contains("DbSet<", outside);
        Assert.Contains("modelBuilder.Entity<", outside);
    }

    [Fact]
    public async Task Disposed_contexts_refuse_use()
    {
        DisposedContext context = new(Options<DisposedContext>());
        DbSet<Customer> customers = context.Set<Customer>();
        context.Dispose();
        AssertDisposed(context, customers);

        DisposedContext asynchronous = new(Options<DisposedContext>());
        DbSet<Customer> set = asynchronous.Set<Customer>();
        await asynchronous.DisposeAsync();
        AssertDisposed(asynchronous, set);
    }

    private static void AssertDisposed(DbContext context, DbSet<Customer> customers)
    {
        Assert.Throws<ObjectDisposedException>(() => context.Set<Customer>());
        Assert.Throws<ObjectDisposedException>(() => context.GetModel());
        Assert.Throws<ObjectDisposedException>(() => customers.GetEntityType());
    }

    private static DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(ConnectionString).Options;
}
