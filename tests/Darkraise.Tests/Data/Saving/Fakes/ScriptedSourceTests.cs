using System.Data;
using Darkraise.Data.Drivers;

namespace Darkraise.Tests.Data.Saving.Fakes;

public sealed class ScriptedSourceTests
{
    [Fact]
    public async Task Records_round_trips()
    {
        DatabaseServerException error = Errors.Server("23505", 1);
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1), new StatementResult(2)),
            ScriptStep.Ok(),
            ScriptStep.Fail(error, completedStatements: 1)
        );
        await using DatabaseConnection connection = await source.OpenConnectionAsync();

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        Assert.Equal(0, source.RoundTrips);
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("UPDATE \"T\" SET \"V\" = $1").Add(5);
        batch.Add("DELETE FROM \"T\"");
        long affected = await batch.ExecuteAsync();
        await transaction.CommitAsync();

        Assert.Equal(3, affected);
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(["BEGIN", "UPDATE \"T\" SET \"V\" = $1", "DELETE FROM \"T\""], source.Sent[0]);
        Assert.Equal(["COMMIT"], source.Sent[1]);
        Assert.Equal([(ScalarKind.Int32, (object?)5)], source.Parameters[0]);
        Assert.Empty(source.Parameters[1]);

        DatabaseBatch failing = connection.CreateBatch();
        failing.Add("INSERT INTO \"T\" DEFAULT VALUES RETURNING \"Id\"");
        failing.Add("INSERT INTO \"T\" DEFAULT VALUES RETURNING \"Id\"");
        await using RowReader reader = await failing.ExecuteReaderAsync();
        Assert.Equal("Id", reader.GetFieldName(0));
        Assert.False(await reader.ReadAsync());
        Assert.Equal(1, reader.RecordsAffected);
        DatabaseServerException thrown = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            reader.NextResultAsync().AsTask()
        );
        Assert.Same(error, thrown);
        Assert.Equal(0, source.Remaining);
    }

    [Fact]
    public async Task A_transaction_with_nothing_sent_ends_without_a_round_trip()
    {
        var source = new ScriptedSource();
        DatabaseConnection connection = await source.OpenConnectionAsync();

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await transaction.CommitAsync();
        await connection.DisposeAsync();

        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(1, source.Rented);
        Assert.Equal(1, source.Returned);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task A_broken_connection_refuses_the_next_round_trip()
    {
        var source = new ScriptedSource(ScriptStep.RowsThenBroken(new StatementResult(1)));
        await using DatabaseConnection connection = await source.OpenConnectionAsync();

        Assert.Equal(1, await connection.CreateCommand("DELETE FROM \"T\"").ExecuteAsync());
        DatabaseConnectionException broken = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            connection.CreateCommand("DELETE FROM \"T\"").ExecuteAsync().AsTask()
        );

        Assert.True(broken.OutcomeUnknown);
        Assert.Equal(1, source.RoundTrips);
    }

    [Fact]
    public async Task A_bare_cancel_keeps_the_answer_buffered()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var source = new ScriptedSource(
            ScriptStep.BareCancelBuffered(
                ScriptStep.Rows(
                    new StatementResult(
                        1,
                        [
                            [7],
                        ]
                    )
                )
            )
        );
        await using DatabaseConnection connection = await source.OpenConnectionAsync();
        await using RowReader reader = await connection
            .CreateCommand("INSERT INTO \"T\" DEFAULT VALUES RETURNING \"Id\"")
            .ExecuteReaderAsync();

        OperationCanceledException bare = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            reader.ReadAsync(cancelled.Token).AsTask()
        );

        Assert.Equal(CancellationToken.None, bare.CancellationToken);
        Assert.True(await reader.ReadAsync(CancellationToken.None));
        Assert.Equal(7, reader.GetInt32(0));
    }

    [Theory]
    [InlineData("SELECT \"Id\", \"Odd\"\"Name\" FROM \"T\" WHERE \"Id\" = $1", "Id|Odd\"Name")]
    [InlineData("INSERT INTO \"T\" (\"B\") VALUES ($1) RETURNING \"Id\", \"Amount\"::bigint AS \"Amount\"", "Id|Amount")]
    [InlineData("DELETE FROM \"T\" WHERE \"Id\" = $1", "")]
    public void Column_names_come_from_the_sql(string sql, string expected) =>
        Assert.Equal(expected, string.Join('|', ScriptedReader.ColumnNames(sql)));
}
