#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Testing.Model;

// The Model section's sample of src/Darkraise/Data/README.md: ModelDocumentationTests holds the README's code block
// equal to the lines between the two markers, and Model_sample builds the model the sample declares.
public static class ReadmeModel
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    // README:model
    public enum OrderStatus
    {
        Placed,
        Shipped,
    }

    public enum Rating
    {
        Poor = 1,
        Good = 2,
    }

    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class Order
    {
        public int CustomerId { get; set; }

        public int Number { get; set; }

        public OrderStatus Status { get; set; }

        public Rating? Review { get; set; }

        public string? Note { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime Placed { get; set; }
    }

    public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
    {
        public DbSet<Customer> Customers => Set<Customer>(); // a set property: read once when the model is built

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Order>(order =>
            {
                order.ToTable("orders", "sales");
                order.HasKey(nameof(Order.CustomerId), nameof(Order.Number));
                order.Property(o => o.Status).HasConversion<string>().HasMaxLength(16);
                order.Property(o => o.Review).IsRequired(false); // a nullable enum is named with Property(...)
                order.Property(o => o.Note).HasColumnName("note").HasColumnType("varchar(200)");
                order.Property(o => o.CreatedAt).HasDefaultValueSql("now()");
                order.HasIndex(o => o.Placed).IsUnique();
            });
        }
    }

    public static async Task OpenAsync(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AppDb>().UsePostgres(connectionString).Options;
        await using var db = new AppDb(options);
    }

    // README:end

    public static async Task Model_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await OpenAsync(ConnectionString).ConfigureAwait(false);

        RuntimeModel model = new AppDb(new DbContextOptionsBuilder<AppDb>().UsePostgres(ConnectionString).Options).GetModel();
        string debug = model.ToDebugString();
        Check.True(debug.Contains("table sales.orders", StringComparison.Ordinal), "the orders table is sales.orders");
        Check.True(
            debug.Contains("  Key PK_orders (CustomerId, Number)", StringComparison.Ordinal),
            "the orders key is PK_orders (CustomerId, Number)"
        );
    }
}
#endif
