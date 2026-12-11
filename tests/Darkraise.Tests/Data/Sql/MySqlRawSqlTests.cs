using Darkraise.Data;
using Darkraise.Data.Testing.Model;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Sql;

// Raw SQL on MySQL: a hole is one ? per occurrence, in text order; an array hole has no MySQL form.
public sealed class MySqlRawSqlTests
{
    [Fact]
    public async Task Holes_and_arrays()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(0, [])));
        await using var context = new SchemaContext(Scripted.Options<SchemaContext>(source, mySql: true));
        // The scripted reader takes its column names from double-quoted select items; the text never reaches a server.
        int a = 1;
        int b = 2;

        await context
            .Shelves.FromSql($"""SELECT "Id", "Ref", "Name" FROM Shelf WHERE Id = {a} OR Id = {b} OR Id = {a}""")
            .ToListAsync(token);

        string sent = Assert.Single(Assert.Single(source.Sent));
        Assert.Contains(
            """SELECT "Id", "Ref", "Name" FROM Shelf WHERE Id = ? OR Id = ? OR Id = ?""",
            sent,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("$", sent, StringComparison.Ordinal);
        Assert.Equal([1, 2, 1], Assert.Single(source.Parameters).Select(parameter => parameter.Value));

        int[] ids = [1, 2];
        NotSupportedException refusal = await Assert.ThrowsAsync<NotSupportedException>(() =>
            context.Shelves.FromSql($"""SELECT "Id", "Ref", "Name" FROM Shelf WHERE Id IN {ids}""").ToListAsync(token)
        );
        Assert.Contains("IN (?, ", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("MySQL", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(1, source.RoundTrips);
    }

    // MySQL keeps an alias's case, so the advice for a missing column does not blame folding.
    [Fact]
    public async Task Missing_column_advice()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(0, [])));
        await using var context = new SchemaContext(Scripted.Options<SchemaContext>(source, mySql: true));

        InvalidOperationException missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Shelves.FromSql($"""SELECT "Id", "Name" FROM Shelf""").ToListAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("The result has no column named Ref; select it with AS `Ref`, in the same case.", missing.Message);
    }

    [Fact]
    public async Task Script_without_arguments()
    {
        var source = new ScriptedSource(ScriptStep.Ok());
        await using var context = new SchemaContext(Scripted.Options<SchemaContext>(source, mySql: true));

        await context.Database.ExecuteSqlRawAsync("DELETE FROM Loan; DELETE FROM Shelf", TestContext.Current.CancellationToken);

        Assert.Equal(["DELETE FROM Loan; DELETE FROM Shelf"], Assert.Single(source.Sent));
        // A script sends no parameter list at all, where a statement sends an empty one.
        Assert.Empty(source.Parameters);
    }
}
