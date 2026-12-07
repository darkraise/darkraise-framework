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
        RowReader reader = await c.CreateCommand($"SELECT t.c::text FROM ({sql}) AS t(c)")
            .ExecuteReaderAsync(TestContext.Current.CancellationToken);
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

/// <summary>An optional one-to-many: OOrder.CustomerId is nullable.</summary>
public static class RqOpt
{
    public sealed class OCustomer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public ICollection<OOrder> Orders { get; set; } = new List<OOrder>();
    }

    public sealed class OOrder
    {
        public int Id { get; set; }

        public int? CustomerId { get; set; }

        public OCustomer? Customer { get; set; }
    }

    public sealed class SetNull : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<OCustomer>();
            modelBuilder.Entity<OOrder>();
        }
    }

    public sealed class Restrict : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder
                .Entity<OCustomer>()
                .HasMany(c => c.Orders)
                .WithOne(o => o.Customer)
                .HasForeignKey(o => o.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<OOrder>();
        }
    }

    public sealed class Cascade : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder
                .Entity<OCustomer>()
                .HasMany(c => c.Orders)
                .WithOne(o => o.Customer)
                .HasForeignKey(o => o.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<OOrder>();
        }
    }
}

/// <summary>A required one-to-many with each non-cascading delete behaviour.</summary>
public static class RqReq
{
    public sealed class RCustomer
    {
        public int Id { get; set; }

        public ICollection<ROrder> Orders { get; set; } = new List<ROrder>();
    }

    public sealed class ROrder
    {
        public int Id { get; set; }

        public int CustomerId { get; set; }

        public RCustomer Customer { get; set; } = null!;
    }

    private static void Build(ModelBuilder modelBuilder, DeleteBehavior? behavior)
    {
        var relationship = modelBuilder
            .Entity<RCustomer>()
            .HasMany(c => c.Orders)
            .WithOne(o => o.Customer)
            .HasForeignKey(o => o.CustomerId);
        if (behavior is { } b)
            relationship.OnDelete(b);
        modelBuilder.Entity<ROrder>();
    }

    public sealed class Cascading : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder) => Build(modelBuilder, null);
    }

    public sealed class ClientSetNull : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder) => Build(modelBuilder, DeleteBehavior.ClientSetNull);
    }

    public sealed class Restrict : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder) => Build(modelBuilder, DeleteBehavior.Restrict);
    }

    public sealed class ClientNoAction : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder) => Build(modelBuilder, DeleteBehavior.ClientNoAction);
    }
}

