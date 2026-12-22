using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres;

// One statement run through the extended query protocol: an unnamed Parse, Bind, Describe, Execute and Sync sent as
// one pipeline, every parameter and every result column in binary. It runs only within the rent it was created in.
[Experimental("DRDATA001")]
internal sealed class PostgresCommand(PostgresConnection connection, string sql) : DatabaseCommand
{
    private readonly PostgresParameterWriter _parameters = new(connection.Options.Limits);
    private readonly int _lease = connection.Lease;
    private bool _commitsUnseen;

    public override ParameterWriter Parameters => _parameters;

    internal override void MayCommitUnseen() => _commitsUnseen = true;

    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        PostgresRowReader reader = await connection
            .ExecuteAsync(sql, _parameters, Timeout, _commitsUnseen, cancellationToken)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }

            long affected = reader.RecordsAffected;
            while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)) { }

            return affected;
        }
    }

    public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        return await connection.ExecuteAsync(sql, _parameters, Timeout, _commitsUnseen, cancellationToken).ConfigureAwait(false);
    }
}
