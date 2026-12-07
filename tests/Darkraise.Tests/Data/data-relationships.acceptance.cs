#pragma warning disable CA1002, CA1812, CA1819, CA1859, CA2000, CA2227, CA1822, CA1707, CA1062, CA1716, CA1725, CA1720, CA1034, CA1724, CA1050, CA2201, CA1861, CA1305, CA1310, CA1307, CA1308, CA1303 // test entities, contexts disposed by their helpers
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Metadata;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Behaviour.Postgres;
using Darkraise.Logging;
using Xunit;

namespace Darkraise.Tests.Data;

// Acceptance tests of docs/dforge/specs/2026-12-06-data-relationships-design.md, written from its Acceptance section.
// Server tests run once per announced PostgreSQL server, each in a throwaway database that is dropped afterwards; the
// statements a context sent are read from the context's own log (UseLogger), which writes one line per round trip.

/// <summary>Collects the context's log lines.</summary>
internal sealed class RqLog : ISimpleLogger
{
    private readonly List<(LogLevel Level, string Message)> entries = [];

    public string CategoryName => "rq";

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        lock (entries)
            entries.Add((level, message));
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);

    public string[] Lines(LogLevel level)
    {
        lock (entries)
            return [.. entries.Where(entry => entry.Level == level).Select(entry => entry.Message)];
    }

    /// <summary>The SQL of each round trip sent since the last <see cref="Clear"/>: the text after "Executed (n ms): ".</summary>
    public string[] Sent() =>
        [
            .. Lines(LogLevel.Information)
                .Where(l => l.StartsWith("Executed", StringComparison.Ordinal))
                .Select(l => l[(l.IndexOf("): ", StringComparison.Ordinal) + 3)..]),
        ];

    /// <summary>The round trips that are not the BEGIN of a transaction (which travels with the next one).</summary>
    public string[] Trips() => [.. Sent().Where(s => s != "BEGIN")];

    public void Clear()
    {
        lock (entries)
            entries.Clear();
    }
}

/// <summary>A throwaway database on one announced PostgreSQL server.</summary>
internal sealed class RqDb : IAsyncDisposable
{
    private readonly PostgresSource admin;
    private readonly string name;
    private readonly List<DbContext> contexts = [];

    private RqDb(PostgresSource admin, PostgresSource source, string name, string serverId)
    {
        this.admin = admin;
        Source = source;
        this.name = name;
        ServerId = serverId;
    }

    public PostgresSource Source { get; }

    public string ServerId { get; }

    public RqLog Log { get; } = new();

    public static async Task ForEachAsync(Func<RqDb, Task> body)
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        Assert.True(announcement.Announced, "DARKRAISE_DATA_SERVERS is not set: the server tests of this file cannot run");
        Assert.Empty(announcement.Problems);
        DatabaseServer[] servers = [.. announcement.Servers.Where(s => s.Provider == "postgres")];
        Assert.True(servers.Length >= 2, "the servers file lists fewer than two PostgreSQL servers");
        foreach (DatabaseServer server in servers)
        {
            string name = "rq_" + Guid.NewGuid().ToString("N")[..16];
            PostgresSourceOptions options = PostgresServers.Options(server);
            PostgresSource admin = new(options);
            await using (DatabaseConnection c = await admin.OpenConnectionAsync(TestContext.Current.CancellationToken))
                await c.CreateCommand($"CREATE DATABASE \"{name}\"").ExecuteAsync(TestContext.Current.CancellationToken);
            PostgresSourceOptions own = PostgresServers.Options(server);
            own.Database = name;
            RqDb db = new(admin, new PostgresSource(own), name, server.Id);
            try
            {
                await body(db);
            }
            finally
            {
                await db.DisposeAsync();
            }
        }
    }

    public T Open<T>(
        Func<DbContextOptions<T>, T> make,
        Action<PostgresContextOptionsBuilder>? configure = null,
        bool retrying = false
    )
        where T : DbContext
    {
        DbContextOptionsBuilder<T> builder = new DbContextOptionsBuilder<T>().UsePostgres(Source, configure).UseLogger(Log);
        T context = make(builder.Options);
        contexts.Add(context);
        return context;
    }

    public async Task<string?> TextAsync(string sql)
    {
        await using DatabaseConnection c = await Source.OpenConnectionAsync(TestContext.Current.CancellationToken);
        RowReader reader = await c.CreateCommand(sql).ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await using (reader)
        {
            if (!await reader.ReadAsync(TestContext.Current.CancellationToken))
                return null;
            return reader.IsNull(0) ? null : reader.GetString(0);
        }
    }

    public async Task ExecAsync(string sql)
    {
        await using DatabaseConnection c = await Source.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await c.CreateCommand(sql).ExecuteAsync(TestContext.Current.CancellationToken);
    }

    public async Task ResetAsync()
    {
        await ExecAsync("DROP SCHEMA public CASCADE");
        await ExecAsync("CREATE SCHEMA public");
    }

    public Task<string?> ColumnsAsync(string table) =>
        TextAsync(
            $"SELECT string_agg(column_name || ':' || is_nullable, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = '{table}'"
        );

    public Task<string?> ForeignKeysAsync(bool codes = true) =>
        TextAsync(
            $"SELECT string_agg(conname{(codes ? " || ':' || confdeltype::text" : "")}, ',' ORDER BY conname) FROM pg_constraint WHERE contype = 'f'"
        );

    public async ValueTask DisposeAsync()
    {
        foreach (DbContext context in contexts)
            await context.DisposeAsync();
        await Source.DisposeAsync();
        await using (DatabaseConnection c = await admin.OpenConnectionAsync(CancellationToken.None))
            await c.CreateCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)").ExecuteAsync(CancellationToken.None);
        await admin.DisposeAsync();
    }
}

