using System.Globalization;
using Darkraise.Data;
using Darkraise.Data.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Query;

public sealed class BulkKeyedGoldenTests
{
    private const string Joined =
        "FROM \"Accounts\" AS \"t0\" LEFT JOIN \"Branches\" AS \"t1\" ON \"t0\".\"BranchId\" = \"t1\".\"Id\"";

    private const string ByKey = " AS \"s\" WHERE \"u\".\"Id\" = \"s\".\"k0\"";

    [Fact]
    public void Set_value_reads_the_target_row()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        string n = "north";
        decimal rate = 1.5m;
        IQueryable<Bank.Account> northern = bank.Accounts.Where(a => a.Branch!.Name == n);
        string keys = " FROM (SELECT \"t0\".\"Id\" AS \"k0\" " + Joined + " WHERE \"t1\".\"Name\" = $2)" + ByKey;

        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            northern,
            set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
        );
        Assert.Equal("UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * $1" + keys, sql);
        Assert.Equal([1.5m, "north"], values);
        Assert.DoesNotContain("\"v0\"", sql, StringComparison.Ordinal);

        (sql, values) = Update(bank, northern, set => set.SetProperty(a => a.Note, a => a.Owner));
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = \"u\".\"Owner\"" + keys.Replace("$2", "$1", StringComparison.Ordinal),
            sql
        );
        Assert.Equal(["north"], values);

        string region = "west";
        (sql, values) = Update(bank, northern, set => set.SetProperty(a => EF.Property<string?>(a, "Region"), region));
        Assert.Equal("UPDATE \"Accounts\" AS \"u\" SET \"Region\" = $1" + keys, sql);
        Assert.Equal(["west", "north"], values);

        (sql, values) = Update(
            bank,
            northern,
            set => set.SetProperty(a => a.Note, a => a.Note == null ? a.Owner : a.Note + EF.Property<string?>(a, "Region"))
        );
        Assert.StartsWith("UPDATE \"Accounts\" AS \"u\" SET \"Note\" = CASE WHEN \"u\".\"Note\" IS NULL", sql);
        string set = sql[..sql.IndexOf(" FROM (", StringComparison.Ordinal)];
        Assert.Contains("\"u\".\"Owner\"", set, StringComparison.Ordinal);
        Assert.Contains("\"u\".\"Region\"", set, StringComparison.Ordinal);
        Assert.DoesNotContain("\"t0\"", set, StringComparison.Ordinal);
        Assert.DoesNotContain("\"s\"", set, StringComparison.Ordinal);
        Assert.EndsWith(keys.Replace("$2", "$1", StringComparison.Ordinal), sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Set_value_reads_a_joined_table()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();

        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            bank.Accounts,
            set => set.SetProperty(a => a.Note, a => a.Branch!.Name)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = \"s\".\"v0\""
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Name\" AS \"v0\" "
                + Joined
                + ")"
                + ByKey,
            sql
        );
        Assert.Empty(values);

        // A required navigation joins INNER, and its column travels the same way.
        (sql, values) = Update(bank, bank.Entries, set => set.SetProperty(e => e.Amount, e => e.Account.Balance));
        Assert.Equal(
            "UPDATE \"Entries\" AS \"u\" SET \"Amount\" = \"s\".\"v0\""
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Balance\" AS \"v0\""
                + " FROM \"Entries\" AS \"t0\" INNER JOIN \"Accounts\" AS \"t1\" ON \"t0\".\"AccountId\" = \"t1\".\"Id\")"
                + ByKey,
            sql
        );
        Assert.Empty(values);
    }

    [Fact]
    public void Set_value_reads_both()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();

        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            bank.Accounts,
            set => set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * \"s\".\"v0\""
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Rate\" AS \"v0\" "
                + Joined
                + ")"
                + ByKey,
            sql
        );
        Assert.Empty(values);
        Assert.DoesNotContain("\"Balance\"", Derived(sql), StringComparison.Ordinal);

        decimal floor = 2m;
        (sql, values) = Update(
            bank,
            bank.Accounts,
            set =>
                set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate)
                    .SetProperty(a => a.Note, a => a.Branch!.Rate > floor ? a.Branch!.Name : a.Owner)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * \"s\".\"v0\","
                + " \"Note\" = CASE WHEN COALESCE(\"s\".\"v0\" > $1, FALSE) THEN \"s\".\"v1\" ELSE \"u\".\"Owner\" END"
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Rate\" AS \"v0\", \"t1\".\"Name\" AS \"v1\" "
                + Joined
                + ")"
                + ByKey,
            sql
        );
        Assert.Equal([2m], values);
        Assert.DoesNotContain("\"Balance\"", Derived(sql), StringComparison.Ordinal);
        Assert.DoesNotContain("\"Owner\"", Derived(sql), StringComparison.Ordinal);
        Assert.DoesNotContain("\"v2\"", sql, StringComparison.Ordinal);

        // A self-join: the same column name is the target's own under "u" and the joined row's under "s".
        string title = "draft";
        (sql, values) = Update(
            bank,
            bank.Documents.Where(d => d.Replaces!.Title == title),
            set => set.SetProperty(d => d.Title, d => d.Replaces!.Title).SetProperty(d => d.Tag, d => d.Title)
        );
        Assert.Equal(
            "UPDATE \"Documents\" AS \"u\" SET \"Title\" = \"s\".\"v0\", \"Tag\" = \"u\".\"Title\""
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Title\" AS \"v0\""
                + " FROM \"Documents\" AS \"t0\" LEFT JOIN \"Documents\" AS \"t1\" ON \"t0\".\"ReplacesId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Title\" = $1)"
                + ByKey,
            sql
        );
        Assert.Equal(["draft"], values);
    }

    [Fact]
    public void Collection_subquery_stays_on_the_target()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        string n = "north";
        IQueryable<Bank.Account> northern = bank.Accounts.Where(a => a.Branch!.Name == n);
        string keys = " FROM (SELECT \"t0\".\"Id\" AS \"k0\" " + Joined + " WHERE \"t1\".\"Name\" = $1)" + ByKey;

        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            northern,
            set => set.SetProperty(a => a.Balance, a => a.Entries.Sum(e => e.Amount))
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" ="
                + " (SELECT COALESCE(SUM(\"t2\".\"Amount\"), 0)::numeric FROM \"Entries\" AS \"t2\""
                + " WHERE \"t2\".\"AccountId\" = \"u\".\"Id\")"
                + keys,
            sql
        );
        Assert.Equal(["north"], values);

        // The subquery reads its own row as it did and the target's through "u"; a navigation read inside it joins there,
        // on the target row's foreign key.
        decimal floor = 10m;
        (sql, values) = Update(
            bank,
            northern,
            set =>
                set.SetProperty(
                    a => a.Balance,
                    a => a.Entries.Where(e => e.Amount > floor && e.Amount > a.Branch!.Rate).Sum(e => e.Amount + a.Balance)
                )
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" ="
                + " (SELECT COALESCE(SUM(\"t2\".\"Amount\" + \"u\".\"Balance\"), 0)::numeric FROM \"Entries\" AS \"t2\""
                + " LEFT JOIN \"Branches\" AS \"t3\" ON \"u\".\"BranchId\" = \"t3\".\"Id\""
                + " WHERE \"t2\".\"AccountId\" = \"u\".\"Id\" AND \"t2\".\"Amount\" > $1 AND \"t2\".\"Amount\" > \"t3\".\"Rate\")"
                + keys.Replace("$1", "$2", StringComparison.Ordinal),
            sql
        );
        Assert.Equal([10m, "north"], values);

        // A collection reached through a joined table is correlated to that table's column, which "s" carries.
        (sql, values) = Update(bank, northern, set => set.SetProperty(a => a.Version, a => a.Branch!.Accounts.Count()));
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Version\" ="
                + " (SELECT COUNT(*)::integer FROM \"Accounts\" AS \"t2\" WHERE \"t2\".\"BranchId\" = \"s\".\"v0\")"
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Id\" AS \"v0\" "
                + Joined
                + " WHERE \"t1\".\"Name\" = $1)"
                + ByKey,
            sql
        );
        Assert.Equal(["north"], values);

        // A subquery of the source's predicate stays in the derived table, correlated to the source's row.
        (sql, values) = Update(
            bank,
            bank.Accounts.Where(a => a.Branch!.Name == n && a.Entries.Any()),
            set => set.SetProperty(a => a.Note, a => a.Owner)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = \"u\".\"Owner\""
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\" "
                + Joined
                + " WHERE \"t1\".\"Name\" = $1"
                + " AND EXISTS (SELECT 1 FROM \"Entries\" AS \"t2\" WHERE \"t2\".\"AccountId\" = \"t0\".\"Id\"))"
                + ByKey,
            sql
        );
        Assert.Equal(["north"], values);
    }

    [Fact]
    public void Parameters_are_numbered_in_text_order()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        string n = "north";
        decimal floor = 10m;
        decimal rate = 1.5m;
        string note = "raised";
        decimal over = 100m;

        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            bank.Accounts.Where(a => a.Branch!.Name == n && a.Balance > floor),
            set =>
                set.SetProperty(a => a.Balance, a => a.Balance * rate)
                    .SetProperty(a => a.Note, note)
                    .SetProperty(a => a.Version, a => a.Entries.Count(e => e.Amount > over))
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * $1, \"Note\" = $2,"
                + " \"Version\" = (SELECT COUNT(*)::integer FROM \"Entries\" AS \"t2\""
                + " WHERE \"t2\".\"AccountId\" = \"u\".\"Id\" AND \"t2\".\"Amount\" > $3)"
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\" "
                + Joined
                + " WHERE \"t1\".\"Name\" = $4 AND \"t0\".\"Balance\" > $5)"
                + ByKey,
            sql
        );
        Assert.Equal([1.5m, "raised", 100m, "north", 10m], values);
    }

    [Theory]
    [InlineData("paged")]
    [InlineData("paged-then-filtered")]
    [InlineData("distinct")]
    [InlineData("concat")]
    [InlineData("union")]
    [InlineData("select-many")]
    [InlineData("raw")]
    [InlineData("pairs")]
    public void Keyed_sources(string row)
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        int skip = 2;
        int take = 3;
        decimal floor = 10m;
        string n = "north";
        Bank.AccountStatus s = Bank.AccountStatus.Frozen;
        IQueryable<Bank.Account> rich = bank.Accounts.Where(a => a.Balance > floor);
        IQueryable<Bank.Account> frozen = bank.Accounts.Where(a => a.Status == s);
        string operands =
            "((SELECT "
            + AccountColumns
            + " FROM \"Accounts\" AS \"t0\" WHERE \"t0\".\"Balance\" > $1) {0} (SELECT "
            + AccountColumns.Replace("\"t0\"", "\"t1\"", StringComparison.Ordinal)
            + " FROM \"Accounts\" AS \"t1\" WHERE \"t1\".\"Status\" = $2)) AS \"t2\"";

        switch (row)
        {
            case "paged":
                Accounts(
                    bank,
                    bank.Accounts.OrderBy(a => a.Id).Skip(skip).Take(take),
                    "\"u\".\"Owner\"",
                    "SELECT \"t0\".\"Id\" AS \"k0\" FROM \"Accounts\" AS \"t0\" ORDER BY \"t0\".\"Id\" LIMIT $1 OFFSET $2",
                    [3L, 2L]
                );
                break;
            case "paged-then-filtered":
                // The page is a derived table of the source, whose columns are still the table's.
                Accounts(
                    bank,
                    bank.Accounts.OrderBy(a => a.Id).Take(take).Where(a => a.Balance > floor),
                    "\"u\".\"Owner\"",
                    "SELECT \"t1\".\"c0\" AS \"k0\" FROM (SELECT "
                        + AccountColumns
                        + " FROM \"Accounts\" AS \"t0\" ORDER BY \"t0\".\"Id\" LIMIT $1) AS \"t1\" WHERE \"t1\".\"c1\" > $2",
                    [3L, 10m]
                );
                break;
            case "distinct":
                Accounts(
                    bank,
                    rich.Distinct(),
                    "\"u\".\"Owner\"",
                    "SELECT DISTINCT \"t0\".\"Id\" AS \"k0\" FROM \"Accounts\" AS \"t0\" WHERE \"t0\".\"Balance\" > $1",
                    [10m]
                );
                break;
            case "concat":
                Accounts(
                    bank,
                    rich.Concat(frozen),
                    "\"u\".\"Owner\"",
                    "SELECT \"t2\".\"c0\" AS \"k0\" FROM " + string.Format(CultureInfo.InvariantCulture, operands, "UNION ALL"),
                    [10m, 1]
                );
                break;
            case "union":
                Accounts(
                    bank,
                    rich.Union(frozen),
                    "\"u\".\"Owner\"",
                    "SELECT \"t2\".\"c0\" AS \"k0\" FROM " + string.Format(CultureInfo.InvariantCulture, operands, "UNION"),
                    [10m, 1]
                );
                break;
            case "select-many":
                Accounts(
                    bank,
                    bank.Branches.Where(b => b.Name == n).SelectMany(b => b.Accounts),
                    "\"u\".\"Owner\"",
                    "SELECT \"t1\".\"Id\" AS \"k0\" FROM \"Branches\" AS \"t0\""
                        + " INNER JOIN \"Accounts\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"BranchId\""
                        + " WHERE \"t0\".\"Name\" = $1",
                    ["north"]
                );
                break;
            case "raw":
                Accounts(
                    bank,
                    bank.Accounts.FromSql($"SELECT * FROM \"Accounts\"").Where(a => a.Balance > floor),
                    "\"s\".\"v0\"",
                    "SELECT \"t0\".\"Id\" AS \"k0\"{0} FROM (SELECT * FROM \"Accounts\") AS \"t0\" WHERE \"t0\".\"Balance\" > $1",
                    [10m],
                    ", \"t0\".\"Owner\" AS \"v0\""
                );
                break;
            default:
                IQueryable<Bank.Pair> pairs = bank.Pairs.OrderBy(p => p.Left).Take(take);
                const string keys =
                    "(SELECT \"t0\".\"Left\" AS \"k0\", \"t0\".\"Right\" AS \"k1\" FROM \"Pairs\" AS \"t0\""
                    + " ORDER BY \"t0\".\"Left\" LIMIT $1) AS \"s\" WHERE \"u\".\"Left\" = \"s\".\"k0\" AND \"u\".\"Right\" = \"s\".\"k1\"";
                (string sql, IReadOnlyList<object?> values) = Update(
                    bank,
                    pairs,
                    set => set.SetProperty(p => p.Label, p => p.Label)
                );
                Assert.Equal("UPDATE \"Pairs\" AS \"u\" SET \"Label\" = \"u\".\"Label\" FROM " + keys, sql);
                Assert.Equal([3L], values);
                (sql, values) = Delete(bank, pairs);
                Assert.Equal("DELETE FROM \"Pairs\" AS \"u\" USING " + keys, sql);
                Assert.Equal([3L], values);
                break;
        }
    }

    [Fact]
    public void Raw_root_values_are_snapshot_values()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        decimal rate = 1.5m;
        decimal floor = 10m;
        IQueryable<Bank.Account> raw = bank.Accounts.FromSql($"SELECT * FROM \"Accounts\"").Where(a => a.Balance > floor);

        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            raw,
            set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"s\".\"v0\" * $1"
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t0\".\"Balance\" AS \"v0\""
                + " FROM (SELECT * FROM \"Accounts\") AS \"t0\" WHERE \"t0\".\"Balance\" > $2)"
                + ByKey,
            sql
        );
        Assert.Equal([1.5m, 10m], values);

        // Every element column a value reads travels, once each, and a subquery is correlated to the root's row.
        (sql, values) = Update(
            bank,
            raw,
            set =>
                set.SetProperty(a => a.Balance, a => a.Balance * rate)
                    .SetProperty(a => a.Note, a => a.Owner)
                    .SetProperty(a => a.Version, a => a.Entries.Count() + a.Version)
        );
        Assert.StartsWith(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"s\".\"v0\" * $1, \"Note\" = \"s\".\"v1\", \"Version\" = ",
            sql,
            StringComparison.Ordinal
        );
        Assert.Contains("WHERE \"t1\".\"AccountId\" = \"s\".\"v2\")", sql, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"u\".",
            sql[..sql.IndexOf(" FROM (SELECT \"t0\"", StringComparison.Ordinal)],
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t0\".\"Balance\" AS \"v0\", \"t0\".\"Owner\" AS \"v1\", \"t0\".\"Id\" AS \"v2\","
                + " \"t0\".\"Version\" AS \"v3\""
                + " FROM (SELECT * FROM \"Accounts\") AS \"t0\" WHERE \"t0\".\"Balance\" > $2)"
                + ByKey,
            sql,
            StringComparison.Ordinal
        );

        // A set operation with such an operand supplies the element's columns too.
        (sql, values) = Update(
            bank,
            bank.Accounts.Where(a => a.Balance > floor).Concat(bank.Accounts.FromSql($"SELECT * FROM \"Accounts\"")),
            set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
        );
        Assert.StartsWith(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"s\".\"v0\" * $1"
                + " FROM (SELECT \"t2\".\"c0\" AS \"k0\", \"t2\".\"c1\" AS \"v0\" FROM ((SELECT ",
            sql,
            StringComparison.Ordinal
        );
        Assert.EndsWith(" FROM (SELECT * FROM \"Accounts\") AS \"t1\")) AS \"t2\")" + ByKey, sql, StringComparison.Ordinal);
        Assert.Equal([1.5m, 10m], values);

        // The same root wrapped by a page is still the root's row.
        int take = 3;
        (sql, values) = Update(
            bank,
            raw.OrderBy(a => a.Id).Take(take).Where(a => a.Owner != null),
            set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"s\".\"v0\" * $1"
                + " FROM (SELECT \"t1\".\"c0\" AS \"k0\", \"t1\".\"c1\" AS \"v0\" FROM (SELECT "
                + AccountColumns
                + " FROM (SELECT * FROM \"Accounts\") AS \"t0\" WHERE \"t0\".\"Balance\" > $2"
                + " ORDER BY \"t0\".\"Id\" LIMIT $3) AS \"t1\" WHERE \"t1\".\"c4\" IS NOT NULL)"
                + ByKey,
            sql
        );
        Assert.Equal([1.5m, 10m, 3L], values);

        // A raw root elsewhere in the source changes nothing: the element's row is the table's.
        string n = "north";
        (sql, values) = Update(
            bank,
            bank.Branches.FromSql($"SELECT * FROM \"Branches\" WHERE \"Name\" = {n}").SelectMany(b => b.Accounts),
            set => set.SetProperty(a => a.Balance, a => a.Balance * rate)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * $1"
                + " FROM (SELECT \"t1\".\"Id\" AS \"k0\""
                + " FROM (SELECT * FROM \"Branches\" WHERE \"Name\" = $2) AS \"t0\""
                + " INNER JOIN \"Accounts\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"BranchId\")"
                + ByKey,
            sql
        );
        Assert.Equal([1.5m, "north"], values);
        Assert.DoesNotContain("\"v0\"", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Paging_warning_and_ordering()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        int take = 3;
        IQueryable<Bank.Account> some = bank.Accounts.Take(take);
        const string warning = "Take without OrderBy in a query of Account: which rows it returns is not determined.";

        QueryText query = bank.QueryProvider.Executor.Prepare<Bank.Account, List<Bank.Account>>(
            some.Expression,
            TerminalOperator.ToList,
            out _
        );
        Assert.Equal(warning, query.PagingWarning);

        var builder = new UpdateSettersBuilder<Bank.Account>();
        builder.SetProperty(a => a.Note, a => a.Owner);
        QueryText update = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            builder.Apply(some.Expression),
            TerminalOperator.ExecuteUpdate,
            out _
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = \"u\".\"Owner\""
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\" FROM \"Accounts\" AS \"t0\" LIMIT $1)"
                + ByKey,
            update.Sql
        );
        Assert.Equal(warning, update.PagingWarning);
        Assert.True(update.ClaimPagingWarning());
        Assert.False(update.ClaimPagingWarning());
        Assert.Same(
            update,
            bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
                builder.Apply(some.Expression),
                TerminalOperator.ExecuteUpdate,
                out _
            )
        );

        QueryText delete = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            some.Expression,
            TerminalOperator.ExecuteDelete,
            out _
        );
        Assert.Equal(warning, delete.PagingWarning);
        Assert.True(delete.ClaimPagingWarning());

        QueryText ordered = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            bank.Accounts.OrderBy(a => a.Id).Take(take).Expression,
            TerminalOperator.ExecuteDelete,
            out _
        );
        Assert.Null(ordered.PagingWarning);

        // An ordering that pages nothing is in neither the derived table nor the statement.
        string n = "north";
        IQueryable<Bank.Account> northern = bank.Accounts.OrderBy(a => a.Owner).Where(a => a.Branch!.Name == n);
        string keys = "(SELECT \"t0\".\"Id\" AS \"k0\" " + Joined + " WHERE \"t1\".\"Name\" = $1)" + ByKey;
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = \"u\".\"Owner\" FROM " + keys,
            Update(bank, northern, set => set.SetProperty(a => a.Note, a => a.Owner)).Sql
        );
        Assert.Equal("DELETE FROM \"Accounts\" AS \"u\" USING " + keys, Delete(bank, northern).Sql);

        // A page keeps its ordering by a joined column inside the derived table, beside the join a set value adds.
        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            bank.Accounts.OrderBy(a => a.Branch!.Name).ThenBy(a => a.Id).Take(take),
            set => set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate)
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * \"s\".\"v0\""
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Rate\" AS \"v0\" "
                + Joined
                + " ORDER BY \"t1\".\"Name\" NULLS FIRST, \"t0\".\"Id\" LIMIT $1)"
                + ByKey,
            sql
        );
        Assert.Equal([3L], values);
    }

    [Fact]
    public void Keyed_cache()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        QueryCache cache = bank.GetQueries();

        QueryText first = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            Paged(bank, 2, 3, 1.5m),
            TerminalOperator.ExecuteUpdate,
            out object?[] firstSlots
        );
        long hits = cache.Hits;
        QueryText second = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            Paged(bank, 4, 5, 2.5m),
            TerminalOperator.ExecuteUpdate,
            out object?[] secondSlots
        );

        Assert.Same(first, second);
        Assert.Equal(hits + 1, cache.Hits);
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"u\".\"Balance\" * $1"
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\" FROM \"Accounts\" AS \"t0\" ORDER BY \"t0\".\"Id\" LIMIT $2 OFFSET $3)"
                + ByKey,
            first.Sql
        );
        Assert.Contains(1, cache.TextsPerShape());
        Assert.Contains(1.5m, firstSlots);
        Assert.Contains(2.5m, secondSlots);
        Assert.Equal(
            [2.5m, 5L, 4L],
            Assert.Single(bank.QueryProvider.StatementsForTest(Paged(bank, 4, 5, 2.5m), TerminalOperator.ExecuteUpdate)).Values
        );

        // The delete of the same source is another shape, and its two calls share one text too.
        QueryText delete = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            Page(bank, 2, 3).Expression,
            TerminalOperator.ExecuteDelete,
            out _
        );
        Assert.NotSame(first, delete);
        Assert.Same(
            delete,
            bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
                Page(bank, 4, 5).Expression,
                TerminalOperator.ExecuteDelete,
                out _
            )
        );
    }

    // One set value per SQL node kind the other tests' values leave out: each reads the joined row, or the target's row
    // from inside the node, so a node passed through unread would keep an alias of the source's scope in the SET list.
    [Fact]
    public void Set_value_of_every_node_kind()
    {
        using Bank.BankContext bank = BankOf<BulkKeyedGoldenTests>.Offline();
        string name = " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Name\" AS \"v0\" " + Joined + ")" + ByKey;
        string branch =
            " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t2\".\"Id\" AS \"v0\" FROM \"Accounts\" AS \"t0\""
            + " LEFT JOIN \"Branches\" AS \"t2\" ON \"t0\".\"BranchId\" = \"t2\".\"Id\")"
            + ByKey;
        string balance =
            " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Balance\" AS \"v0\" FROM \"Entries\" AS \"t0\""
            + " INNER JOIN \"Accounts\" AS \"t1\" ON \"t0\".\"AccountId\" = \"t1\".\"Id\")"
            + ByKey;
        string prefix = "N";
        string[] names = ["north", "south"];

        Sets(
            bank,
            bank.Accounts,
            set => set.SetProperty(a => a.Version, a => a.Branch!.Name.Length),
            "UPDATE \"Accounts\" AS \"u\" SET \"Version\" = length(\"s\".\"v0\")" + name
        );
        Sets(
            bank,
            bank.Accounts,
            set => set.SetProperty(a => a.Note, a => a.Branch!.Name.StartsWith(prefix) ? a.Owner : a.Note),
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = CASE WHEN COALESCE(\"s\".\"v0\" LIKE $1, FALSE)"
                + " THEN \"u\".\"Owner\" ELSE \"u\".\"Note\" END"
                + name,
            "N%"
        );
        Sets(
            bank,
            bank.Accounts,
            set => set.SetProperty(a => a.Note, a => names.Contains(a.Branch!.Name) ? a.Owner : a.Note),
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = CASE WHEN COALESCE(\"s\".\"v0\" = ANY($1), FALSE)"
                + " THEN \"u\".\"Owner\" ELSE \"u\".\"Note\" END"
                + name,
            [names]
        );
        Sets(
            bank,
            bank.Accounts,
            set => set.SetProperty(a => a.Balance, a => (decimal)a.Branch!.Id),
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = \"s\".\"v0\"::numeric"
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Id\" AS \"v0\" "
                + Joined
                + ")"
                + ByKey
        );

        // A date part over a subquery that reads the target's row, and a filtered aggregate whose filter reads it.
        Sets(
            bank,
            bank.Accounts,
            set => set.SetProperty(a => a.Version, a => a.Entries.Max(e => e.At).Year + a.Branch!.Id),
            "UPDATE \"Accounts\" AS \"u\" SET \"Version\" = EXTRACT(YEAR FROM (SELECT MAX(\"t1\".\"At\")"
                + " FROM \"Entries\" AS \"t1\" WHERE \"t1\".\"AccountId\" = \"u\".\"Id\") AT TIME ZONE 'UTC')::integer"
                + " + \"s\".\"v0\""
                + branch
        );
        Sets(
            bank,
            bank.Accounts,
            set =>
                set.SetProperty(
                    a => a.Version,
                    a =>
                        a.Entries.GroupBy(e => e.AccountId).Select(g => g.Count(e => e.Amount > a.Balance)).FirstOrDefault()
                        + a.Branch!.Id
                ),
            "UPDATE \"Accounts\" AS \"u\" SET \"Version\" = COALESCE((SELECT"
                + " COUNT(CASE WHEN \"t1\".\"Amount\" > \"u\".\"Balance\" THEN 1 END)::integer"
                + " FROM \"Entries\" AS \"t1\" WHERE \"t1\".\"AccountId\" = \"u\".\"Id\""
                + " GROUP BY \"t1\".\"AccountId\" LIMIT 1), 0) + \"s\".\"v0\""
                + branch
        );

        // A row number, whose columns are the subquery's own.
        int newest = 2;
        Sets(
            bank,
            bank.Accounts,
            set =>
                set.SetProperty(
                    a => a.Balance,
                    a =>
                        a.Branch!.Accounts.SelectMany(other => other.Entries.OrderByDescending(e => e.At).Take(newest))
                            .Sum(e => e.Amount)
                ),
            "UPDATE \"Accounts\" AS \"u\" SET \"Balance\" = (SELECT COALESCE(SUM(\"t4\".\"c2\"), 0)::numeric FROM \"Accounts\" AS \"t2\""
                + " INNER JOIN (SELECT \"t3\".\"Id\" AS \"c0\", \"t3\".\"AccountId\" AS \"c1\", \"t3\".\"Amount\" AS \"c2\","
                + " \"t3\".\"At\" AS \"c3\", ROW_NUMBER() OVER (PARTITION BY \"t3\".\"AccountId\" ORDER BY \"t3\".\"At\" DESC, \"t3\".\"Id\") AS \"rn\""
                + " FROM \"Entries\" AS \"t3\") AS \"t4\" ON \"t2\".\"Id\" = \"t4\".\"c1\" AND \"t4\".\"rn\" <= $1"
                + " WHERE \"t2\".\"BranchId\" = \"s\".\"v0\")"
                + " FROM (SELECT \"t0\".\"Id\" AS \"k0\", \"t1\".\"Id\" AS \"v0\" "
                + Joined
                + ")"
                + ByKey,
            2L
        );

        Sets(
            bank,
            bank.Entries,
            set => set.SetProperty(e => e.Amount, e => e.At.Year * e.Account.Balance),
            "UPDATE \"Entries\" AS \"u\" SET \"Amount\" = EXTRACT(YEAR FROM \"u\".\"At\" AT TIME ZONE 'UTC')::integer::numeric"
                + " * \"s\".\"v0\""
                + balance
        );
        Sets(
            bank,
            bank.Entries,
            set => set.SetProperty(e => e.At, e => e.At.Date).SetProperty(e => e.Amount, e => e.Account.Balance),
            "UPDATE \"Entries\" AS \"u\" SET \"At\" = date_trunc('day', \"u\".\"At\", 'UTC'), \"Amount\" = \"s\".\"v0\"" + balance
        );
    }

    private const string AccountColumns =
        "\"t0\".\"Id\" AS \"c0\", \"t0\".\"Balance\" AS \"c1\", \"t0\".\"BranchId\" AS \"c2\", \"t0\".\"Note\" AS \"c3\","
        + " \"t0\".\"Owner\" AS \"c4\", \"t0\".\"Region\" AS \"c5\", \"t0\".\"Status\" AS \"c6\", \"t0\".\"Version\" AS \"c7\"";

    // One keyed source of accounts as an update and as a delete: the derived table is the same but for the value column.
    private static void Accounts(
        Bank.BankContext bank,
        IQueryable<Bank.Account> source,
        string owner,
        string derived,
        object?[] values,
        string carried = ""
    )
    {
        (string sql, IReadOnlyList<object?> sent) = Update(bank, source, set => set.SetProperty(a => a.Note, a => a.Owner));
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"u\" SET \"Note\" = "
                + owner
                + " FROM ("
                + derived.Replace("{0}", carried, StringComparison.Ordinal)
                + ")"
                + ByKey,
            sql
        );
        Assert.Equal(values, sent);

        (sql, sent) = Delete(bank, source);
        Assert.Equal(
            "DELETE FROM \"Accounts\" AS \"u\" USING (" + derived.Replace("{0}", "", StringComparison.Ordinal) + ")" + ByKey,
            sql
        );
        Assert.Equal(values, sent);
    }

    private static IQueryable<Bank.Account> Page(Bank.BankContext bank, int skip, int take) =>
        bank.Accounts.OrderBy(a => a.Id).Skip(skip).Take(take);

    private static System.Linq.Expressions.Expression Paged(Bank.BankContext bank, int skip, int take, decimal rate)
    {
        var builder = new UpdateSettersBuilder<Bank.Account>();
        builder.SetProperty(a => a.Balance, a => a.Balance * rate);
        return builder.Apply(Page(bank, skip, take).Expression);
    }

    private static (string Sql, IReadOnlyList<object?> Values) Delete<T>(Bank.BankContext bank, IQueryable<T> source) =>
        Assert.Single(bank.QueryProvider.StatementsForTest(source.Expression, TerminalOperator.ExecuteDelete));

    private static string Derived(string sql)
    {
        int start = sql.IndexOf(" FROM (", StringComparison.Ordinal);
        return sql[start..sql.LastIndexOf(") AS \"s\"", StringComparison.Ordinal)];
    }

    private static void Sets<T>(
        Bank.BankContext bank,
        IQueryable<T> source,
        Action<UpdateSettersBuilder<T>> set,
        string expected,
        params object?[] values
    )
    {
        (string sql, IReadOnlyList<object?> sent) = Update(bank, source, set);
        Assert.Equal(expected, sql);
        Assert.Equal(values, sent);
    }

    private static (string Sql, IReadOnlyList<object?> Values) Update<T>(
        Bank.BankContext bank,
        IQueryable<T> source,
        Action<UpdateSettersBuilder<T>> set
    )
    {
        var builder = new UpdateSettersBuilder<T>();
        set(builder);
        return Assert.Single(
            bank.QueryProvider.StatementsForTest(builder.Apply(source.Expression), TerminalOperator.ExecuteUpdate)
        );
    }
}
