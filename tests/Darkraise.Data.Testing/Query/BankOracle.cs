#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Behaviour.Orm;
#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Behaviour.Postgres;
#endif
using Concurrency = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Query;

/// <summary>
/// A server scope holding the bank model's tables and the view <c>AccountView</c>, seeded through a context with the same rows
/// this oracle holds in memory with their navigations set, for the concurrency, property-value, savepoint and bulk rows.
/// The rows hold two branches with different rates; accounts with and without a branch, with and without entries, in each
/// status, with NULL and non-NULL notes, three of them in one branch; entries on both sides of <see cref="CutOff"/>;
/// documents with NULL and non-NULL tags and no cycle; four pairs and three audit lines.
/// </summary>
public sealed class BankOracle : IAsyncDisposable
{
    private BankOracle(ServerScope scope)
    {
        Scope = scope;
        Branches =
        [
            new()
            {
                Id = 1,
                Name = "North",
                Rate = 0.02m,
            },
            new()
            {
                Id = 2,
                Name = "South",
                Rate = 0.05m,
            },
        ];
        // (owner, balance, status, note, branch)
        (string Owner, decimal Balance, Concurrency.AccountStatus Status, string? Note, int? Branch)[] accounts =
        [
            ("Ann", 100m, Concurrency.AccountStatus.Open, "vip", 1),
            ("Bob", 250.5m, Concurrency.AccountStatus.Frozen, null, 1),
            ("Cid", 0m, Concurrency.AccountStatus.Closed, "dormant", 1),
            ("Dee", 75m, Concurrency.AccountStatus.Open, null, 2),
            ("Eve", 10m, Concurrency.AccountStatus.Open, null, null),
        ];
        Accounts =
        [
            .. accounts.Select(
                (a, i) =>
                    new Concurrency.Account
                    {
                        Id = i + 1,
                        Owner = a.Owner,
                        Balance = a.Balance,
                        Status = a.Status,
                        Note = a.Note,
                        BranchId = a.Branch,
                        Branch = a.Branch is { } b ? Branches[b - 1] : null,
                    }
            ),
        ];
        foreach (Concurrency.Account account in Accounts)
            account.Branch?.Accounts.Add(account);
        // (account, amount, at in UTC)
        (int Account, decimal Amount, DateTime At)[] entries =
        [
            (1, 50m, Utc(2026, 1, 10)),
            (1, 50m, Utc(2026, 6, 10)),
            (2, 250.5m, Utc(2026, 3, 1)),
            (4, 75m, Utc(2026, 7, 1)),
        ];
        Entries =
        [
            .. entries.Select(
                (e, i) =>
                    new Concurrency.Entry
                    {
                        Id = i + 1,
                        AccountId = e.Account,
                        Account = Accounts[e.Account - 1],
                        Amount = e.Amount,
                        At = e.At,
                    }
            ),
        ];
        foreach (Concurrency.Entry entry in Entries)
            entry.Account.Entries.Add(entry);
        Documents =
        [
            new()
            {
                Id = 1,
                Title = "Charter",
                Tag = "a",
            },
            new()
            {
                Id = 2,
                Title = "Bylaws",
                ReplacesId = 1,
            },
            new()
            {
                Id = 3,
                Title = "Minutes",
                Tag = "b",
                SeeAlsoId = 1,
            },
        ];
        Documents[1].Replaces = Documents[0];
        Documents[2].SeeAlso = Documents[0];
        Pairs =
        [
            .. new[] { (1, 1, "a"), (1, 2, "b"), (2, 1, "c"), (2, 2, "d") }.Select(p => new Concurrency.Pair
            {
                Left = p.Item1,
                Right = p.Item2,
                Label = p.Item3,
            }),
        ];
        AuditLines =
        [
            new() { Text = "open", Level = 1 },
            new() { Text = "move", Level = 2 },
            new() { Text = "close", Level = 3 },
        ];
    }

    /// <summary>The instant the entries are seeded on both sides of.</summary>
    public static DateTime CutOff { get; } = Utc(2026, 4, 1);

    /// <summary>The scope the tables are in.</summary>
    public ServerScope Scope { get; }

#if DATA_DRIVER_POSTGRES
    /// <summary>The PostgreSQL schema behind the scope, for rows that stay PostgreSQL's alone.</summary>
    public SchemaScope PostgresScope => ((PostgresServerScope)Scope).Schema;
#endif
    /// <summary>The seeded branches, with their accounts.</summary>
    public IReadOnlyList<Concurrency.Branch> Branches { get; }

