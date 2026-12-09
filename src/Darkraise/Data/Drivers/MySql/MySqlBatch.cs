using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.MySql;

// Statements sent together (spec §3.4 Batches): the cold ones prepared in one write, then every statement executed in
// one write, outside an explicit transaction inside the driver's wrap when there are two or more. The answers are read
// in order to the end before an error surfaces. A statement the server lost (1243) or wants re-prepared (1615) re-runs
// the whole batch once outside an explicit transaction, when nothing of it reached the caller and nothing of it may
// have been committed.
[Experimental("DRDATA001")]
internal sealed class MySqlBatch(MySqlConnection connection) : DatabaseBatch
{
    private const int UnknownStatementHandler = 1243;
    private const int NeedReprepare = 1615;

    private readonly List<(string Sql, MySqlParameterWriter Parameters)> _statements = [];
    private readonly int _lease = connection.Lease;

    public override ParameterWriter Add(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var parameters = new MySqlParameterWriter(connection.Options);
        _statements.Add((sql, parameters));
        return parameters;
    }

    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        for (bool rerun = false; ; rerun = true)
        {
            try
            {
                MySqlRowReader reader = await connection.ExecuteBatchAsync(_statements, cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    do
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
                    } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

                    return reader.AffectedTotal;
                }
            }
            catch (DatabaseServerException e) when (!rerun && Reruns(e)) { }
        }
    }

    public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        for (bool rerun = false; ; rerun = true)
        {
            try
            {
                return await connection.ExecuteBatchAsync(_statements, cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseServerException e) when (!rerun && Reruns(e)) { }
        }
    }

    // The reader dropped the statement from the cache and read every answer, so the connection is idle.
    private bool Reruns(DatabaseServerException e) =>
        e.ErrorNumber is UnknownStatementHandler or NeedReprepare
        && !e.OutcomeUnknown
        && !connection.InTransaction
        && !connection.IsBroken;
}