public sealed class DataRelationshipsAcceptanceSaving
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Joined(string[] sent) => string.Join("\n", sent);

    private static async Task<RqShop.Db> CreateShopAsync(RqDb server, bool chained = true)
    {
        RqShop.Db db = server.Open<RqShop.Db>(o => new RqShop.Db(o), pg => pg.UseChainedSaves(chained));
        await db.Database.EnsureCreatedAsync(Ct);
        return db;
    }

    private static async Task SeedAsync(RqDb server)
    {
        RqShop.Db seed = server.Open<RqShop.Db>(o => new RqShop.Db(o));
        seed.Add(RqShop.NewCustomer("Ada", (10, 2), (20, 2)));
        seed.Add(RqShop.NewCustomer("Bo", (30, 1)));
        await seed.SaveChangesAsync(Ct);
    }

    // A5 -------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    public async Task a5_a_graph_of_seven_new_entities_saves_with_the_keys_it_generates(bool chained, int trips)
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqShop.Db db = await CreateShopAsync(server, chained);
            RqShop.Customer customer = RqShop.NewCustomer("Ada", (10, 2), (20, 2));
            db.Add(customer);
            Assert.Equal(EntityState.Added, db.Entry(customer).State);
            Assert.Equal(2, customer.Orders.Count);
            foreach (RqShop.Order order in customer.Orders)
            {
                Assert.Equal(EntityState.Added, db.Entry(order).State);
                Assert.Equal(2, order.Lines.Count);
                foreach (RqShop.Line line in order.Lines)
                    Assert.Equal(EntityState.Added, db.Entry(line).State);
            }

            server.Log.Clear();
            await db.SaveChangesAsync(Ct);

            Assert.Equal(trips, server.Log.Trips().Length);
            Assert.EndsWith("COMMIT", server.Log.Trips()[^1], StringComparison.Ordinal);
            Assert.True(customer.Id > 0);
            foreach (RqShop.Order order in customer.Orders)
            {
                Assert.Equal(customer.Id, order.CustomerId);
                foreach (RqShop.Line line in order.Lines)
                    Assert.Equal(order.Id, line.OrderId);
            }
            Assert.Equal(
                "1,2,4",
                string.Join(
                    ",",
                    [
                        await server.TextAsync("SELECT count(*) FROM \"Customer\""),
                        await server.TextAsync("SELECT count(*) FROM \"Order\""),
                        await server.TextAsync("SELECT count(*) FROM \"Line\""),
                    ]
                )
            );
        });
    }

    // A6 -------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task a6_tracking_queries_connect_both_ways_in_either_order(bool ordersFirst)
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqShop.Db seed = await CreateShopAsync(server);
            await SeedAsync(server);
            RqShop.Db db = server.Open<RqShop.Db>(o => new RqShop.Db(o));
            List<RqShop.Order> orders;
            List<RqShop.Customer> customers;
            if (ordersFirst)
            {
                orders = await db.Set<RqShop.Order>().ToListAsync(Ct);
                customers = await db.Set<RqShop.Customer>().ToListAsync(Ct);
            }
            else
            {
                customers = await db.Set<RqShop.Customer>().ToListAsync(Ct);
                orders = await db.Set<RqShop.Order>().ToListAsync(Ct);
            }
            Assert.Equal(3, orders.Count);
            foreach (RqShop.Customer customer in customers)
            {
                Assert.Equal(
                    [.. orders.Where(o => o.CustomerId == customer.Id).Select(o => o.Id).Order()],
                    [.. customer.Orders.Select(o => o.Id).Order()]
                );
                Assert.Equal(customer.Orders.Count, customer.Orders.Distinct().Count());
            }
            foreach (RqShop.Order order in orders)
                Assert.Same(customers.Single(c => c.Id == order.CustomerId), order.Customer);

            RqShop.Db untracked = server.Open<RqShop.Db>(o => new RqShop.Db(o));
            List<RqShop.Customer> loaded = await untracked.Set<RqShop.Customer>().ToListAsync(Ct);
            List<RqShop.Order> detached = await untracked.Set<RqShop.Order>().AsNoTracking().ToListAsync(Ct);
            Assert.All(loaded, c => Assert.Empty(c.Orders));
            Assert.All(detached, o => Assert.Null(o.Customer));
            _ = seed;
        });
    }

    // A7 -------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task a7_navigation_and_foreign_key_changes_are_detected_and_saved()
    {
        await RqDb.ForEachAsync(async server =>
        {
            await CreateShopAsync(server);
            await SeedAsync(server);
            RqShop.Db db = server.Open<RqShop.Db>(o => new RqShop.Db(o));
            List<RqShop.Customer> customers = await db.Set<RqShop.Customer>().OrderBy(c => c.Id).ToListAsync(Ct);
            List<RqShop.Order> orders = await db.Set<RqShop.Order>().OrderBy(o => o.Id).ToListAsync(Ct);
            RqShop.Customer ada = customers[0];
            RqShop.Customer bo = customers[1];
            RqShop.Order o1 = orders[0];
            RqShop.Order o2 = orders[1];
            RqShop.Order o3 = orders[2];

            o1.Customer = bo;
            o2.CustomerId = bo.Id;
            RqShop.Order added = new() { Total = 99, PlacedOn = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc) };
            ada.Orders.Add(added);
            RqShop.Customer fresh = new() { Name = "Cy" };
            o3.Customer = fresh;

            Assert.Equal(EntityState.Unchanged, db.Entry(ada).State);
            Assert.Equal(EntityState.Unchanged, db.Entry(bo).State);
            Assert.Equal(EntityState.Modified, db.Entry(o3).State);
            Assert.Equal(EntityState.Modified, db.Entry(o1).State);
            Assert.Equal(bo.Id, o1.CustomerId);
            Assert.DoesNotContain(o1, ada.Orders);
            Assert.Contains(o1, bo.Orders);
            Assert.Equal(EntityState.Modified, db.Entry(o2).State);
            Assert.Same(bo, o2.Customer);
            Assert.Contains(o2, bo.Orders);
            Assert.Equal(EntityState.Added, db.Entry(added).State);
            Assert.Equal(ada.Id, added.CustomerId);
            Assert.Equal(EntityState.Added, db.Entry(fresh).State);

            await db.SaveChangesAsync(Ct);

            Assert.Equal(fresh.Id, o3.CustomerId);
            Assert.Equal(
                $"{bo.Id},{bo.Id},{fresh.Id},{ada.Id}",
                await server.TextAsync("SELECT string_agg(\"CustomerId\"::text, ',' ORDER BY \"Total\") FROM \"Order\"")
            );
        });
    }

    [Fact]
    public async Task a7_removing_an_order_from_an_optional_collection_nulls_its_foreign_key()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<RqOpt.SetNull> create = server.Model<RqOpt.SetNull>();
            await create.Database.EnsureCreatedAsync(Ct);
            RqOpt.OCustomer c = new() { Name = "Ada", Orders = { new RqOpt.OOrder(), new RqOpt.OOrder() } };
            create.Add(c);
            await create.SaveChangesAsync(Ct);

            RqModelDb<RqOpt.SetNull> db = server.Model<RqOpt.SetNull>();
            RqOpt.OCustomer loaded = (await db.Set<RqOpt.OCustomer>().Include(x => x.Orders).ToListAsync(Ct)).Single();
            RqOpt.OOrder removed = loaded.Orders.First();
            loaded.Orders.Remove(removed);
            Assert.Equal(EntityState.Unchanged, db.Entry(loaded).State);
            Assert.Equal(EntityState.Modified, db.Entry(removed).State);
            Assert.Null(removed.CustomerId);
            Assert.Null(removed.Customer);
            await db.SaveChangesAsync(Ct);
            Assert.Equal(2L.ToString(), await server.TextAsync("SELECT count(*) FROM \"OOrder\""));
            Assert.Equal("1", await server.TextAsync("SELECT count(*) FROM \"OOrder\" WHERE \"CustomerId\" IS NULL"));
        });
    }

    // A8 -------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task a8_removing_a_principal_cascades_in_the_tracker_and_on_the_server()
    {
        await RqDb.ForEachAsync(async server =>
        {
            await CreateShopAsync(server);
            await SeedAsync(server);
            RqShop.Db db = server.Open<RqShop.Db>(o => new RqShop.Db(o));
            RqShop.Customer ada = (await db.Set<RqShop.Customer>().OrderBy(c => c.Id).ToListAsync(Ct))[0];
            List<RqShop.Order> orders = await db.Set<RqShop.Order>().ToListAsync(Ct);
            db.Remove(ada);
            foreach (RqShop.Order order in orders.Where(o => o.CustomerId == ada.Id))
                Assert.Equal(EntityState.Deleted, db.Entry(order).State);
            server.Log.Clear();
            await db.SaveChangesAsync(Ct);
            string sql = Joined(server.Log.Trips());
            int orderDelete = sql.IndexOf("DELETE FROM \"Order\"", StringComparison.Ordinal);
            int customerDelete = sql.IndexOf("DELETE FROM \"Customer\"", StringComparison.Ordinal);
            Assert.True(orderDelete >= 0 && customerDelete > orderDelete, sql);

            // untracked orders go with the customer through ON DELETE CASCADE
            RqShop.Db other = server.Open<RqShop.Db>(o => new RqShop.Db(o));
            RqShop.Customer bo = await other.Set<RqShop.Customer>().SingleAsync(Ct);
            other.Remove(bo);
            await other.SaveChangesAsync(Ct);
            Assert.Equal("0", await server.TextAsync("SELECT count(*) FROM \"Order\""));
            Assert.Equal("0", await server.TextAsync("SELECT count(*) FROM \"Line\""));
        });
    }

    // A9 -------------------------------------------------------------------------------------------------------------

    private static async Task RemovePrincipalNullsDependentsAsync<T>(RqDb server)
        where T : IRqModel
    {
        await server.ResetAsync();
        RqModelDb<T> create = server.Model<T>();
        await create.Database.EnsureCreatedAsync(Ct);
        create.Add(new RqOpt.OCustomer { Name = "Ada", Orders = { new RqOpt.OOrder(), new RqOpt.OOrder() } });
        await create.SaveChangesAsync(Ct);

        RqModelDb<T> db = server.Model<T>();
        RqOpt.OCustomer customer = (await db.Set<RqOpt.OCustomer>().ToListAsync(Ct)).Single();
        List<RqOpt.OOrder> orders = await db.Set<RqOpt.OOrder>().ToListAsync(Ct);
        db.Remove(customer);
        Assert.All(
            orders,
            o =>
            {
                Assert.Equal(EntityState.Modified, db.Entry(o).State);
                Assert.Null(o.CustomerId);
                Assert.Null(o.Customer);
            }
        );
        server.Log.Clear();
        await db.SaveChangesAsync(Ct);
        string sql = Joined(server.Log.Trips());
        int update = sql.IndexOf("UPDATE \"OOrder\"", StringComparison.Ordinal);
        int delete = sql.IndexOf("DELETE FROM \"OCustomer\"", StringComparison.Ordinal);
        Assert.True(update >= 0 && delete > update, sql);
        Assert.Equal("2", await server.TextAsync("SELECT count(*) FROM \"OOrder\" WHERE \"CustomerId\" IS NULL"));
    }

    [Fact]
    public async Task a9_removing_a_principal_nulls_optional_dependents_under_client_set_null_and_restrict()
    {
        await RqDb.ForEachAsync(async server =>
        {
            await RemovePrincipalNullsDependentsAsync<RqOpt.SetNull>(server);
            await RemovePrincipalNullsDependentsAsync<RqOpt.Restrict>(server);
        });
    }

    [Fact]
    public async Task a9_removing_an_untracked_principal_attaches_its_loaded_graph_first()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<RqOpt.SetNull> create = server.Model<RqOpt.SetNull>();
            await create.Database.EnsureCreatedAsync(Ct);
            create.Add(new RqOpt.OCustomer { Name = "Ada", Orders = { new RqOpt.OOrder(), new RqOpt.OOrder() } });
            await create.SaveChangesAsync(Ct);
            RqModelDb<RqOpt.SetNull> loadedIn = server.Model<RqOpt.SetNull>();
            RqOpt.OCustomer detached = (
                await loadedIn.Set<RqOpt.OCustomer>().AsNoTracking().Include(c => c.Orders).ToListAsync(Ct)
            ).Single();
            Assert.Equal(2, detached.Orders.Count);

            RqModelDb<RqOpt.SetNull> db = server.Model<RqOpt.SetNull>();
            db.Remove(detached);
            Assert.Equal(EntityState.Deleted, db.Entry(detached).State);
            Assert.All(detached.Orders, o => Assert.Equal(EntityState.Modified, db.Entry(o).State));
            Assert.All(detached.Orders, o => Assert.Null(o.CustomerId));
            await db.SaveChangesAsync(Ct);
            Assert.Equal("0", await server.TextAsync("SELECT count(*) FROM \"OCustomer\""));
            Assert.Equal("2", await server.TextAsync("SELECT count(*) FROM \"OOrder\" WHERE \"CustomerId\" IS NULL"));
        });
    }

    // A10 ------------------------------------------------------------------------------------------------------------

    private static async Task SeveredRequiredFailsAsync<T>(RqDb server)
        where T : IRqModel
    {
        await server.ResetAsync();
        RqModelDb<T> create = server.Model<T>();
        await create.Database.EnsureCreatedAsync(Ct);
        create.Add(new RqReq.RCustomer { Orders = { new RqReq.ROrder() } });
        await create.SaveChangesAsync(Ct);

        RqModelDb<T> db = server.Model<T>();
        RqReq.RCustomer customer = (await db.Set<RqReq.RCustomer>().Include(c => c.Orders).ToListAsync(Ct)).Single();
        RqReq.ROrder order = customer.Orders.Single();
        customer.Orders.Remove(order);
        EntityState customerBefore = db.Entry(customer).State;
        EntityState orderBefore = db.Entry(order).State;
        int fk = order.CustomerId;
        RqReq.RCustomer? nav = order.Customer;
        server.Log.Clear();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));

        Assert.Contains("ROrder", error.Message, StringComparison.Ordinal);
        Assert.Contains("RCustomer", error.Message, StringComparison.Ordinal);
        Assert.Empty(server.Log.Trips());
        Assert.Equal(orderBefore, db.Entry(order).State);
        Assert.Equal(customerBefore, db.Entry(customer).State);
        Assert.Equal(fk, order.CustomerId);
        Assert.Same(nav, order.Customer);
        Assert.DoesNotContain(order, customer.Orders);
    }

    [Fact]
    public async Task a10_severing_a_required_relationship_without_cascade_fails_before_any_statement()
    {
        await RqDb.ForEachAsync(async server =>
        {
            await SeveredRequiredFailsAsync<RqReq.ClientSetNull>(server);
            await SeveredRequiredFailsAsync<RqReq.Restrict>(server);
            await SeveredRequiredFailsAsync<RqReq.ClientNoAction>(server);
        });
    }

    [Fact]
    public async Task a10_severing_under_cascade_deletes_the_order_required_or_optional()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<RqReq.Cascading> create = server.Model<RqReq.Cascading>();
            await create.Database.EnsureCreatedAsync(Ct);
            create.Add(new RqReq.RCustomer { Orders = { new RqReq.ROrder() } });
            await create.SaveChangesAsync(Ct);
            RqModelDb<RqReq.Cascading> db = server.Model<RqReq.Cascading>();
            RqReq.RCustomer customer = (await db.Set<RqReq.RCustomer>().Include(c => c.Orders).ToListAsync(Ct)).Single();
            RqReq.ROrder order = customer.Orders.Single();
            customer.Orders.Remove(order);
            Assert.Equal(EntityState.Unchanged, db.Entry(customer).State);
            Assert.Equal(EntityState.Deleted, db.Entry(order).State);
        });
    }

    [Fact]
    public async Task a10_severing_an_optional_cascade_relationship_deletes_the_order()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<RqOpt.Cascade> optional = server.Model<RqOpt.Cascade>();
            await optional.Database.EnsureCreatedAsync(Ct);
            optional.Add(new RqOpt.OCustomer { Orders = { new RqOpt.OOrder() } });
            await optional.SaveChangesAsync(Ct);
            RqModelDb<RqOpt.Cascade> db2 = server.Model<RqOpt.Cascade>();
            RqOpt.OCustomer c2 = (await db2.Set<RqOpt.OCustomer>().Include(c => c.Orders).ToListAsync(Ct)).Single();
            RqOpt.OOrder o2 = c2.Orders.Single();
            c2.Orders.Remove(o2);
            Assert.Equal(EntityState.Unchanged, db2.Entry(c2).State);
            Assert.Equal(EntityState.Deleted, db2.Entry(o2).State);
        });
    }
}