    /// <summary>The seeded accounts, with their branches and entries; every <c>Version</c> is 0 and every <c>Region</c> NULL.</summary>
    public IReadOnlyList<Concurrency.Account> Accounts { get; }

    /// <summary>The seeded entries, with their accounts.</summary>
    public IReadOnlyList<Concurrency.Entry> Entries { get; }

    /// <summary>The seeded documents, with their references; each <c>Version</c> is the one the seed's save read back.</summary>
    public IReadOnlyList<Concurrency.Document> Documents { get; }

    /// <summary>The seeded pairs.</summary>
    public IReadOnlyList<Concurrency.Pair> Pairs { get; }

    /// <summary>The seeded audit lines, inserted with SQL because a keyless type is never saved.</summary>
    public IReadOnlyList<Concurrency.AuditLine> AuditLines { get; }

    /// <summary>Creates the scope, its tables and the view, and saves every seeded row.</summary>
    public static async Task<BankOracle> CreateAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        var oracle = new BankOracle(await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false));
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

    /// <summary>
    /// A new bank context over the scope; on PostgreSQL <paramref name="chained"/> false sends a round trip per save
    /// level, and MySQL, which never chains, ignores it.
    /// </summary>
    public Concurrency.BankContext Bank(bool chained = true)
    {
#if DATA_DRIVER_POSTGRES
        if (Scope is PostgresServerScope postgres)
            return new(
                new DbContextOptionsBuilder<Concurrency.BankContext>()
                    .UsePostgres(postgres.Schema.Source, options => options.UseChainedSaves(chained))
                    .Options
            );
#endif
        return new(Scope.Options<Concurrency.BankContext>());
    }

    /// <summary>A second driver connection on the scope, for a row that needs two sessions.</summary>
    public ValueTask<DatabaseConnection> Connection(CancellationToken cancellationToken) =>
        Scope.Source.OpenConnectionAsync(cancellationToken);

    /// <summary>The accounts' rows, untracked, ordered by key.</summary>
    public async Task<List<Concurrency.Account>> ReadAccountsAsync(CancellationToken cancellationToken)
    {
        await using Concurrency.BankContext bank = Bank();
        return await bank.Accounts.AsNoTracking().OrderBy(a => a.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The entries' rows, untracked, ordered by key.</summary>
    public async Task<List<Concurrency.Entry>> ReadEntriesAsync(CancellationToken cancellationToken)
    {
        await using Concurrency.BankContext bank = Bank();
        return await bank.Entries.AsNoTracking().OrderBy(e => e.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The documents' rows, untracked, ordered by key.</summary>
    public async Task<List<Concurrency.Document>> ReadDocumentsAsync(CancellationToken cancellationToken)
    {
        await using Concurrency.BankContext bank = Bank();
        return await bank.Documents.AsNoTracking().OrderBy(d => d.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The pairs' rows, untracked, ordered by key.</summary>
    public async Task<List<Concurrency.Pair>> ReadPairsAsync(CancellationToken cancellationToken)
    {
        await using Concurrency.BankContext bank = Bank();
        return await bank
            .Pairs.AsNoTracking()
            .OrderBy(p => p.Left)
            .ThenBy(p => p.Right)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The same elements, each as many times, in any order.</summary>
    public static void SameRows<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what) =>
        QueryOracle.SameRows(expected, actual, what);

    public ValueTask DisposeAsync() => Scope.DisposeAsync();

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private async Task SeedAsync(CancellationToken cancellation)
    {
        await using (Concurrency.BankContext bank = Bank())
        {
            await bank.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
            bank.Branches.AddRange(Branches);
            bank.Accounts.AddRange(Accounts);
            bank.Entries.AddRange(Entries);
            bank.Documents.AddRange(Documents);
            bank.Pairs.AddRange(Pairs);
            await bank.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        await Scope
            .ExecuteAsync(
                Scope.Ddl(
                    "INSERT INTO \"AuditLines\" (\"Text\", \"Level\") VALUES ('open', 1), ('move', 2), ('close', 3)",
                    "INSERT INTO `AuditLines` (`Text`, `Level`) VALUES ('open', 1), ('move', 2), ('close', 3)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await Scope
            .ExecuteAsync(
                Scope.Ddl(
                    "CREATE VIEW \"AccountView\" AS SELECT \"Id\", \"Balance\" FROM \"Accounts\"",
                    "CREATE VIEW `AccountView` AS SELECT `Id`, `Balance` FROM `Accounts`"
                ),
                cancellation
            )
            .ConfigureAwait(false);
    }
}
#endif
