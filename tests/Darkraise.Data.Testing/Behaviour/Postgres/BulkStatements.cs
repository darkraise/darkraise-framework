#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// ExecuteUpdateAsync and ExecuteDeleteAsync against LINQ to Objects over the bank model's seeded rows (BankOracle). Each
// statement runs in a transaction that is rolled back, so the next comparison starts from the seed; the rows are read
// through the transaction's own context, untracked, and compared with the seed's rows after the same change in memory.
public static class BulkStatements
{
    public static async Task Keyed_forms(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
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
                bank => bank.Accounts.FromSql($"SELECT * FROM \"Accounts\"").Where(a => a.Balance > floor),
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
                    bank.Accounts.FromSql(
                            $"""
                            SELECT "Id", "Owner", "Balance" + {shift} AS "Balance", "Status", "Note", "BranchId", "Version", "Region"
                            FROM "Accounts"
                            """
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
                    bank.Branches.FromSql($"SELECT \"Id\", \"Name\", \"Rate\" + {shift} AS \"Rate\" FROM \"Branches\"")
                        .Where(b => b.Name == n)
                        .SelectMany(b => b.Accounts)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation),
                oracle.Branches.Where(b => b.Name == n).SelectMany(b => b.Accounts),
                (a, row) => row with { Balance = a.Balance * rate },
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

    private sealed record PairRow(int Left, int Right, string Label);
}
#endif
