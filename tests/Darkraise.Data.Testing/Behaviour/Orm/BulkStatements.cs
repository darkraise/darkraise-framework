#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using static Darkraise.Data.Testing.Behaviour.Orm.SavingFailures;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Bulk updates whose setters read columns other setters assign (spec §3.7). C# gives every set value the old row:
// PostgreSQL runs each statement as written, and MySQL orders the setters of a single-table UPDATE, or refuses before
// any I/O, which leaves the rows unchanged.
public static class BulkStatements
{
    private static string GroupTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"BulkGroup\" (\"Id\" int PRIMARY KEY, \"Bonus\" int NOT NULL)",
            "CREATE TABLE `BulkGroup` (`Id` int PRIMARY KEY, `Bonus` int NOT NULL)",
            "CREATE TABLE [BulkGroup] ([Id] int PRIMARY KEY, [Bonus] int NOT NULL)"
        );

    private static string TileTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"BulkTile\" (\"Id\" int PRIMARY KEY, \"A\" int NOT NULL, \"B\" int NOT NULL, \"C\" int NOT NULL, "
                + "\"GroupId\" int NOT NULL REFERENCES \"BulkGroup\" (\"Id\"))",
            "CREATE TABLE `BulkTile` (`Id` int PRIMARY KEY, `A` int NOT NULL, `B` int NOT NULL, `C` int NOT NULL, "
                + "`GroupId` int NOT NULL REFERENCES `BulkGroup` (`Id`))",
            "CREATE TABLE [BulkTile] ([Id] int PRIMARY KEY, [A] int NOT NULL, [B] int NOT NULL, [C] int NOT NULL, "
                + "[GroupId] int NOT NULL REFERENCES [BulkGroup] ([Id]))"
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
        if (scope.By(postgres: false, mysql: true, sqlserver: false))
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
        if (scope.By(postgres: false, mysql: true, sqlserver: false))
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

    public static async Task Direct_forms(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        Bank.AccountStatus open = Bank.AccountStatus.Open;
        decimal rate = 1.5m;
        string note = "bulk";

        await UpdatedAsync(
                oracle,
                "an update under a filter",
                bank =>
                    bank.Accounts.Where(a => a.Status == open)
                        .ExecuteUpdateAsync(
                            set => set.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note),
                            cancellation
                        ),
                oracle.Accounts.Where(a => a.Status == open),
                (a, row) => row with { Balance = a.Balance * rate, Note = note },
                cancellation
            )
            .ConfigureAwait(false);
        await UpdatedAsync(
                oracle,
                "an update with no filter",
                bank =>
                    bank.Accounts.ExecuteUpdateAsync(
                        set => set.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note),
                        cancellation
                    ),
                oracle.Accounts,
                (a, row) => row with { Balance = a.Balance * rate, Note = note },
                cancellation
            )
            .ConfigureAwait(false);
        decimal none = -1m;
        await UpdatedAsync(
                oracle,
                "an update that matches no row",
                bank =>
                    bank.Accounts.Where(a => a.Balance < none)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Note, note), cancellation),
                oracle.Accounts.Where(a => a.Balance < none),
                (_, row) => row with { Note = note },
                cancellation
            )
            .ConfigureAwait(false);

        DateTime cutOff = BankOracle.CutOff;
        await EntriesDeletedAsync(
                oracle,
                "a delete under a filter",
                bank => bank.Entries.Where(e => e.At < cutOff).ExecuteDeleteAsync(cancellation),
                oracle.Entries.Where(e => e.At < cutOff),
                cancellation
            )
            .ConfigureAwait(false);
        await EntriesDeletedAsync(
                oracle,
                "a delete with no filter",
                bank => bank.Entries.ExecuteDeleteAsync(cancellation),
                oracle.Entries,
                cancellation
            )
            .ConfigureAwait(false);
        decimal huge = 1_000_000m;
        await EntriesDeletedAsync(
                oracle,
                "a delete that matches no row",
                bank => bank.Entries.Where(e => e.Amount > huge).ExecuteDeleteAsync(cancellation),
                oracle.Entries.Where(e => e.Amount > huge),
                cancellation
            )
            .ConfigureAwait(false);

        decimal x = 60m;
        Check.True(
            oracle.Accounts.Any(a => a.Entries.Count == 0) && oracle.Accounts.Any(a => a.Entries.Any(e => e.Amount <= x)),
            "the seed holds accounts with no entry and with only small entries"
        );
        await UpdatedAsync(
                oracle,
                "an update under a collection subquery",
                bank =>
                    bank.Accounts.Where(a => a.Entries.Any(e => e.Amount > x))
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Note, note), cancellation),
                oracle.Accounts.Where(a => a.Entries.Any(e => e.Amount > x)),
                (_, row) => row with { Note = note },
                cancellation
            )
            .ConfigureAwait(false);
        decimal bonus = 1m;
        await UpdatedAsync(
                oracle,
                "a set value that sums a collection",
                bank =>
                    bank.Accounts.ExecuteUpdateAsync(
                        set => set.SetProperty(a => a.Balance, a => a.Entries.Sum(e => e.Amount) + bonus),
                        cancellation
                    ),
                oracle.Accounts,
                (a, row) => row with { Balance = a.Entries.Sum(e => e.Amount) + bonus },
                cancellation
            )
            .ConfigureAwait(false);
        await UpdatedAsync(
                oracle,
                "a sum as the set value under a collection subquery",
                bank =>
                    bank.Accounts.Where(a => !a.Entries.Any(e => e.Amount > x))
                        .ExecuteUpdateAsync(
                            set => set.SetProperty(a => a.Balance, a => a.Balance + a.Entries.Sum(e => e.Amount)),
                            cancellation
                        ),
                oracle.Accounts.Where(a => !a.Entries.Any(e => e.Amount > x)),
                (a, row) => row with { Balance = a.Balance + a.Entries.Sum(e => e.Amount) },
                cancellation
            )
            .ConfigureAwait(false);
        await DeletedAsync(
                oracle,
                "a delete under a collection subquery",
                bank => bank.Accounts.Where(a => a.Entries.Any(e => e.Amount > x)).ExecuteDeleteAsync(cancellation),
                oracle.Accounts.Where(a => a.Entries.Any(e => e.Amount > x)),
                cancellation
            )
            .ConfigureAwait(false);

        string region = "west";
        Bank.AccountStatus frozen = Bank.AccountStatus.Frozen;
        await UpdatedAsync(
                oracle,
                "a shadow property as the target",
                bank =>
                    bank.Accounts.Where(a => a.Status != frozen)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => EF.Property<string?>(a, "Region"), region), cancellation),
                oracle.Accounts.Where(a => a.Status != frozen),
                (_, row) => row with { Region = region },
                cancellation
            )
            .ConfigureAwait(false);
        await UpdatedAsync(
                oracle,
                "a shadow property read by a set value",
                async bank =>
                {
                    await bank
                        .Accounts.Where(a => a.Status != frozen)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => EF.Property<string?>(a, "Region"), region), cancellation)
                        .ConfigureAwait(false);
                    return await bank
                        .Accounts.Where(a => EF.Property<string?>(a, "Region") == region)
                        .ExecuteUpdateAsync(
                            set =>
                                set.SetProperty(a => a.Note, a => EF.Property<string?>(a, "Region"))
                                    .SetProperty(a => EF.Property<string?>(a, "Region"), a => a.Owner),
                            cancellation
                        )
                        .ConfigureAwait(false);
                },
                oracle.Accounts.Where(a => a.Status != frozen),
                (a, row) => row with { Note = region, Region = a.Owner },
                cancellation
            )
            .ConfigureAwait(false);
        Bank.AccountStatus closed = Bank.AccountStatus.Closed;
        await UpdatedAsync(
                oracle,
                "an enum as the set value",
                bank =>
                    bank.Accounts.Where(a => a.Status == open)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, closed), cancellation),
                oracle.Accounts.Where(a => a.Status == open),
                (_, row) => row with { Status = closed },
                cancellation
            )
            .ConfigureAwait(false);
        await UpdatedAsync(
                oracle,
                "an enum computed from the row",
                bank =>
                    bank.Accounts.ExecuteUpdateAsync(
                        set => set.SetProperty(a => a.Status, a => a.Status == open ? frozen : a.Status),
                        cancellation
                    ),
                oracle.Accounts,
                (a, row) => row with { Status = a.Status == open ? frozen : a.Status },
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(
            oracle.Accounts.Any(a => a.Note is not null) && oracle.Accounts.Any(a => a.Note is null),
            "the seed holds NULL and non-NULL notes"
        );
        await UpdatedAsync(
                oracle,
                "a nullable property set to null",
                bank => bank.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Note, (string?)null), cancellation),
                oracle.Accounts,
                (_, row) => row with { Note = null },
                cancellation
            )
            .ConfigureAwait(false);
        await UpdatedAsync(
                oracle,
                "a nullable foreign key set to null under a filter on NULL",
                bank =>
                    bank.Accounts.Where(a => a.Note == null)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.BranchId, (int?)null), cancellation),
                oracle.Accounts.Where(a => a.Note == null),
                (_, row) => row with { BranchId = null },
                cancellation
            )
            .ConfigureAwait(false);

        Bank.Account free = oracle.Accounts.Last(a => a.Entries.Count == 0);
        int id = free.Id;
        int moved = oracle.Accounts.Max(a => a.Id) + 45;
        // SQL Server updates no identity column, and Account's key is one.
        if (oracle.Scope.By(postgres: false, mysql: false, sqlserver: true))
        {
            await using Bank.BankContext bank = oracle.Bank();
            DatabaseServerException refused = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () =>
                        bank
                            .Accounts.Where(a => a.Id == id)
                            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Id, moved), cancellation),
                    "an identity key set to a new value"
                )
                .ConfigureAwait(false);
            Check.Equal(8102, refused.ErrorNumber, "the server's error");
            Check.True(refused.Message.Contains("'Id'", StringComparison.Ordinal), $"it names the column: {refused.Message}");
            Check.Equal(
                1,
                await bank.Accounts.CountAsync(a => a.Id == id, cancellation).ConfigureAwait(false),
                "the account under its key after the refusal"
            );
            return;
        }
        await UpdatedAsync(
                oracle,
                "a key property set to a new value",
                bank =>
                    bank.Accounts.Where(a => a.Id == id)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Id, moved), cancellation),
                oracle.Accounts.Where(a => a.Id == id),
                (_, row) => row with { Id = moved },
                cancellation
            )
            .ConfigureAwait(false);
        int step = 100;
        await UpdatedAsync(
                oracle,
                "a key property computed from the row",
                bank =>
                    bank.Accounts.Where(a => !a.Entries.Any())
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Id, a => a.Id + step), cancellation),
                oracle.Accounts.Where(a => a.Entries.Count == 0),
                (a, row) => row with { Id = a.Id + step },
                cancellation
            )
            .ConfigureAwait(false);
    }

    public static async Task Include_and_keyless(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        decimal ceiling = 50m;
        decimal x = 60m;
        IEnumerable<Bank.Account> small = oracle.Accounts.Where(a => a.Balance < ceiling);
        Check.True(small.Any() && small.All(a => a.Entries.Count == 0), "the accounts the deletes select hold no entries");

        await DeletedAsync(
                oracle,
                "a delete over a source with an Include",
                bank => bank.Accounts.Include(a => a.Entries).Where(a => a.Balance < ceiling).ExecuteDeleteAsync(cancellation),
                small,
                cancellation
            )
            .ConfigureAwait(false);
        await DeletedAsync(
                oracle,
                "a delete over a source with a filtered Include",
                bank =>
                    bank.Accounts.Include(a => a.Entries.Where(e => e.Amount > x))
                        .Where(a => a.Balance < ceiling)
                        .ExecuteDeleteAsync(cancellation),
                small,
                cancellation
            )
            .ConfigureAwait(false);
        await DeletedAsync(
                oracle,
                "a delete over a source with two Includes",
                bank =>
                    bank.Accounts.Include(a => a.Branch)
                        .Include(a => a.Entries)
                        .Where(a => a.Balance < ceiling)
                        .ExecuteDeleteAsync(cancellation),
                small,
                cancellation
            )
            .ConfigureAwait(false);
        string note = "seen";
        await UpdatedAsync(
                oracle,
                "an update over a source with an Include",
                bank =>
                    bank.Accounts.Include(a => a.Entries)
                        .Where(a => a.Balance < ceiling)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Note, note), cancellation),
                small,
                (_, row) => row with { Note = note },
                cancellation
            )
            .ConfigureAwait(false);

        int level = 1;
        string suffix = "!";
        await AuditLinesAsync(
                oracle,
                "an update of the keyless type under a filter",
                bank =>
                    bank.AuditLines.Where(l => l.Level > level)
                        .ExecuteUpdateAsync(
                            set =>
                                set.SetProperty(l => l.Text, l => l.Text + suffix).SetProperty(l => l.Level, l => l.Level * 10),
                            cancellation
                        ),
                oracle.AuditLines.Where(l => l.Level > level),
                l => new AuditRow(l.Text + suffix, l.Level * 10),
                cancellation
            )
            .ConfigureAwait(false);
        await AuditLinesAsync(
                oracle,
                "an update of the keyless type with no filter",
                bank => bank.AuditLines.ExecuteUpdateAsync(set => set.SetProperty(l => l.Text, suffix), cancellation),
                oracle.AuditLines,
                l => new AuditRow(suffix, l.Level),
                cancellation
            )
            .ConfigureAwait(false);
        await AuditLinesAsync(
                oracle,
                "a delete of the keyless type under a filter",
                bank => bank.AuditLines.Where(l => l.Level > level).ExecuteDeleteAsync(cancellation),
                oracle.AuditLines.Where(l => l.Level > level),
                null,
                cancellation
            )
            .ConfigureAwait(false);
        await AuditLinesAsync(
                oracle,
                "a delete of the keyless type with no filter",
                bank => bank.AuditLines.ExecuteDeleteAsync(cancellation),
                oracle.AuditLines,
                null,
                cancellation
            )
            .ConfigureAwait(false);
    }

    // An update of accounts: the rows `hit` selects in memory take `change`, every other row and every entry stays.
    private static Task UpdatedAsync(
        BankOracle oracle,
        string what,
        Func<Bank.BankContext, Task<int>> statement,
        IEnumerable<Bank.Account> hit,
        Func<Bank.Account, AccountRow, AccountRow> change,
        CancellationToken cancellation
    )
    {
        HashSet<Bank.Account> touched = [.. hit];
        return RunAsync(
            oracle,
            what,
            statement,
            touched.Count,
            oracle.Accounts.Select(a => touched.Contains(a) ? change(a, AccountRow.Of(a)) : AccountRow.Of(a)),
            oracle.Entries.Select(EntryRow.Of),
            cancellation
        );
    }

    // A delete of accounts: the rows `hit` selects in memory go, and their entries with them (the foreign key cascades).
    private static Task DeletedAsync(
        BankOracle oracle,
        string what,
        Func<Bank.BankContext, Task<int>> statement,
        IEnumerable<Bank.Account> hit,
        CancellationToken cancellation
    )
    {
        HashSet<Bank.Account> touched = [.. hit];
        return RunAsync(
            oracle,
            what,
            statement,
            touched.Count,
            oracle.Accounts.Where(a => !touched.Contains(a)).Select(a => AccountRow.Of(a)),
            oracle.Entries.Where(e => !touched.Contains(e.Account)).Select(EntryRow.Of),
            cancellation
        );
    }

    private static Task EntriesDeletedAsync(
        BankOracle oracle,
        string what,
        Func<Bank.BankContext, Task<int>> statement,
        IEnumerable<Bank.Entry> hit,
        CancellationToken cancellation
    )
    {
        HashSet<Bank.Entry> touched = [.. hit];
        return RunAsync(
            oracle,
            what,
            statement,
            touched.Count,
            oracle.Accounts.Select(a => AccountRow.Of(a)),
            oracle.Entries.Where(e => !touched.Contains(e)).Select(EntryRow.Of),
            cancellation
        );
    }

    private static async Task RunAsync(
        BankOracle oracle,
        string what,
        Func<Bank.BankContext, Task<int>> statement,
        int count,
        IEnumerable<AccountRow> accounts,
        IEnumerable<EntryRow> entries,
        CancellationToken cancellation
    )
    {
        await using Bank.BankContext bank = oracle.Bank();
        await using IDbContextTransaction transaction = await bank
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(count, await statement(bank).ConfigureAwait(false), $"{what}: the returned count");
        // Two queries in key order: a projection into a new object is not available under NativeAOT trimming.
        List<Bank.Account> read = await bank
            .Accounts.AsNoTracking()
            .OrderBy(a => a.Id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        List<string?> regions = await bank
            .Accounts.OrderBy(a => a.Id)
            .Select(a => EF.Property<string?>(a, "Region"))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        BankOracle.SameRows(
            accounts,
            read.Zip(regions, (a, region) => AccountRow.Of(a) with { Region = region }),
            $"{what}: the accounts"
        );
        List<Bank.Entry> kept = await bank.Entries.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(entries, kept.Select(EntryRow.Of), $"{what}: the entries");
        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
    }

    // `change` null deletes the audit lines `hit` selects.
    private static async Task AuditLinesAsync(
        BankOracle oracle,
        string what,
        Func<Bank.BankContext, Task<int>> statement,
        IEnumerable<Bank.AuditLine> hit,
        Func<Bank.AuditLine, AuditRow>? change,
        CancellationToken cancellation
    )
    {
        HashSet<Bank.AuditLine> touched = [.. hit];
        IEnumerable<AuditRow> expected = oracle
            .AuditLines.Where(l => change is not null || !touched.Contains(l))
            .Select(l => touched.Contains(l) ? change!(l) : new AuditRow(l.Text, l.Level));
        await using Bank.BankContext bank = oracle.Bank();
        await using IDbContextTransaction transaction = await bank
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(touched.Count, await statement(bank).ConfigureAwait(false), $"{what}: the returned count");
        List<Bank.AuditLine> read = await bank.AuditLines.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(expected, read.Select(l => new AuditRow(l.Text, l.Level)), $"{what}: the audit lines");
        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
    }

    private sealed record AccountRow(
        int Id,
        string Owner,
        decimal Balance,
        Bank.AccountStatus Status,
        string? Note,
        int? BranchId,
        int Version,
        string? Region
    )
    {
        // Every seeded Region is NULL: the shadow property has no member to read it from.
        public static AccountRow Of(Bank.Account a) =>
            new(a.Id, a.Owner, a.Balance, a.Status, a.Note, a.BranchId, a.Version, null);
    }

    private sealed record EntryRow(int Id, int AccountId, decimal Amount, DateTime At)
    {
        public static EntryRow Of(Bank.Entry e) => new(e.Id, e.AccountId, e.Amount, e.At);
    }

    private sealed record AuditRow(string Text, int Level);

    public static async Task Keyed_forms(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        bool mysql = oracle.Scope.By(postgres: false, mysql: true, sqlserver: false);
        int skip = 1;
        int take = 2;
        decimal floor = 60m;
        decimal rate = 1.5m;
        string n = oracle.Branches[0].Name;
        Bank.AccountStatus frozen = Bank.AccountStatus.Frozen;
        IEnumerable<Bank.Account> rich = oracle.Accounts.Where(a => a.Balance > floor);
        IEnumerable<Bank.Account> cold = oracle.Accounts.Where(a => a.Status == frozen);
        Check.True(rich.Intersect(cold).Any(), "the seed holds an account both operands of the set operations select");

        (string What, Func<Bank.BankContext, IQueryable<Bank.Account>> Source, IEnumerable<Bank.Account> Hit)[] sources =
        [
            (
                "a page",
                bank => bank.Accounts.OrderBy(a => a.Id).Skip(skip).Take(take),
                oracle.Accounts.OrderBy(a => a.Id).Skip(skip).Take(take)
            ),
            (
                "a page then a filter",
                bank => bank.Accounts.OrderBy(a => a.Id).Take(take + 2).Where(a => a.Balance > floor),
                oracle.Accounts.OrderBy(a => a.Id).Take(take + 2).Where(a => a.Balance > floor)
            ),
            ("Distinct", bank => bank.Accounts.Where(a => a.Balance > floor).Distinct(), rich.Distinct()),
            (
                "Concat",
                bank => bank.Accounts.Where(a => a.Balance > floor).Concat(bank.Accounts.Where(a => a.Status == frozen)),
                rich.Concat(cold)
            ),
            (
                "Union",
                bank => bank.Accounts.Where(a => a.Balance > floor).Union(bank.Accounts.Where(a => a.Status == frozen)),
                rich.Union(cold)
            ),
            (
                "SelectMany through a navigation",
                bank => bank.Branches.Where(b => b.Name == n).SelectMany(b => b.Accounts),
                oracle.Branches.Where(b => b.Name == n).SelectMany(b => b.Accounts)
            ),
            (
                "a composed FromSql root",
                bank =>
                    (
                        mysql
                            ? bank.Accounts.FromSql($"SELECT * FROM `Accounts`")
                            : bank.Accounts.FromSql($"SELECT * FROM \"Accounts\"")
                    ).Where(a => a.Balance > floor),
                rich
            ),
            (
                "a navigation filter",
                bank => bank.Accounts.Where(a => a.Branch!.Name == n),
                oracle.Accounts.Where(a => a.Branch?.Name == n)
            ),
        ];
        Check.True(
            oracle.Accounts.Any(a => a.Branch is null) && oracle.Accounts.Count(a => a.Branch?.Name == n) > 1,
            "the seed holds an account with no branch and several of one branch"
        );
        foreach ((string what, Func<Bank.BankContext, IQueryable<Bank.Account>> source, IEnumerable<Bank.Account> hit) in sources)
        {
            await UpdatedAsync(
                    oracle,
                    $"an update over {what}",
                    bank =>
                        source(bank)
                            .ExecuteUpdateAsync(
                                set =>
                                    set.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, a => a.Owner),
                                cancellation
                            ),
                    hit,
                    (a, row) => row with { Balance = a.Balance * rate, Note = a.Owner },
                    cancellation
                )
                .ConfigureAwait(false);
            await DeletedAsync(
                    oracle,
                    $"a delete over {what}",
                    bank => source(bank).ExecuteDeleteAsync(cancellation),
                    hit,
                    cancellation
                )
                .ConfigureAwait(false);
        }

        await PairsAsync(
                oracle,
                "an update over a page of the composite-key type",
                bank =>
                    bank.Pairs.OrderBy(p => p.Left)
                        .ThenBy(p => p.Right)
                        .Skip(skip)
                        .Take(take)
                        .ExecuteUpdateAsync(set => set.SetProperty(p => p.Label, p => p.Label + p.Label), cancellation),
                oracle.Pairs.OrderBy(p => p.Left).ThenBy(p => p.Right).Skip(skip).Take(take),
                p => new PairRow(p.Left, p.Right, p.Label + p.Label),
                cancellation
            )
            .ConfigureAwait(false);
        await PairsAsync(
                oracle,
                "a delete over a page of the composite-key type",
                bank =>
                    bank.Pairs.OrderBy(p => p.Left).ThenBy(p => p.Right).Skip(skip).Take(take).ExecuteDeleteAsync(cancellation),
                oracle.Pairs.OrderBy(p => p.Left).ThenBy(p => p.Right).Skip(skip).Take(take),
                null,
                cancellation
            )
            .ConfigureAwait(false);

        await UpdatedAsync(
                oracle,
                "a set value that reads a joined table",
                async bank =>
                {
                    int orphans = await bank
                        .Accounts.Where(a => a.BranchId == null)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Note, n), cancellation)
                        .ConfigureAwait(false);
                    Check.Equal(
                        oracle.Accounts.Count(a => a.Branch is null),
                        orphans,
                        "the accounts with no branch got a note first"
                    );
                    return await bank
                        .Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Note, a => a.Branch!.Name), cancellation)
                        .ConfigureAwait(false);
                },
                oracle.Accounts,
                (a, row) => row with { Note = a.Branch?.Name },
                cancellation
            )
            .ConfigureAwait(false);
        await UpdatedAsync(
                oracle,
                "a set value that reads the target row and a joined table",
                bank =>
                    bank.Accounts.Where(a => a.BranchId != null)
                        .ExecuteUpdateAsync(
                            set => set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate),
                            cancellation
                        ),
                oracle.Accounts.Where(a => a.Branch is not null),
                (a, row) => row with { Balance = a.Balance * a.Branch!.Rate },
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(
            oracle.Branches.Select(b => b.Rate).Distinct().Count() > 1,
            "the seed's branches have different rates, so a row takes its own branch's"
        );

        decimal step = 7m;
        await UpdatedAsync(
                oracle,
                "an account a Concat holds twice changes once",
                bank =>
                    bank.Accounts.Where(a => a.Balance > floor)
                        .Concat(bank.Accounts.Where(a => a.Balance > floor))
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance + step), cancellation),
                rich.Concat(rich),
                (a, row) => row with { Balance = a.Balance + step },
                cancellation
            )
            .ConfigureAwait(false);

        decimal shift = 1000m;
        await UpdatedAsync(
                oracle,
                "a FromSql root that rewrites a column supplies the set value's operand",
                bank =>
                    (
                        mysql
                            ? bank.Accounts.FromSql(
                                $"""
                                SELECT `Id`, `Owner`, `Balance` + CAST({shift} AS DECIMAL(10, 2)) AS `Balance`, `Status`, `Note`, `BranchId`, `Version`, `Region`
                                FROM `Accounts`
                                """
                            )
                            : bank.Accounts.FromSql(
                                $"""
                                SELECT "Id", "Owner", "Balance" + {shift} AS "Balance", "Status", "Note", "BranchId", "Version", "Region"
                                FROM "Accounts"
                                """
                            )
                    )
                        .Where(a => a.Status == frozen)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation),
                cold,
                (a, row) => row with { Balance = (a.Balance + shift) * rate },
                cancellation
            )
            .ConfigureAwait(false);
        await UpdatedAsync(
                oracle,
                "a FromSql root elsewhere in the source leaves the set value on the target row",
                bank =>
                    (
                        mysql
                            ? bank.Branches.FromSql(
                                $"SELECT `Id`, `Name`, `Rate` + CAST({shift} AS DECIMAL(10, 2)) AS `Rate` FROM `Branches`"
                            )
                            : bank.Branches.FromSql($"SELECT \"Id\", \"Name\", \"Rate\" + {shift} AS \"Rate\" FROM \"Branches\"")
                    )
                        .Where(b => b.Name == n)
                        .SelectMany(b => b.Accounts)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation),
                oracle.Branches.Where(b => b.Name == n).SelectMany(b => b.Accounts),
                (a, row) => row with { Balance = a.Balance * rate },
                cancellation
            )
            .ConfigureAwait(false);
    }

    // `change` null deletes the pairs `hit` selects.
    private static async Task PairsAsync(
        BankOracle oracle,
        string what,
        Func<Bank.BankContext, Task<int>> statement,
        IEnumerable<Bank.Pair> hit,
        Func<Bank.Pair, PairRow>? change,
        CancellationToken cancellation
    )
    {
        HashSet<Bank.Pair> touched = [.. hit];
        IEnumerable<PairRow> expected = oracle
            .Pairs.Where(p => change is not null || !touched.Contains(p))
            .Select(p => touched.Contains(p) ? change!(p) : new PairRow(p.Left, p.Right, p.Label));
        await using Bank.BankContext bank = oracle.Bank();
        await using IDbContextTransaction transaction = await bank
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(touched.Count, await statement(bank).ConfigureAwait(false), $"{what}: the returned count");
        List<Bank.Pair> read = await bank.Pairs.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(expected, read.Select(p => new PairRow(p.Left, p.Right, p.Label)), $"{what}: the pairs");
        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
    }

    private sealed record PairRow(int Left, int Right, string Label);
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