public static class RqCycles
{
    public sealed class CycA
    {
        public int Id { get; set; }

        public int BId { get; set; }

        public CycB B { get; set; } = null!;
    }

    public sealed class CycB
    {
        public int Id { get; set; }

        public int AId { get; set; }

        public CycA A { get; set; } = null!;
    }

    public sealed class Required : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<CycA>().HasOne(a => a.B).WithMany().HasForeignKey(a => a.BId).IsRequired();
            modelBuilder.Entity<CycB>().HasOne(b => b.A).WithMany().HasForeignKey(b => b.AId).IsRequired();
        }
    }

    public sealed class OptA
    {
        public int Id { get; set; }

        public int? BId { get; set; }

        public OptB? B { get; set; }
    }

    public sealed class OptB
    {
        public int Id { get; set; }

        public int? AId { get; set; }

        public OptA? A { get; set; }
    }

    public sealed class Optional : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<OptA>().HasOne(a => a.B).WithMany().HasForeignKey(a => a.BId).IsRequired(false);
            modelBuilder.Entity<OptB>().HasOne(b => b.A).WithMany().HasForeignKey(b => b.AId).IsRequired(false);
        }
    }

    public sealed class Node
    {
        public int Id { get; set; }

        public int? ParentId { get; set; }

        public Node? Parent { get; set; }

        public ICollection<Node> Children { get; set; } = new List<Node>();
    }

    public sealed class Tree : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder) => modelBuilder.Entity<Node>();
    }
}

