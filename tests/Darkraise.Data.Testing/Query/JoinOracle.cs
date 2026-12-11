#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers.MySql;
#endif
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Logging;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Query;

/// <summary>A row of the left side of the join pairs: two nullable join columns.</summary>
public sealed class JoinLeft
{
    /// <summary>The key.</summary>
    public int Id { get; set; }

    /// <summary>The first join column.</summary>
    public int? A { get; set; }

    /// <summary>The second join column.</summary>
    public int? B { get; set; }
}

/// <summary>A row of the right side of the join pairs: two nullable join columns.</summary>
public sealed class JoinRight
{
    /// <summary>The key.</summary>
    public int Id { get; set; }

    /// <summary>The first join column.</summary>
    public int? A { get; set; }

    /// <summary>The second join column.</summary>
    public int? B { get; set; }
}

/// <summary>Two unrelated tables whose nullable columns the LINQ join forms join on.</summary>
public sealed class JoinPairs(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<JoinLeft>();
        modelBuilder.Entity<JoinRight>();
    }
}

/// <summary>
/// A schema holding the relationship model's shop and blog tables and <see cref="JoinPairs"/>, seeded with the same rows
/// this oracle holds in memory with their navigations set, for the relationship query tests to compare with LINQ to
/// Objects (spec §3.6 to §3.9). The rows include a customer with no order, notes with no customer, a post with no tag,
/// NULL join keys, and composite keys with a NULL member on both sides.
/// </summary>
public sealed class JoinOracle : IAsyncDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private JoinOracle(ServerScope scope)
    {
        Scope = scope;
        string[] names = ["Ann", "Bob", "Cid", "Dee", "Eve", "Fay", "Gus"];
        Customers = [.. names.Select((name, i) => new Rel.Customer { Id = i + 1, Name = name })];
        // (customer, total, days after Day): each customer's days differ, so ordering by PlacedOn is total per customer.
        (int Customer, decimal Total, int Days)[] orders =
        [
            (1, 10m, 3),
            (1, 25m, 1),
            (1, 40m, 2),
            (1, 5m, 4),
            (2, 30m, 1),
            (2, 12m, 2),
            (3, 50m, 1),
            (5, 20m, 5),
            (5, 35m, 3),
            (5, 45m, 1),
            (6, 8m, 1),
        ];
        Orders =
        [
            .. orders.Select(
                (o, i) =>
                    new Rel.Order
                    {
                        Id = i + 1,
                        CustomerId = o.Customer,
                        Customer = Customers[o.Customer - 1],
                        Total = o.Total,
                        PlacedOn = Day.AddDays(o.Days),
                    }
            ),
        ];
        foreach (Rel.Order order in Orders)
            order.Customer.Orders.Add(order);
        foreach ((int orderId, int count) in new[] { (1, 2), (2, 1), (5, 3), (8, 1) })
        {
            Rel.Order order = Orders[orderId - 1];
            for (int lineNo = 1; lineNo <= count; lineNo++)
            {
                order.Lines.Add(
                    new Rel.Line
                    {
                        OrderId = orderId,
                        LineNo = lineNo,
                        Order = order,
                        Item = $"item {orderId}.{lineNo}",
                    }
                );
            }
        }
        foreach (int customerId in new[] { 1, 3, 5 })
        {
            Rel.Customer customer = Customers[customerId - 1];
            customer.Profile = new Rel.Profile
            {
                CustomerId = customerId,
                Customer = customer,
                Bio = $"bio {customerId}",
            };
        }
        int?[] noteCustomers = [1, 2, null, 1, null, 5];
        Notes =
        [
            .. noteCustomers.Select(
                (customer, i) => new Rel.Note { Id = i + 1, Customer = customer is { } id ? Customers[id - 1] : null }
            ),
        ];

        Tags = [new() { Id = 1, Label = "red" }, new() { Id = 2, Label = "blue" }, new() { Id = 3, Label = "green" }];
        Posts = [new() { Id = 1, Title = "first" }, new() { Id = 2, Title = "second" }, new() { Id = 3, Title = "third" }];
        foreach ((int postId, int tagId) in new[] { (1, 1), (1, 2), (2, 2) })
        {
            Posts[postId - 1].Tags.Add(Tags[tagId - 1]);
            Tags[tagId - 1].Posts.Add(Posts[postId - 1]);
        }

        (int?, int?)[] lefts = [(1, 1), (1, null), (null, 1), (null, null), (2, 2), (9, 9)];
        (int?, int?)[] rights = [(1, 1), (1, null), (null, 1), (null, null), (1, 1), (3, 3)];
        Lefts =
        [
            .. lefts.Select(
                (p, i) =>
                    new JoinLeft
                    {
                        Id = i + 1,
                        A = p.Item1,
                        B = p.Item2,
                    }
            ),
        ];
        Rights =
        [
            .. rights.Select(
                (p, i) =>
                    new JoinRight
                    {
                        Id = i + 1,
                        A = p.Item1,
                        B = p.Item2,
                    }
            ),
        ];
    }

    /// <summary>The scope the tables are in.</summary>
    public ServerScope Scope { get; }

    /// <summary>The seeded customers, with their orders, lines and profiles.</summary>
    public IReadOnlyList<Rel.Customer> Customers { get; }

    /// <summary>The seeded orders.</summary>
    public IReadOnlyList<Rel.Order> Orders { get; }

    /// <summary>The seeded notes, some with no customer.</summary>
    public IReadOnlyList<Rel.Note> Notes { get; }

    /// <summary>The seeded posts, with their tags.</summary>
    public IReadOnlyList<Rel.Post> Posts { get; }

    /// <summary>The seeded tags, with their posts.</summary>
    public IReadOnlyList<Rel.Tag> Tags { get; }

    /// <summary>The seeded left join rows.</summary>
    public IReadOnlyList<JoinLeft> Lefts { get; }

    /// <summary>The seeded right join rows.</summary>
    public IReadOnlyList<JoinRight> Rights { get; }

    /// <summary>Creates the schema and the tables of the three models, and inserts every seeded row.</summary>
    public static async Task<JoinOracle> CreateAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var oracle = new JoinOracle(await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false));
        try
        {
            await oracle.SeedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await oracle.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return oracle;
    }

    /// <summary>A new shop context over the scope, with the provider's splitting behaviour and a log when given.</summary>
    public Rel.ShopContext Shop(QuerySplittingBehavior? splitting = null, ISimpleLogger? log = null) =>
        new(Options<Rel.ShopContext>(splitting, log));

    /// <summary>A new blog context over the schema.</summary>
    public Rel.BlogContext Blog(ISimpleLogger? log = null) => new(Options<Rel.BlogContext>(null, log));

    /// <summary>A new join-pairs context over the schema.</summary>
    public JoinPairs Pairs() => new(Options<JoinPairs>(null, null));

    /// <summary>The same elements, each as many times, in any order.</summary>
    public static void SameRows<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what) =>
        QueryOracle.SameRows(expected, actual, what);

    /// <summary>The same elements in the same order.</summary>
    public static void SameOrder<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what) =>
        QueryOracle.SameOrder(expected, actual, what);

    /// <summary>
    /// The customers' graph as text: each customer by key, its orders by key with their lines, and its profile; a
    /// collection holding an entity twice shows it twice.
    /// </summary>
    public static string Graph(IEnumerable<Rel.Customer> customers) =>
        string.Join(
            " | ",
            customers.Select(c =>
                $"{c.Id} [{string.Join(", ", c.Orders.OrderBy(o => o.Id).Select(o => $"{o.Id}({string.Join(",", o.Lines.Select(l => l.LineNo).Order())})"))}]"
                + (c.Profile is { } profile ? $" {profile.Bio}" : "")
            )
        );

    public ValueTask DisposeAsync() => Scope.DisposeAsync();

    private DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(QuerySplittingBehavior? splitting, ISimpleLogger? log)
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
#if DATA_DRIVER_POSTGRES
        if (Scope is PostgresServerScope postgres)
            builder.UsePostgres(
                postgres.Schema.Source,
                options =>
                {
                    if (splitting is { } behavior)
                        options.UseQuerySplittingBehavior(behavior);
                }
            );
