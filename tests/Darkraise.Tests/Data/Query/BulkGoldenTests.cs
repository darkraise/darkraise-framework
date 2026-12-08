using Darkraise.Data;
using Darkraise.Data.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Query;

public sealed class BulkGoldenTests
{
    private const string RaiseAndNote = "UPDATE \"Accounts\" AS \"t0\" SET \"Balance\" = \"t0\".\"Balance\" * $1, \"Note\" = $2";

    [Fact]
    public void Direct_update_and_delete()
    {
        using Bank.BankContext bank = BankOf<BulkGoldenTests>.Offline();
        Bank.AccountStatus s = Bank.AccountStatus.Frozen;
        decimal rate = 1.5m;
        string note = "raised";
        IQueryable<Bank.Account> frozen = bank.Accounts.Where(a => a.Status == s);

        (string sql, IReadOnlyList<object?> values) = Update(bank, frozen, set => Raise(set, rate, note));
        Assert.Equal(RaiseAndNote + " WHERE \"t0\".\"Status\" = $3", sql);
        Assert.Equal([1.5m, "raised", 1], values);

        (sql, values) = Update(bank, bank.Accounts, set => Raise(set, rate, note));
        Assert.Equal(RaiseAndNote, sql);
        Assert.Equal([1.5m, "raised"], values);

        DateTime cutoff = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        (sql, values) = Delete(bank, bank.Entries.Where(e => e.At < cutoff));
        Assert.Equal("DELETE FROM \"Entries\" AS \"t0\" WHERE \"t0\".\"At\" < $1", sql);
        Assert.Equal([cutoff], values);

        (sql, values) = Delete(bank, bank.Entries);
        Assert.Equal("DELETE FROM \"Entries\" AS \"t0\"", sql);
        Assert.Empty(values);

        string filtered = RaiseAndNote + " WHERE \"t0\".\"Status\" = $3";
        Assert.Equal(filtered, Update(bank, frozen.AsNoTracking(), set => Raise(set, rate, note)).Sql);
        Assert.Equal(filtered, Update(bank, frozen.AsSplitQuery(), set => Raise(set, rate, note)).Sql);
        Assert.Equal(filtered, Update(bank, frozen.AsSingleQuery(), set => Raise(set, rate, note)).Sql);
        string deleted = "DELETE FROM \"Accounts\" AS \"t0\" WHERE \"t0\".\"Status\" = $1";
        Assert.Equal(deleted, Delete(bank, frozen).Sql);
        Assert.Equal(deleted, Delete(bank, frozen.AsNoTracking()).Sql);
        Assert.Equal(deleted, Delete(bank, frozen.AsSplitQuery()).Sql);
        Assert.Equal(deleted, Delete(bank, frozen.AsSingleQuery()).Sql);
    }

    [Fact]
    public void Direct_with_subqueries()
    {
        using Bank.BankContext bank = BankOf<BulkGoldenTests>.Offline();
        decimal x = 100m;

        (string sql, IReadOnlyList<object?> values) = Update(
            bank,
            bank.Accounts.Where(a => a.Entries.Any(e => e.Amount > x)),
            set => set.SetProperty(a => a.Balance, a => a.Entries.Sum(e => e.Amount))
        );
        Assert.Equal(
            "UPDATE \"Accounts\" AS \"t0\" SET \"Balance\" ="
                + " (SELECT COALESCE(SUM(\"t2\".\"Amount\"), 0)::numeric FROM \"Entries\" AS \"t2\" WHERE \"t2\".\"AccountId\" = \"t0\".\"Id\")"
                + " WHERE EXISTS (SELECT 1 FROM \"Entries\" AS \"t1\" WHERE \"t1\".\"AccountId\" = \"t0\".\"Id\" AND \"t1\".\"Amount\" > $1)",
            sql
        );
        Assert.Equal([100m], values);

        string region = "north";
        (sql, values) = Update(bank, bank.Accounts, set => set.SetProperty(a => EF.Property<string?>(a, "Region"), region));
        Assert.Equal("UPDATE \"Accounts\" AS \"t0\" SET \"Region\" = $1", sql);
        Assert.Equal(["north"], values);

        (sql, values) = Update(bank, bank.Accounts, set => set.SetProperty(a => a.Status, Bank.AccountStatus.Closed));
        Assert.Equal("UPDATE \"Accounts\" AS \"t0\" SET \"Status\" = $1", sql);
        Assert.Equal([2], values);

        (sql, values) = Update(bank, bank.Accounts, set => set.SetProperty(a => a.Note, (string?)null));
        Assert.Equal("UPDATE \"Accounts\" AS \"t0\" SET \"Note\" = $1", sql);
        Assert.Equal([null], values);

        (sql, values) = Update(bank, bank.Accounts, set => set.SetProperty(a => a.Id, a => a.Id + 1000));
        Assert.Equal("UPDATE \"Accounts\" AS \"t0\" SET \"Id\" = \"t0\".\"Id\" + $1", sql);
        Assert.Equal([1000], values);
    }

    [Fact]
    public void Typed_as_an_equality()
    {
        using Bank.BankContext bank = BankOf<BulkGoldenTests>.Offline();
        QueryCache cache = bank.GetQueries();
        int texts = cache.TextCount;
        DateTime local = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Local);