public sealed class DataRelationshipsAcceptanceGraphs
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task a11_two_new_entities_that_require_each_other_fail_before_any_io()
    {
        await using PostgresSource dead = RqNoIo.Dead();
        RqModelDb<RqCycles.Required> db = RqNoIo.Open<RqModelDb<RqCycles.Required>>(
            dead,
            o => new RqModelDb<RqCycles.Required>(o)
        );
        RqCycles.CycA a = new();
        RqCycles.CycB b = new() { A = a };
        a.B = b;
        db.Add(a);
        Exception error = await RqNoIo.FailsBeforeIo(() => db.SaveChangesAsync(Ct));
        Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("CycA", error.Message, StringComparison.Ordinal);
        Assert.Contains("CycB", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a11_a_cycle_through_an_optional_key_saves_with_a_later_update()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<RqCycles.Optional> db = server.Model<RqCycles.Optional>();
            await db.Database.EnsureCreatedAsync(Ct);
            RqCycles.OptA a = new();
            RqCycles.OptB b = new() { A = a };
            a.B = b;
            db.Add(a);
            await db.SaveChangesAsync(Ct);
            Assert.Equal(b.Id, a.BId);
            Assert.Equal(a.Id, b.AId);
            Assert.Equal($"{b.Id}", await server.TextAsync("SELECT \"BId\" FROM \"OptA\""));
            Assert.Equal($"{a.Id}", await server.TextAsync("SELECT \"AId\" FROM \"OptB\""));
        });
    }

    [Fact]
    public async Task a11_a_three_level_self_referencing_tree_saves_parent_before_child_in_one_save()
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqModelDb<RqCycles.Tree> db = server.Model<RqCycles.Tree>();
            await db.Database.EnsureCreatedAsync(Ct);
            RqCycles.Node grandchild = new();
            RqCycles.Node child = new() { Children = { grandchild } };
            RqCycles.Node root = new() { Children = { child } };
            db.Add(root);
            await db.SaveChangesAsync(Ct);
            Assert.Null(root.ParentId);
            Assert.Equal(root.Id, child.ParentId);
            Assert.Equal(child.Id, grandchild.ParentId);
            Assert.Equal(
                "3",
                await server.TextAsync("SELECT count(*) FROM \"Node\" WHERE \"ParentId\" IS NOT NULL OR \"Id\" = " + root.Id)
            );
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task a11_moving_a_one_to_one_dependent_and_adding_a_new_one_for_the_old_principal_keeps_the_unique_index(
        bool newFirst
    )
    {
        await RqDb.ForEachAsync(async server =>
        {
            RqShop.Db seed = server.Open<RqShop.Db>(o => new RqShop.Db(o));
            await seed.Database.EnsureCreatedAsync(Ct);
            RqShop.Customer c1 = new()
            {
                Name = "Ada",
                Profile = new RqShop.Profile { Bio = "one" },
            };
            RqShop.Customer c2 = new() { Name = "Bo" };
            seed.AddRange(c1, c2);
            await seed.SaveChangesAsync(Ct);

            RqShop.Db db = server.Open<RqShop.Db>(o => new RqShop.Db(o));
            List<RqShop.Customer> customers = await db.Set<RqShop.Customer>().OrderBy(c => c.Id).ToListAsync(Ct);
            RqShop.Profile p1 = await db.Set<RqShop.Profile>().SingleAsync(Ct);
            RqShop.Profile p2 = new() { Bio = "two" };
            if (newFirst)
            {
                p2.Customer = customers[0];
                db.Add(p2);
                p1.Customer = customers[1];
            }
            else
            {
                p1.Customer = customers[1];
                p2.Customer = customers[0];
                db.Add(p2);
            }
            await db.SaveChangesAsync(Ct);
            Assert.Equal(customers[1].Id, p1.CustomerId);
            Assert.Equal(customers[0].Id, p2.CustomerId);
            Assert.Equal("2", await server.TextAsync("SELECT count(*) FROM \"Profile\""));
        });
    }
}

