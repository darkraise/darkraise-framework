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
        using Bank.BankContext bank = Bank.BankContext.Offline();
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
        using Bank.BankContext bank = Bank.BankContext.Offline();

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
        using Bank.BankContext bank = Bank.BankContext.Offline();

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
        using Bank.BankContext bank = Bank.BankContext.Offline();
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
        using Bank.BankContext bank = Bank.BankContext.Offline();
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

    private static string Derived(string sql)
    {
        int start = sql.IndexOf(" FROM (", StringComparison.Ordinal);
        return sql[start..sql.LastIndexOf(") AS \"s\"", StringComparison.Ordinal)];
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