#endif
#if DATA_DRIVER_MYSQL
        if (Scope is MySqlServerScope)
            builder.UseMySql(
                (MySqlSource)Scope.Source,
                options =>
                {
                    if (splitting is { } behavior)
                        options.UseQuerySplittingBehavior(behavior);
                }
            );
#endif
        if (log is not null)
            builder.UseLogger(log);
        return builder.Options;
    }

    private async Task SeedAsync(CancellationToken cancellation)
    {
        await using (Rel.ShopContext shop = Shop())
            await shop.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        await using (Rel.BlogContext blog = Blog())
            await blog.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        await using (JoinPairs pairs = Pairs())
            await pairs.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);

        // Plain inserts with the keys given, so the server holds exactly the rows in memory.
        await InsertAsync("\"Customer\" (\"Id\", \"Name\")", Customers.Select(c => $"{c.Id}, {Text(c.Name)}"), cancellation)
            .ConfigureAwait(false);
        await InsertAsync(
                "\"Order\" (\"Id\", \"CustomerId\", \"Total\", \"PlacedOn\")",
                Orders.Select(o =>
                    $"{o.Id}, {o.CustomerId}, {o.Total.ToString(CultureInfo.InvariantCulture)}, {Text(Instant(o.PlacedOn))}"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await InsertAsync(
                "\"Line\" (\"OrderId\", \"LineNo\", \"Item\")",
                Orders.SelectMany(o => o.Lines).Select(l => $"{l.OrderId}, {l.LineNo}, {Text(l.Item)}"),
                cancellation
            )
            .ConfigureAwait(false);
        await InsertAsync(
                "\"Profile\" (\"CustomerId\", \"Bio\")",
                Customers.Where(c => c.Profile is not null).Select(c => $"{c.Id}, {Text(c.Profile!.Bio)}"),
                cancellation
            )
            .ConfigureAwait(false);
        await InsertAsync(
                "\"Note\" (\"Id\", \"CustomerId\")",
                Notes.Select(n => $"{n.Id}, {(n.Customer is { } c ? c.Id.ToString(CultureInfo.InvariantCulture) : "NULL")}"),
                cancellation
            )
            .ConfigureAwait(false);
        await InsertAsync("\"Post\" (\"Id\", \"Title\")", Posts.Select(p => $"{p.Id}, {Text(p.Title)}"), cancellation)
            .ConfigureAwait(false);
        await InsertAsync("\"Tag\" (\"Id\", \"Label\")", Tags.Select(t => $"{t.Id}, {Text(t.Label)}"), cancellation)
            .ConfigureAwait(false);
        await InsertAsync(
                "\"PostTag\" (\"PostsId\", \"TagsId\")",
                Posts.SelectMany(p => p.Tags.Select(t => $"{p.Id}, {t.Id}")),
                cancellation
            )
            .ConfigureAwait(false);
        await InsertAsync(
                "\"JoinLeft\" (\"Id\", \"A\", \"B\")",
                Lefts.Select(l => $"{l.Id}, {Value(l.A)}, {Value(l.B)}"),
                cancellation
            )
            .ConfigureAwait(false);
        await InsertAsync(
                "\"JoinRight\" (\"Id\", \"A\", \"B\")",
                Rights.Select(r => $"{r.Id}, {Value(r.A)}, {Value(r.B)}"),
                cancellation
            )
            .ConfigureAwait(false);
    }

    private Task InsertAsync(string into, IEnumerable<string> rows, CancellationToken cancellation) =>
        Scope.ExecuteAsync(
            $"INSERT INTO {Scope.Ddl(into, into.Replace('"', '`'))} VALUES {string.Join(", ", rows.Select(row => $"({row})"))}",
            cancellation
        );

    // MySQL's datetime(6) takes no ISO 8601 'T' with an offset; it holds the UTC wall clock.
    private string Instant(DateTimeOffset value) =>
        Scope.Ddl(
            value.ToString("O", CultureInfo.InvariantCulture),
            value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture)
        );

    private static string Text(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string Value(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "NULL";
}

/// <summary>
/// The statements a context sends, one per round trip: each Executed line's text but BEGIN's, which the driver sends
/// with the next statement.
/// </summary>
public sealed class StatementLog : ISimpleLogger
{
    private const string Executed = "Executed (";
    private readonly List<string> statements = [];

    /// <summary>How many statements were sent.</summary>
    public int Count
    {
        get
        {
            lock (statements)
                return statements.Count;
        }
    }

    /// <summary>The statements' texts, in the order they were sent.</summary>
    public IReadOnlyList<string> Statements
    {
        get
        {
            lock (statements)
                return [.. statements];
        }
    }

    public string CategoryName => "relationship-queries";

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        if (level != LogLevel.Information || !message.StartsWith(Executed, StringComparison.Ordinal))
            return;
        int end = message.IndexOf("): ", StringComparison.Ordinal);
        string text = end < 0 ? message : message[(end + 3)..];
        if (text == "BEGIN")
            return;
        lock (statements)
            statements.Add(text);
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
    }
}
#endif