        Exception compared = Assert.ThrowsAny<Exception>(() =>
            bank.QueryProvider.StatementsForTest(bank.Entries.Where(e => e.At == local).Expression, TerminalOperator.ToList)
        );
        Exception assigned = Assert.ThrowsAny<Exception>(() =>
            Update(bank, bank.Entries, set => set.SetProperty(e => e.At, local))
        );
        Assert.Equal(compared.GetType(), assigned.GetType());
        Assert.Equal(compared.Message, assigned.Message);
        Assert.Contains("Entry.At", assigned.Message, StringComparison.Ordinal);
        Assert.Equal(texts, cache.TextCount);

        DateTime utc = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        (string sql, IReadOnlyList<object?> values) = Update(bank, bank.Entries, set => set.SetProperty(e => e.At, utc));
        Assert.Equal("UPDATE \"Entries\" AS \"t0\" SET \"At\" = $1", sql);
        Assert.Equal([utc], values);

        Assert.Equal(
            "UPDATE \"Accounts\" AS \"t0\" SET \"Note\" = \"t0\".\"Owner\"",
            Update(bank, bank.Accounts, set => set.SetProperty(a => a.Note, a => a.Owner)).Sql
        );
    }

    [Fact]
    public void Cache_and_shape()
    {
        using Bank.BankContext bank = BankOf<BulkGoldenTests>.Offline();
        QueryCache cache = bank.GetQueries();
        Bank.AccountStatus s = Bank.AccountStatus.Open;

        QueryText first = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            Raised(bank, s, 1.5m, "x"),
            TerminalOperator.ExecuteUpdate,
            out object?[] firstSlots
        );
        long hits = cache.Hits;
        s = Bank.AccountStatus.Closed;
        QueryText second = bank.QueryProvider.Executor.Prepare<Bank.Account, int>(
            Raised(bank, s, 2.5m, "y"),
            TerminalOperator.ExecuteUpdate,
            out object?[] secondSlots
        );

        Assert.Same(first, second);
        Assert.Equal(hits + 1, cache.Hits);
        Assert.Equal(RaiseAndNote + " WHERE \"t0\".\"Status\" = $3", first.Sql);
        Assert.Contains(1, cache.TextsPerShape());
        Assert.Contains(1.5m, firstSlots);
        Assert.Contains("x", firstSlots);
        Assert.Contains(2.5m, secondSlots);
        Assert.Contains("y", secondSlots);
        Assert.Equal(
            [2.5m, "y", 2],
            Assert.Single(bank.QueryProvider.StatementsForTest(Raised(bank, s, 2.5m, "y"), TerminalOperator.ExecuteUpdate)).Values
        );

        IQueryable<Bank.Account> ordered = bank.Accounts.Where(a => a.Status == s).OrderBy(a => a.Owner);
        Assert.Equal(RaiseAndNote + " WHERE \"t0\".\"Status\" = $3", Update(bank, ordered, set => Raise(set, 1.5m, "x")).Sql);
        Assert.Equal("DELETE FROM \"Accounts\" AS \"t0\" WHERE \"t0\".\"Status\" = $1", Delete(bank, ordered).Sql);
    }

    [Fact]
    public void Include_is_ignored()
    {
        using Bank.BankContext bank = BankOf<BulkGoldenTests>.Offline();
        decimal floor = 10m;
        string plain = Delete(bank, bank.Accounts.Where(a => a.Balance < floor)).Sql;

        Assert.Equal("DELETE FROM \"Accounts\" AS \"t0\" WHERE \"t0\".\"Balance\" < $1", plain);
        Assert.Equal(plain, Delete(bank, bank.Accounts.Include(a => a.Entries).Where(a => a.Balance < floor)).Sql);
        Assert.Equal(
            plain,
            Delete(bank, bank.Accounts.Include(a => a.Entries.Where(e => e.Amount > floor)).Where(a => a.Balance < floor)).Sql
        );
        Assert.Equal(
            plain,
            Delete(bank, bank.Accounts.Include(a => a.Branch).ThenInclude(b => b!.Accounts).Where(a => a.Balance < floor)).Sql
        );
    }

    [Fact]
    public void Keyless_direct()
    {
        using Bank.BankContext bank = BankOf<BulkGoldenTests>.Offline();
        int n = 2;
        IQueryable<Bank.AuditLine> loud = bank.AuditLines.Where(l => l.Level > n);

        (string sql, IReadOnlyList<object?> values) = Update(bank, loud, set => set.SetProperty(l => l.Text, "kept"));
        Assert.Equal("UPDATE \"AuditLines\" AS \"t0\" SET \"Text\" = $1 WHERE \"t0\".\"Level\" > $2", sql);
        Assert.Equal(["kept", 2], values);

        (sql, values) = Delete(bank, loud);
        Assert.Equal("DELETE FROM \"AuditLines\" AS \"t0\" WHERE \"t0\".\"Level\" > $1", sql);
        Assert.Equal([2], values);
    }

    private static void Raise(UpdateSettersBuilder<Bank.Account> set, decimal rate, string note) =>
        set.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note);

    private static System.Linq.Expressions.Expression Raised(
        Bank.BankContext bank,
        Bank.AccountStatus status,
        decimal rate,
        string note
    )
    {
        var builder = new UpdateSettersBuilder<Bank.Account>();
        Raise(builder, rate, note);
        return builder.Apply(bank.Accounts.Where(a => a.Status == status).Expression);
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

    private static (string Sql, IReadOnlyList<object?> Values) Delete<T>(Bank.BankContext bank, IQueryable<T> source) =>
        Assert.Single(bank.QueryProvider.StatementsForTest(source.Expression, TerminalOperator.ExecuteDelete));
}