internal static class RqNoIo
{
    /// <summary>A source whose port nothing listens on: a call that reached the network throws a DatabaseException.</summary>
    public static PostgresSource Dead()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new PostgresSource(
            new PostgresSourceOptions
            {
                Host = "127.0.0.1",
                Port = port,
                Username = "user",
                SslMode = PostgresSslMode.Disable,
            }
        );
    }

    public static T Open<T>(PostgresSource source, Func<DbContextOptions<T>, T> make)
        where T : DbContext => make(new DbContextOptionsBuilder<T>().UsePostgres(source).Options);

    /// <summary>The exception a call throws; it must not be a DatabaseException (no I/O happened).</summary>
    public static async Task<Exception> FailsBeforeIo(Func<Task> run)
    {
        Exception? error = await Record.ExceptionAsync(run);
        Assert.NotNull(error);
        Assert.False(error is DatabaseException, "the call reached the network: " + error);
        return error;
    }
}

public interface IRqModel
{
    static abstract void Configure(ModelBuilder modelBuilder);
}

public sealed class RqModelDb<TModel>(DbContextOptions<RqModelDb<TModel>> options) : DbContext(options)
    where TModel : IRqModel
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => TModel.Configure(modelBuilder);
}

internal static class RqModels
{
    public static RqModelDb<T> Model<T>(this RqDb server, Action<PostgresContextOptionsBuilder>? configure = null)
        where T : IRqModel => server.Open<RqModelDb<T>>(o => new RqModelDb<T>(o), configure);

    /// <summary>Creates the schema and returns the Order table's columns and every foreign key with its delete code.</summary>
    public static async Task<(string? Columns, string? Keys)> DescribeAsync<T>(
        RqDb server,
        string table = "Order",
        bool codes = true
    )
        where T : IRqModel
    {
        RqModelDb<T> db = server.Model<T>();
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        return (await server.ColumnsAsync(table), await server.ForeignKeysAsync(codes));
    }

    public static async Task<Exception> BuildFailureAsync<T>()
        where T : IRqModel
    {
        await using PostgresSource dead = RqNoIo.Dead();
        RqModelDb<T> db = RqNoIo.Open<RqModelDb<T>>(dead, o => new RqModelDb<T>(o));
        Exception first = await RqNoIo.FailsBeforeIo(() => db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken));
        return first;
    }
}

/// <summary>The shop model: Customer 1-n Order 1-n Line, Customer 1-1 Profile.</summary>
public static class RqShop
{
    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public ICollection<Order> Orders { get; set; } = new List<Order>();

