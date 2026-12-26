#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Query;

/// <summary>The arithmetic and whitespace rows' entity: its decimal takes the provider's default type.</summary>
public sealed class Measure
{
    public int Id { get; set; }

    public int Count { get; set; }

    public decimal Amount { get; set; }

    public string Text { get; set; } = "";
}

/// <summary>A context over the <c>Measures</c> table <see cref="SeedAsync"/> creates by hand.</summary>
public sealed class MeasureShop(DbContextOptions<MeasureShop> options) : DbContext(options)
{
    public DbSet<Measure> Measures => Set<Measure>();

    /// <summary>The seeded rows: negative and positive counts, non-terminating decimal quotients and C#'s whitespace.</summary>
    public static IReadOnlyList<Measure> Rows { get; } =
    [
        new()
        {
            Id = 1,
            Count = 7,
            Amount = 10.5m,
            Text = "\t\n\r\v\f x \u3000",
        },
        new()
        {
            Id = 2,
            Count = -7,
            Amount = 2m,
            Text = "\u00A0\u1680\u2000\u2009\u200A\u2028\u2029\u202F\u205F\u0085y z\u00A0",
        },
        new()
        {
            Id = 3,
            Count = 12,
            Amount = 2m,
            Text = "  x",
        },
    ];

    /// <summary>Creates the table in the scope (the provider's default decimal type) and saves <see cref="Rows"/>.</summary>
    public static async Task<MeasureShop> SeedAsync(ServerScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Measures\" (\"Id\" integer PRIMARY KEY, \"Count\" integer NOT NULL, \"Amount\" numeric NOT NULL, \"Text\" text NOT NULL)",
                    "CREATE TABLE `Measures` (`Id` int PRIMARY KEY, `Count` int NOT NULL, `Amount` decimal(65,28) NOT NULL, `Text` longtext NOT NULL)",
                    "CREATE TABLE [Measures] ([Id] int PRIMARY KEY, [Count] int NOT NULL, [Amount] decimal(38,18) NOT NULL, [Text] nvarchar(max) NOT NULL)"
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        await using (var seeding = new MeasureShop(scope.Options<MeasureShop>()))
        {
            seeding.Measures.AddRange(
                Rows.Select(m => new Measure
                {
                    Id = m.Id,
                    Count = m.Count,
                    Amount = m.Amount,
                    Text = m.Text,
                })
            );
            Check.Equal(Rows.Count, await seeding.SaveChangesAsync(cancellationToken).ConfigureAwait(false), "seeded measures");
        }
        return new MeasureShop(scope.Options<MeasureShop>());
    }
}
#endif