public static class RqAccessors
{
    public sealed class HsItem
    {
        public int Id { get; set; }

        public int OwnerId { get; set; }

        public HsOwner Owner { get; set; } = null!;

        public override bool Equals(object? obj) => obj is HsItem;

        public override int GetHashCode() => 1;
    }

    public sealed class HsOwner
    {
        public int Id { get; set; }

        public ICollection<HsItem> Items { get; set; } = null!;
    }

    public sealed class ListItem
    {
        public int Id { get; set; }

        public int OwnerId { get; set; }

        public ListOwner Owner { get; set; } = null!;
    }

    public sealed class ListOwner
    {
        public int Id { get; set; }

        public List<ListItem> Items { get; set; } = null!;
    }

    public sealed class InitItem
    {
        public int Id { get; set; }

        public int OwnerId { get; set; }

        public InitOwner Owner { get; set; } = null!;
    }

    public sealed class InitOwner
    {
        public InitOwner() => Initial = Items;

        public int Id { get; set; }

        public ICollection<InitItem> Items { get; } = new List<InitItem>();

        [NotMapped]
        public ICollection<InitItem> Initial { get; }
    }

    public sealed class RoItem
    {
        public int Id { get; set; }

        public int OwnerId { get; set; }

        public RoOwner Owner { get; set; } = null!;
    }