        public Profile? Profile { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;

        public decimal Total { get; set; }

        public DateTime PlacedOn { get; set; }

        public ICollection<Line> Lines { get; set; } = new List<Line>();
    }

    public sealed class Line
    {
        public int Id { get; set; }

        public int OrderId { get; set; }

        public Order Order { get; set; } = null!;

        public string Sku { get; set; } = "";
    }

    public sealed class Profile
    {
        public int Id { get; set; }

        public int CustomerId { get; set; }

        public Customer Customer { get; set; } = null!;

        public string Bio { get; set; } = "";
    }

    public sealed class Db(DbContextOptions<Db> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Customer>();
            modelBuilder.Entity<Order>();
            modelBuilder.Entity<Line>();
            modelBuilder.Entity<Profile>();
        }
    }

    public static Customer NewCustomer(string name, params (decimal Total, int Lines)[] orders)
    {
        Customer customer = new() { Name = name };
        int day = 1;
        foreach ((decimal total, int lines) in orders)
        {
            Order order = new() { Total = total, PlacedOn = new DateTime(2026, 1, day++, 0, 0, 0, DateTimeKind.Utc) };
            for (int i = 0; i < lines; i++)
                order.Lines.Add(new Line { Sku = $"{name}-{order.Total}-{i}" });
            customer.Orders.Add(order);
        }
        return customer;
    }
}

