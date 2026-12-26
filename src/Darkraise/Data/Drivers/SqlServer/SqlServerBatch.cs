using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer;

// Statements sent together (spec §3.4 Batches): one RPC message of sp_executesql calls, read to its end before an
// error surfaces. Outside any transaction two or more statements, or a lone one made atomic, run in the wrap (BatchWrap).
[Experimental("DRDATA001")]
internal sealed class SqlServerBatch(SqlServerConnection connection) : DatabaseBatch
{
    private readonly List<(string Sql, SqlServerParameterWriter Parameters)> _statements = [];
    private readonly int _lease = connection.Lease;
    private bool _atomic;

    internal override void MakeAtomic() => _atomic = true;

    public override ParameterWriter Add(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var parameters = new SqlServerParameterWriter();
        _statements.Add((sql, parameters));
        return parameters;
    }

    // The sum of every result's RecordsAffected, a result without a count adding 0.
    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        SqlServerRowReader reader = await connection
            .ExecuteBatchAsync(_statements, _atomic, cancellationToken)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            long affected = 0;
            do
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }

                affected += Math.Max(reader.RecordsAffected, 0);
            } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

            return affected;
        }
    }

    public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        return await connection.ExecuteBatchAsync(_statements, _atomic, cancellationToken).ConfigureAwait(false);
    }
}
