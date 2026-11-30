using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres;

// Statements sent as one pipeline (Parse, Bind, Describe and Execute each, one Sync), so the batch is one round trip
// and, outside an explicit transaction, one implicit transaction. It runs under the source's Command Timeout, and only
// within the rent it was created in.
[Experimental("DRDATA001")]
internal sealed class PostgresBatch(PostgresConnection connection) : DatabaseBatch
{
    private readonly List<(string Sql, PostgresParameterWriter Parameters)> _statements = [];
    private readonly int _lease = connection.Lease;

    public override ParameterWriter Add(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var parameters = new PostgresParameterWriter(connection.Options.Limits);
        _statements.Add((sql, parameters));
        return parameters;
    }

    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        PostgresRowReader reader = await connection
            .ExecuteBatchAsync(_statements, timeout: null, cancellationToken)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            long total = 0;
            do
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }

                total += Math.Max(reader.RecordsAffected, 0);
            } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

            return total;
        }
    }

    public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        return await connection.ExecuteBatchAsync(_statements, timeout: null, cancellationToken).ConfigureAwait(false);
    }
}