    public sealed class RoOwner
    {
        public int Id { get; set; }

        public ICollection<RoItem> Items { get; set; } = new System.Collections.ObjectModel.ReadOnlyCollection<RoItem>([]);
    }

    public sealed class Model : IRqModel
    {
        public static void Configure(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<HsOwner>();
            modelBuilder.Entity<HsItem>();
            modelBuilder.Entity<ListOwner>();
            modelBuilder.Entity<ListItem>();
            modelBuilder.Entity<InitOwner>();
            modelBuilder.Entity<InitItem>();
            modelBuilder.Entity<RoOwner>();
            modelBuilder.Entity<RoItem>();
        }
    }
}

public sealed class DataRelationshipsAcceptanceAccessors
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task a27_collection_navigations_are_created_filled_in_place_or_refused_by_their_declared_type()
    {
        await RqDb.ForEachAsync(async server =>
        {
            await server.Model<RqAccessors.Model>().Database.EnsureCreatedAsync(Ct);
            foreach (string kind in new[] { "Hs", "List", "Init", "Ro" })
            {
                await server.ExecAsync($"INSERT INTO \"{kind}Owner\" (\"Id\") VALUES (1)");
                await server.ExecAsync($"INSERT INTO \"{kind}Item\" (\"Id\", \"OwnerId\") VALUES (1, 1), (2, 1)");
            }

            RqModelDb<RqAccessors.Model> db = server.Model<RqAccessors.Model>();
            await db.Set<RqAccessors.HsItem>().ToListAsync(Ct);
            RqAccessors.HsOwner hs = await db.Set<RqAccessors.HsOwner>().SingleAsync(Ct);
            Assert.IsType<HashSet<RqAccessors.HsItem>>(hs.Items);
            Assert.Equal(2, hs.Items.Count);

            await db.Set<RqAccessors.ListItem>().ToListAsync(Ct);
            RqAccessors.ListOwner list = await db.Set<RqAccessors.ListOwner>().SingleAsync(Ct);
            Assert.IsType<List<RqAccessors.ListItem>>(list.Items);
            Assert.Equal(2, list.Items.Count);

            await db.Set<RqAccessors.InitItem>().ToListAsync(Ct);
            RqAccessors.InitOwner init = await db.Set<RqAccessors.InitOwner>().SingleAsync(Ct);
            Assert.Same(init.Initial, init.Items);
            Assert.Equal(2, init.Items.Count);

            await db.Set<RqAccessors.RoOwner>().ToListAsync(Ct);
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                db.Set<RqAccessors.RoItem>().ToListAsync(Ct)
            );
            Assert.Contains("Items", error.Message, StringComparison.Ordinal);
        });
    }
}
