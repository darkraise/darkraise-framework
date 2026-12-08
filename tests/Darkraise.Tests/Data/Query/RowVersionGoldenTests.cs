using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;
using Darkraise.Tests.Data.Saving.Fakes;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Query;

public sealed class RowVersionGoldenTests
{
    private const string Columns =
        "SELECT \"t0\".\"Id\", \"t0\".\"ReplacesId\", \"t0\".\"SeeAlsoId\", \"t0\".\"Tag\", \"t0\".\"Title\","
        + " \"t0\".\"xmin\"::text::bigint AS \"xmin\" FROM \"Documents\" AS \"t0\"";

    private const string UserColumns = "SELECT \"Id\", \"Title\", \"Tag\", \"ReplacesId\", \"SeeAlsoId\" FROM \"Documents\"";

    [Fact]
    public void Equality_casts_the_parameter()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        uint v = 4_000_000_000;

        (string sql, object?[] values) = Statement(bank, bank.Documents.Where(d => d.Version == v));

        Assert.Equal(Columns + " WHERE \"t0\".\"xmin\" = $1::text::xid", sql);
        Assert.Equal([4_000_000_000L], values);
    }

    [Fact]
    public async Task Reads_cast_the_column()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(-1, [])),
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [4_000_000_000L],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [3, 4_000_000_000L],
                    ]
                )
            )
        );
        await using Bank.BankContext scripted = Scripted(source);
        CancellationToken token = TestContext.Current.CancellationToken;

        Assert.Equal(Columns, Statement(bank, bank.Documents).Sql);
        Assert.Equal(Columns, Statement(bank, bank.Documents.AsNoTracking()).Sql);
        Assert.Equal(
            "SELECT \"t0\".\"xmin\"::text::bigint AS \"xmin\" FROM \"Documents\" AS \"t0\"",
            Statement(bank, bank.Documents.Select(d => d.Version)).Sql
        );
        Assert.Null(await scripted.Documents.FindAsync([7], token));
        Assert.Equal([4_000_000_000u], await scripted.Documents.Select(d => d.Version).ToListAsync(token));
        Assert.Equal(
            [(3, 4_000_000_000u)],
            (await scripted.Documents.Select(d => new { d.Id, d.Version }).ToListAsync(token)).Select(d => (d.Id, d.Version))
        );
        Assert.Equal(
            [
                "SELECT \"Id\", \"ReplacesId\", \"SeeAlsoId\", \"Tag\", \"Title\", \"xmin\"::text::bigint"
                    + " FROM \"Documents\" WHERE \"Id\" = $1",
            ],
            source.Sent[0]
        );
    }

    [Fact]
    public async Task Raw_roots_select_it_themselves()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [3, "Deed", "a", null, null],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [3, "Deed", "a", null, null, 4_000_000_000L],
                    ]
                )
            )
        );
        await using Bank.BankContext bank = Scripted(source);
        CancellationToken token = TestContext.Current.CancellationToken;

        InvalidOperationException missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            bank.Documents.FromSqlRaw(UserColumns).ToListAsync(token)
        );
        Bank.Document read = Assert.Single(
            await bank
                .Documents.FromSqlRaw(
                    "SELECT \"Id\", \"Title\", \"Tag\", \"ReplacesId\", \"SeeAlsoId\", \"xmin\"::text::bigint AS \"xmin\""
                        + " FROM \"Documents\""
                )
                .ToListAsync(token)
        );

        Assert.Equal(
            "The result has no column named xmin; PostgreSQL folds an unquoted alias to lower case, so write AS \"xmin\".",
            missing.Message
        );
        Assert.Equal((3, "Deed", 4_000_000_000u), (read.Id, read.Title, read.Version));
    }

    private static Bank.BankContext Scripted(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<Bank.BankContext>().UseProvider(new ScriptedProvider(source)).Options);

    private static (string Sql, object?[] Values) Statement(DbContext context, IQueryable query)
    {
        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(query.Expression, TerminalOperator.ToList)
        );
        return (sql, [.. values]);
    }
}