public sealed class DataRelationshipsAcceptanceModel
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A1 -------------------------------------------------------------------------------------------------------------

    public static class A1
    {
        public sealed class Customer
        {
            public int Id { get; set; }

            public ICollection<Order> Orders { get; set; } = new List<Order>();
        }

        public sealed class Order
        {
            public int Id { get; set; }

            public int CustomerId { get; set; }

            public Customer Customer { get; set; } = null!;
        }

        public sealed class Db(DbContextOptions<Db> options) : DbContext(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Customer>();
                modelBuilder.Entity<Order>();
            }
        }
    }

    [Fact]
    public async Task a1_required_one_to_many_writes_the_index_and_the_cascading_foreign_key_after_both_tables()
    {
        await RqDb.ForEachAsync(async server =>
        {
            A1.Db db = server.Open<A1.Db>(o => new A1.Db(o));
            Assert.True(await db.Database.EnsureCreatedAsync(Ct));

            string[] sent = server.Log.Sent();
            int customerTable = Array.FindIndex(
                sent,
                s => s.Contains("CREATE TABLE", StringComparison.Ordinal) && s.Contains("\"Customer\"", StringComparison.Ordinal)
            );
            int orderTable = Array.FindIndex(
                sent,
                s => s.Contains("CREATE TABLE", StringComparison.Ordinal) && s.Contains("\"Order\"", StringComparison.Ordinal)
            );
            const string index = "CREATE INDEX \"IX_Order_CustomerId\" ON \"Order\" (\"CustomerId\")";
            const string key =
                "ALTER TABLE \"Order\" ADD CONSTRAINT \"FK_Order_Customer_CustomerId\" FOREIGN KEY (\"CustomerId\") REFERENCES \"Customer\" (\"Id\") ON DELETE CASCADE";
            int indexAt = Array.FindIndex(sent, s => s.Contains(index, StringComparison.Ordinal));
            int keyAt = Array.FindIndex(sent, s => s.Contains(key, StringComparison.Ordinal));
            Assert.True(customerTable >= 0 && orderTable >= 0, string.Join("\n", sent));
            Assert.True(
                indexAt > Math.Max(customerTable, orderTable),
                "the index comes after both tables: " + string.Join("\n", sent)
            );
            Assert.True(
                keyAt >= indexAt || (keyAt >= 0 && sent[keyAt] == sent[indexAt]),
                "the foreign key is written: " + string.Join("\n", sent)
            );
            Assert.True(keyAt > Math.Max(customerTable, orderTable));

            Assert.Equal("FK_Order_Customer_CustomerId:c", await server.ForeignKeysAsync());
            Assert.Equal("CustomerId:NO,Id:NO", await server.ColumnsAsync("Order"));
        });
    }

    // A2 -------------------------------------------------------------------------------------------------------------

    public static class Forms
    {
        public sealed class Cust
        {
            [Key]
            public int Code { get; set; }
        }

        public sealed class ByNavKey
        {
            public int Id { get; set; }

            public int BuyerCode { get; set; }

            public Cust Buyer { get; set; } = null!;
        }

        public sealed class ByNavId
        {
            public int Id { get; set; }

            public int BuyerId { get; set; }

            public Cust Buyer { get; set; } = null!;
        }

        public sealed class ByTypeKey
        {
            public int Id { get; set; }

            public int CustCode { get; set; }

            public Cust Buyer { get; set; } = null!;
        }

        public sealed class ByTypeId
        {
            public int Id { get; set; }

            public int CustId { get; set; }

            public Cust Buyer { get; set; } = null!;
        }

        public sealed class KeyNavKey : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Cust>();
                b.Entity<ByNavKey>().ToTable("Order");
            }
        }

        public sealed class KeyNavId : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Cust>();
                b.Entity<ByNavId>().ToTable("Order");
            }
        }

        public sealed class KeyTypeKey : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Cust>();
                b.Entity<ByTypeKey>().ToTable("Order");
            }
        }

        public sealed class KeyTypeId : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Cust>();
                b.Entity<ByTypeId>().ToTable("Order");
            }
        }
    }

    [Fact]
    public async Task a2_each_foreign_key_name_form_is_found_and_no_shadow_column_is_added()
    {
        await RqDb.ForEachAsync(async server =>
        {
            Assert.Equal(
                ("BuyerCode:NO,Id:NO", "FK_Order_Cust_BuyerCode:c"),
                await RqModels.DescribeAsync<Forms.KeyNavKey>(server)
            );
            await server.ResetAsync();
            Assert.Equal(("BuyerId:NO,Id:NO", "FK_Order_Cust_BuyerId:c"), await RqModels.DescribeAsync<Forms.KeyNavId>(server));
            await server.ResetAsync();
            Assert.Equal(
                ("CustCode:NO,Id:NO", "FK_Order_Cust_CustCode:c"),
                await RqModels.DescribeAsync<Forms.KeyTypeKey>(server)
            );
            await server.ResetAsync();
            Assert.Equal(("CustId:NO,Id:NO", "FK_Order_Cust_CustId:c"), await RqModels.DescribeAsync<Forms.KeyTypeId>(server));
        });
    }

    public static class Shadow
    {
        public sealed class Customer
        {
            public int Id { get; set; }

            public string Name { get; set; } = "";

            public ICollection<Order> Orders { get; set; } = new List<Order>();
        }

        public sealed class Order
        {
            public int Id { get; set; }

            public Customer? Customer { get; set; }
        }

        public sealed class Plain
        {
            public int Id { get; set; }

            public string Name { get; set; } = "";
        }

        public sealed class RequiredOrder
        {
            public int Id { get; set; }

            public Plain Customer { get; set; } = null!;
        }

        public sealed class NullableKeyOrder
        {
            public int Id { get; set; }

            public int? CustomerId { get; set; }

            public Plain Customer { get; set; } = null!;
        }

        public sealed class LoneOrder
        {
            public int Id { get; set; }
        }

        public sealed class LoneOwner
        {
            public int Id { get; set; }

            public ICollection<LoneOrder> Orders { get; set; } = new List<LoneOrder>();
        }

        public sealed class Optional : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Customer>();
                b.Entity<Order>();
            }
        }

        public sealed class RequiredNav : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Plain>();
                b.Entity<RequiredOrder>().ToTable("Order");
            }
        }

        public sealed class NullableClrKey : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Plain>();
                b.Entity<NullableKeyOrder>().ToTable("Order");
            }
        }

        public sealed class Lone : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<LoneOwner>();
                b.Entity<LoneOrder>().ToTable("Order");
            }
        }
    }

    [Fact]
    public async Task a2_shadow_foreign_keys_follow_navigation_nullability()
    {
        await RqDb.ForEachAsync(async server =>
        {
            // a nullable navigation: nullable shadow key, optional, ClientSetNull (RESTRICT on the server)
            Assert.Equal(
                ("CustomerId:YES,Id:NO", "FK_Order_Customer_CustomerId"),
                await RqModels.DescribeAsync<Shadow.Optional>(server, codes: false)
            );
            await server.ResetAsync();
            // a lone collection over a shadow key: optional
            Assert.Equal(
                ("Id:NO,LoneOwnerId:YES", "FK_Order_LoneOwner_LoneOwnerId"),
                await RqModels.DescribeAsync<Shadow.Lone>(server, codes: false)
            );
        });
    }

    [Fact]
    public async Task a2_a_nullable_clr_key_under_a_non_nullable_navigation_is_required_with_a_not_null_column()
    {
        await RqDb.ForEachAsync(async server =>
            Assert.Equal(
                ("CustomerId:NO,Id:NO", "FK_Order_Plain_CustomerId:c"),
                await RqModels.DescribeAsync<Shadow.NullableClrKey>(server)
            )
        );
    }

    [Fact]
    public async Task a2_a_non_nullable_navigation_over_a_shadow_key_is_required_cascade_and_joins_inner()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<Shadow.RequiredNav> db = server.Model<Shadow.RequiredNav>();
            await db.Database.EnsureCreatedAsync(Ct);
            Assert.Equal("CustomerId:NO,Id:NO", await server.ColumnsAsync("Order"));
            Assert.Equal("FK_Order_Plain_CustomerId:c", await server.ForeignKeysAsync());
            server.Log.Clear();
            await db.Set<Shadow.RequiredOrder>().Where(o => o.Customer.Name == "x").ToListAsync(Ct);
            string sql = Assert.Single(server.Log.Trips());
            Assert.Contains("INNER JOIN", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("LEFT JOIN", sql, StringComparison.Ordinal);
        });
    }

    public static class Annotated
    {
        public sealed class Plain
        {
            public int Id { get; set; }
        }

        public sealed class Customer
        {
            public int Id { get; set; }

            public ICollection<Order> Orders { get; set; } = new List<Order>();
        }

        public sealed class Order
        {
            public int Id { get; set; }

            public int OwnerRef { get; set; }

            [ForeignKey(nameof(OwnerRef))]
            public Customer Customer { get; set; } = null!;
        }

        public sealed class PropOrder
        {
            public int Id { get; set; }

            [ForeignKey("Customer")]
            public int Owner { get; set; }

            public Plain Customer { get; set; } = null!;
        }

        public sealed class RequiredOrder
        {
            public int Id { get; set; }

            public int? CustomerId { get; set; }

            [Required]
            public Plain? Customer { get; set; }
        }

        public sealed class Paired
        {
            public int Id { get; set; }

            public ICollection<PairedOrder> Placed { get; set; } = new List<PairedOrder>();

            public ICollection<PairedOrder> Returned { get; set; } = new List<PairedOrder>();
        }

        public sealed class PairedOrder
        {
            public int Id { get; set; }

            [InverseProperty(nameof(Paired.Placed))]
            public Paired? PlacedBy { get; set; }

            [InverseProperty(nameof(Paired.Returned))]
            public Paired? ReturnedBy { get; set; }
        }

        public sealed class ForeignKeyOnNav : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Customer>();
                b.Entity<Order>();
            }
        }

        public sealed class ForeignKeyOnProperty : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Plain>();
                b.Entity<PropOrder>().ToTable("Order");
            }
        }

        public sealed class RequiredAttribute_ : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Plain>();
                b.Entity<RequiredOrder>().ToTable("Order");
            }
        }

        public sealed class FluentOverridesRequired : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Plain>();
                b.Entity<RequiredOrder>()
                    .ToTable("Order")
                    .HasOne(o => o.Customer)
                    .WithMany()
                    .HasForeignKey(o => o.CustomerId)
                    .IsRequired(false);
            }
        }

        public sealed class FluentOverridesForeignKey : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Customer>()
                    .HasMany(c => c.Orders)
                    .WithOne(o => o.Customer)
                    .HasForeignKey(o => o.Id)
                    .HasConstraintName("MyFk")
                    .OnDelete(DeleteBehavior.Restrict);
                b.Entity<Order>();
            }
        }

        public sealed class InverseProperty_ : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Paired>();
                b.Entity<PairedOrder>().ToTable("Order");
            }
        }
    }

    [Fact]
    public async Task a2_foreign_key_required_and_inverse_property_annotations_and_fluent_precedence()
    {
        await RqDb.ForEachAsync(async server =>
        {
            async Task<(string?, string?)> Fresh<T>(bool codes = true)
                where T : IRqModel
            {
                await server.ResetAsync();
                return await RqModels.DescribeAsync<T>(server, codes: codes);
            }

            Assert.Equal(("Id:NO,OwnerRef:NO", "FK_Order_Customer_OwnerRef:c"), await Fresh<Annotated.ForeignKeyOnNav>());
            Assert.Equal(("Id:NO,Owner:NO", "FK_Order_Plain_Owner:c"), await Fresh<Annotated.ForeignKeyOnProperty>());
            Assert.Equal(("CustomerId:NO,Id:NO", "FK_Order_Plain_CustomerId:c"), await Fresh<Annotated.RequiredAttribute_>());
            // fluent over annotation: IsRequired(false) beats [Required]
            Assert.Equal(
                ("CustomerId:YES,Id:NO", "FK_Order_Plain_CustomerId"),
                await Fresh<Annotated.FluentOverridesRequired>(false)
            );
            Assert.Equal(
                ("Id:NO,PlacedById:YES,ReturnedById:YES", "FK_Order_Paired_PlacedById,FK_Order_Paired_ReturnedById"),
                await Fresh<Annotated.InverseProperty_>(false)
            );
            // fluent HasForeignKey, HasConstraintName and OnDelete over the convention's CustomerId/OwnerRef
            await server.ResetAsync();
            RqModelDb<Annotated.FluentOverridesForeignKey> db = server.Model<Annotated.FluentOverridesForeignKey>();
            await db.Database.EnsureCreatedAsync(Ct);
            Assert.Equal("MyFk:r", await server.ForeignKeysAsync());
            Assert.Equal("Id:NO,OwnerRef:NO", await server.ColumnsAsync("Order"));
        });
    }

    // A4 -------------------------------------------------------------------------------------------------------------

    public static class OneToOne
    {
        public sealed class Customer
        {
            public int Id { get; set; }

            public Profile? Profile { get; set; }
        }

        public sealed class Profile
        {
            public int Id { get; set; }

            public int CustomerId { get; set; }

            public Customer Customer { get; set; } = null!;
        }

        public sealed class Fine : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Customer>();
                b.Entity<Profile>();
            }
        }

        public sealed class A
        {
            public int Id { get; set; }

            public B? B { get; set; }
        }

        public sealed class B
        {
            public int Id { get; set; }

            public A? A { get; set; }
        }

        public sealed class Undetermined : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<A>();
                b.Entity<B>();
            }
        }
    }

    [Fact]
    public async Task a4_one_to_one_builds_a_unique_foreign_key_and_index_and_an_undetermined_dependent_fails()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<OneToOne.Fine> db = server.Model<OneToOne.Fine>();
            await db.Database.EnsureCreatedAsync(Ct);
            Assert.Equal("FK_Profile_Customer_CustomerId:c", await server.ForeignKeysAsync());
            string? index = await server.TextAsync("SELECT indexdef FROM pg_indexes WHERE indexname = 'IX_Profile_CustomerId'");
            Assert.NotNull(index);
            Assert.Contains("UNIQUE", index, StringComparison.Ordinal);

            OneToOne.Customer customer = new();
            customer.Profile = new OneToOne.Profile();
            db.Add(customer);
            await db.SaveChangesAsync(Ct);
            db.Add(new OneToOne.Profile { CustomerId = customer.Id });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        });

        Exception error = await RqModels.BuildFailureAsync<OneToOne.Undetermined>();
        Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("HasForeignKey<TDependent>", error.Message, StringComparison.Ordinal);
    }

    // A3 -------------------------------------------------------------------------------------------------------------

    public static class Failing
    {
        public sealed class Target
        {
            public int Id { get; set; }
        }

        public sealed class Orphan
        {
            public int Id { get; set; }

            public Target? Missing { get; set; }
        }

        public sealed class Amb
        {
            public int Id { get; set; }

            public ICollection<Child> First { get; set; } = new List<Child>();

            public ICollection<Child> Second { get; set; } = new List<Child>();
        }

        public sealed class Child
        {
            public int Id { get; set; }

            public Amb? Parent { get; set; }
        }

        public sealed class Owner
        {
            public int Id { get; set; }

            public ICollection<Dep> Deps { get; set; } = new List<Dep>();
        }

        public sealed class Dep
        {
            public int Id { get; set; }

            public string OwnerKey { get; set; } = "";

            public Owner? Owner { get; set; }
        }

        public sealed class GetOnly
        {
            public int Id { get; set; }

            public Owner Owner { get; } = null!;
        }

        public sealed class Left
        {
            public int Id { get; set; }

            public ICollection<Right> Rights { get; set; } = new List<Right>();

            public ICollection<Right> OtherRights { get; set; } = new List<Right>();
        }

        public sealed class Right
        {
            public int Id { get; set; }

            public ICollection<Left> Lefts { get; set; } = new List<Left>();

            public ICollection<Left> OtherLefts { get; set; } = new List<Left>();
        }

        public sealed class OutsideModel : IRqModel
        {
            public static void Configure(ModelBuilder b) => b.Entity<Orphan>();
        }

        public sealed class Ambiguous : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Amb>();
                b.Entity<Child>();
            }
        }

        public sealed class TypeMismatch : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Owner>().HasMany(o => o.Deps).WithOne(d => d.Owner).HasForeignKey(d => d.OwnerKey);
                b.Entity<Dep>();
            }
        }

        public sealed class SetNullOnRequired : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Owner>()
                    .HasMany(o => o.Deps)
                    .WithOne(d => d.Owner)
                    .HasForeignKey("OwnerRef")
                    .IsRequired()
                    .OnDelete(DeleteBehavior.SetNull);
                b.Entity<Dep>();
            }
        }

        public sealed class NoSetter : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<GetOnly>();
                b.Entity<Owner>();
                b.Entity<Dep>();
            }
        }

        public sealed class SharedTable : IRqModel
        {
            public static void Configure(ModelBuilder b)
            {
                b.Entity<Left>().HasMany(l => l.Rights).WithMany(r => r.Lefts);
                b.Entity<Left>().HasMany(l => l.OtherRights).WithMany(r => r.OtherLefts);
            }
        }
    }

    private static async Task AssertBuildFailureAsync<T>(string mentions)
        where T : IRqModel
    {
        Exception first = await RqModels.BuildFailureAsync<T>();
        Assert.Equal(typeof(InvalidOperationException), first.GetType());
        string[] failures = [.. first.Message.Split('\n').Where(l => l.TrimStart().StartsWith("- ", StringComparison.Ordinal))];
        Assert.Single(failures);
        Assert.Contains("Fix:", failures[0], StringComparison.Ordinal);
        Assert.Contains(mentions, failures[0], StringComparison.Ordinal);
        Exception second = await RqModels.BuildFailureAsync<T>();
        Assert.Equal(first.Message, second.Message);
    }

    [Fact]
    public async Task a3_a_navigation_to_a_type_outside_the_model_fails_with_its_fix() =>
        await AssertBuildFailureAsync<Failing.OutsideModel>("Target");

    [Fact]
    public async Task a3_an_ambiguous_pairing_fails_naming_the_candidates() =>
        await AssertBuildFailureAsync<Failing.Ambiguous>("First");

    [Fact]
    public async Task a3_a_foreign_key_of_the_wrong_type_fails() =>
        await AssertBuildFailureAsync<Failing.TypeMismatch>("OwnerKey");

    [Fact]
    public async Task a3_set_null_on_a_required_relationship_fails() =>
        await AssertBuildFailureAsync<Failing.SetNullOnRequired>("SetNull");

    [Fact]
    public async Task a3_a_reference_navigation_without_a_setter_fails() =>
        await AssertBuildFailureAsync<Failing.NoSetter>("Owner");

    [Fact]
    public async Task a3_two_many_to_many_relationships_between_one_pair_fail_naming_using_entity() =>
        await AssertBuildFailureAsync<Failing.SharedTable>("UsingEntity");
}
