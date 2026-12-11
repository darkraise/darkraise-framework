#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using System.Globalization;
using static Darkraise.Data.Testing.Behaviour.Orm.SavingFailures;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Bulk updates whose setters read columns other setters assign (spec §3.7). C# gives every set value the old row:
// PostgreSQL runs each statement as written, and MySQL orders the setters of a single-table UPDATE, or refuses before
// any I/O, which leaves the rows unchanged.
public static class BulkStatements
{
    private static string GroupTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"BulkGroup\" (\"Id\" int PRIMARY KEY, \"Bonus\" int NOT NULL)",
            "CREATE TABLE `BulkGroup` (`Id` int PRIMARY KEY, `Bonus` int NOT NULL)"
        );

    private static string TileTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"BulkTile\" (\"Id\" int PRIMARY KEY, \"A\" int NOT NULL, \"B\" int NOT NULL, \"C\" int NOT NULL, "
                + "\"GroupId\" int NOT NULL REFERENCES \"BulkGroup\" (\"Id\"))",
            "CREATE TABLE `BulkTile` (`Id` int PRIMARY KEY, `A` int NOT NULL, `B` int NOT NULL, `C` int NOT NULL, "
                + "`GroupId` int NOT NULL REFERENCES `BulkGroup` (`Id`))"
        );

    public static async Task Chained_setters(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(GroupTable(scope), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(TileTable(scope), cancellation).ConfigureAwait(false);
        await SeedAsync(scope, cancellation).ConfigureAwait(false);
        await using var db = new BulkContext(scope.Options<BulkContext>());
        int zero = 0;

        int chained = await db
            .BulkTile.Where(t => t.Id > zero)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.A, t => t.A + 1).SetProperty(t => t.B, t => t.A), cancellation)
            .ConfigureAwait(false);
        Check.Equal(3, chained, "the rows the chained update changed");
        Check.Equal("1:2,1,3;2:5,4,6;3:8,7,9", await TilesAsync(scope, cancellation).ConfigureAwait(false), "B holds the old A");

        // Written assigner first: MySQL writes A, then B, then C.
        await db
            .BulkTile.ExecuteUpdateAsync(
                set => set.SetProperty(t => t.C, zero).SetProperty(t => t.B, t => t.C).SetProperty(t => t.A, t => t.B),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            "1:1,3,0;2:4,6,0;3:7,9,0",
            await TilesAsync(scope, cancellation).ConfigureAwait(false),
            "each column holds the old value of the column it was set from"
        );

        Task<int> Swap() =>
            db.BulkTile.ExecuteUpdateAsync(
                set => set.SetProperty(t => t.A, t => t.B).SetProperty(t => t.B, t => t.A),
                cancellation
            );
        if (scope.Provider == "mysql")
        {
            NotSupportedException refused = await Check
                .ThrowsAsync<NotSupportedException>(Swap, "a swap on MySQL")
                .ConfigureAwait(false);
            Check.True(
                refused.Message.Contains("BulkTile.A", StringComparison.Ordinal)
                    && refused.Message.Contains("BulkTile.B", StringComparison.Ordinal),
                "the refusal names both properties"
            );
            Check.Equal(
                "1:1,3,0;2:4,6,0;3:7,9,0",
                await TilesAsync(scope, cancellation).ConfigureAwait(false),
                "the refused swap changes no row"
            );
        }
        else
        {
            Check.Equal(3, await Swap().ConfigureAwait(false), "the rows the swap changed");
            Check.Equal(
                "1:3,1,0;2:6,4,0;3:9,7,0",
                await TilesAsync(scope, cancellation).ConfigureAwait(false),
                "the swap exchanges A and B"
            );
        }
    }

    public static async Task Self_read_beside_others(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(GroupTable(scope), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(TileTable(scope), cancellation).ConfigureAwait(false);
        await SeedAsync(scope, cancellation).ConfigureAwait(false);
        await using var db = new BulkContext(scope.Options<BulkContext>());
        int two = 2;
        int five = 5;

        int changed = await db
            .BulkTile.Where(t => t.Id != two)
            .ExecuteUpdateAsync(
                set => set.SetProperty(t => t.A, t => t.A + 1).SetProperty(t => t.B, t => t.B * two).SetProperty(t => t.C, five),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(2, changed, "the rows the update changed");
        Check.Equal(
            "1:2,4,5;2:4,5,6;3:8,16,5",
            await TilesAsync(scope, cancellation).ConfigureAwait(false),
            "each self-read reads its own old value"
        );

        // A reads itself and B reads A: B is written first on MySQL.
        await db
            .BulkTile.ExecuteUpdateAsync(
                set => set.SetProperty(t => t.A, t => t.A * two).SetProperty(t => t.B, t => t.A),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            "1:4,2,5;2:8,4,6;3:16,8,5",
            await TilesAsync(scope, cancellation).ConfigureAwait(false),
            "B holds the old A beside A's self-read"
        );
    }

    public static async Task Keyed_self_read_and_joined_column(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(GroupTable(scope), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(TileTable(scope), cancellation).ConfigureAwait(false);
        await SeedAsync(scope, cancellation).ConfigureAwait(false);
        await using var db = new BulkContext(scope.Options<BulkContext>());
        int zero = 0;
        int one = 1;

        int joined = await db
            .BulkTile.Where(t => t.Group!.Bonus > zero)
            .ExecuteUpdateAsync(
                set => set.SetProperty(t => t.A, t => t.A + one).SetProperty(t => t.B, t => t.Group!.Bonus),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(2, joined, "the rows the joined update changed");
        Check.Equal(
            "1:2,10,3;2:4,5,6;3:8,10,9",
            await TilesAsync(scope, cancellation).ConfigureAwait(false),
            "a self-read beside a joined column"
        );

        int paged = await db
            .BulkTile.OrderBy(t => t.Id)
            .Take(2)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.C, t => t.C - one), cancellation)
            .ConfigureAwait(false);
        Check.Equal(2, paged, "the rows the paged update changed");
        Check.Equal(
            "1:2,10,2;2:4,5,5;3:8,10,9",
            await TilesAsync(scope, cancellation).ConfigureAwait(false),
            "a paged self-read"
        );

        Task<int> CrossRead() =>
            db
                .BulkTile.OrderBy(t => t.Id)
                .Take(2)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(t => t.A, t => t.A + one).SetProperty(t => t.B, t => t.A),
                    cancellation
                );
        if (scope.Provider == "mysql")
        {
            NotSupportedException refused = await Check
                .ThrowsAsync<NotSupportedException>(CrossRead, "a keyed cross-read on MySQL")
                .ConfigureAwait(false);
            Check.True(
                refused.Message.Contains("BulkTile.B", StringComparison.Ordinal)
                    && refused.Message.Contains("BulkTile.A", StringComparison.Ordinal),
                "the refusal names both properties"
            );
            Check.Equal(
                "1:2,10,2;2:4,5,5;3:8,10,9",
                await TilesAsync(scope, cancellation).ConfigureAwait(false),
                "the refused update changes no row"
            );
        }
        else
        {
            Check.Equal(2, await CrossRead().ConfigureAwait(false), "the rows the keyed cross-read changed");
            Check.Equal(
                "1:3,2,2;2:5,4,5;3:8,10,9",
                await TilesAsync(scope, cancellation).ConfigureAwait(false),
                "B holds the old A in the keyed form"
            );
        }

        int deleted = await db.BulkTile.Where(t => t.Group!.Bonus == zero).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
        Check.Equal(1, deleted, "the rows the keyed delete removed");
        Check.Equal("1,3", await IdsAsync(scope, "BulkTile", cancellation).ConfigureAwait(false), "the rows the delete kept");
    }

    private static async Task SeedAsync(ServerScope scope, CancellationToken cancellation)
    {
        await scope
            .ExecuteAsync($"INSERT INTO {Q(scope, "BulkGroup")} VALUES (1, 10), (2, 0)", cancellation)
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"INSERT INTO {Q(scope, "BulkTile")} VALUES (1, 1, 2, 3, 1), (2, 4, 5, 6, 2), (3, 7, 8, 9, 1)",
                cancellation
            )
            .ConfigureAwait(false);
    }

    // Each row as Id:A,B,C, in key order, joined with semicolons.
    private static async Task<string> TilesAsync(ServerScope scope, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync(
                $"SELECT {Q(scope, "Id")}, {Q(scope, "A")}, {Q(scope, "B")}, {Q(scope, "C")} FROM {Q(scope, "BulkTile")} "
                    + $"ORDER BY {Q(scope, "Id")}",
                cancellation
            )
            .ConfigureAwait(false);
        return string.Join(";", rows.Select(row => Text(row[0]) + ":" + Text(row[1]) + "," + Text(row[2]) + "," + Text(row[3])));

        static string? Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}

public sealed class BulkGroup
{
    public int Id { get; set; }

    public int Bonus { get; set; }
}

public sealed class BulkTile
{
    public int Id { get; set; }

    public int A { get; set; }

    public int B { get; set; }

    public int C { get; set; }

    public int GroupId { get; set; }

    public BulkGroup? Group { get; set; }
}

public sealed class BulkContext(DbContextOptions<BulkContext> options) : DbContext(options)
{
    public DbSet<BulkGroup> BulkGroup => Set<BulkGroup>();

    public DbSet<BulkTile> BulkTile => Set<BulkTile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<BulkTile>().HasOne(t => t.Group).WithMany().HasForeignKey(t => t.GroupId);
    }
}
#endif
