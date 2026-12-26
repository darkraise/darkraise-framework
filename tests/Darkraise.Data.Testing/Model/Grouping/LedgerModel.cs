namespace Darkraise.Data.Testing.Model.Grouping;

// The ledger model of the grouping, set operation and subquery rows. Its own namespace, because the relationship model
// already declares a Customer, an Order and a Line: rows name these types as Led.<Type>.

/// <summary>The principal of orders, through <see cref="Order.Customer"/>; the backup of others.</summary>
public sealed class Customer
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal MinTotal { get; set; }

    public List<Order> Orders { get; set; } = [];
}

/// <summary>The order status, stored as its integer.</summary>
public enum OrderStatus
{
    Open,
    Paid,
    Void,
}

/// <summary>An order with an optional customer and backup, every date and time kind, and lines.</summary>
public sealed class Order
{
    public int Id { get; set; }

    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public int? BackupId { get; set; }

    public Customer? Backup { get; set; }

    public decimal Total { get; set; }

    /// <summary>An instant, stored <c>timestamp with time zone</c>; its <c>Kind</c> is <c>Utc</c>.</summary>
    public DateTime PlacedOn { get; set; }

    /// <summary>
    /// A wall-clock time, stored <c>timestamp</c> on PostgreSQL (its <c>Kind</c> <c>Unspecified</c>) and MySQL's default
    /// <c>datetime(6)</c>, which reads <c>Utc</c>.
    /// </summary>
    public DateTime LocalStamp { get; set; }

    public DateTimeOffset Stamped { get; set; }

    public DateOnly Day { get; set; }

    public TimeOnly At { get; set; }

    public OrderStatus Status { get; set; }

    public string? Note { get; set; }

    public Guid Reference { get; set; }

    public List<Line> Lines { get; set; } = [];
}

/// <summary>A required dependent of <see cref="Order"/>.</summary>
public sealed class Line
{
    public int Id { get; set; }

    public int OrderId { get; set; }

    public Order Order { get; set; } = null!;

    public int Quantity { get; set; }

    public decimal Price { get; set; }
}

/// <summary>A keyless type over the view <c>OrderView</c>, which the oracle creates.</summary>
public sealed class OrderView
{
    public int Id { get; set; }

    public decimal Total { get; set; }
}

/// <summary>Customers, orders and lines, each table named after its type, and the keyless view of the orders.</summary>
public class LedgerContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Line> Lines => Set<Line>();

    public DbSet<OrderView> OrderViews => Set<OrderView>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Customer>().ToTable(nameof(Customer));
        modelBuilder.Entity<Order>().ToTable(nameof(Order));
        modelBuilder.Entity<Order>().HasOne(o => o.Customer).WithMany(c => c.Orders).HasForeignKey(o => o.CustomerId);
        modelBuilder.Entity<Order>().HasOne(o => o.Backup).WithMany().HasForeignKey(o => o.BackupId);
        if (Options.By(postgres: true, mysql: false, sqlserver: false))
            modelBuilder.Entity<Order>().Property(o => o.LocalStamp).HasColumnType("timestamp");
        modelBuilder.Entity<Line>().ToTable(nameof(Line));
        modelBuilder.Entity<OrderView>().HasNoKey().ToView(nameof(OrderView));
    }
}
