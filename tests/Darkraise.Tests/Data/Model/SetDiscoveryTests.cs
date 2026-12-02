using Darkraise.Data;
using Darkraise.Data.Metadata;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class SetDiscoveryTests
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class OnlyDerived
    {
        public int Id { get; set; }
    }

    public sealed class ShopContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();
    }

    public class BaseContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>();
    }

    public sealed class DerivedContext(DbContextOptions options) : BaseContext(options)
    {
        public DbSet<OnlyDerived> Extras => Set<OnlyDerived>();
    }

    public sealed class NullSetContext(DbContextOptions options) : DbContext(options)
    {
        // The bug of architecture decision 7: an auto-property nobody assigns.
        public DbSet<Customer>? Customers { get; }
    }

    public sealed class ThrowingSetContext(DbContextOptions options) : DbContext(options)
    {
        private readonly string failure = "getter";

        public DbSet<Customer> Customers => throw new FormatException(failure);
    }

    // Discovery reads none of these: each getter would throw.
    public sealed class SkippedShapesContext(DbContextOptions options) : DbContext(options)
    {
        private readonly string failure = "read by discovery";

        public DbSet<Customer> Customers => Set<Customer>();

        public int Boom => throw new FormatException(failure);

        public DbSet<OnlyDerived> Hidden
        {
            private get => throw new FormatException(failure);
            set => _ = value;
        }

        public DbSet<OnlyDerived> this[int index] => throw new FormatException(failure + index);
    }

    [Fact]
    public void Discovery_reads_only_public_set_properties()
    {
        RuntimeModel model = new SkippedShapesContext(Options<SkippedShapesContext>()).GetModel();
        Assert.Equal([typeof(Customer)], model.EntityTypes.Select(entity => entity.ClrType));
    }

    [Fact]
    public void Sets_of_the_options_context()
    {
        RuntimeModel model = new ShopContext(Options<ShopContext>()).GetModel();
        RuntimeEntityType customer = Assert.Single(model.EntityTypes);
        Assert.Equal((typeof(Customer), "Customers"), (customer.ClrType, customer.Table));

        DerivedContext derived = new(Options<BaseContext>());
        Assert.Equal([typeof(Customer)], derived.GetModel().EntityTypes.Select(entity => entity.ClrType));
        string outside = Assert.Throws<InvalidOperationException>(() => derived.Set<OnlyDerived>().GetEntityType()).Message;
        Assert.Contains(nameof(OnlyDerived), outside);
        Assert.Contains(nameof(BaseContext), outside);
    }

    [Fact]
    public void Getter_failures()
    {
        string message = Assert
            .Throws<InvalidOperationException>(() => new NullSetContext(Options<NullSetContext>()).GetModel())
            .Message;
        string line = Assert.Single(
            message.Split('\n'),
            text => text.Contains("NullSetContext.Customers", StringComparison.Ordinal)
        );
        Assert.Contains("=> Set<Customer>()", line);
        Assert.Contains("Customers = Set<Customer>();", line);

        FormatException thrown = Assert.Throws<FormatException>(() =>
            new ThrowingSetContext(Options<ThrowingSetContext>()).GetModel()
        );
        Assert.Equal("getter", thrown.Message);
    }

    private static DbContextOptions<TContext> Options<TContext>()
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(ConnectionString).Options;
}
