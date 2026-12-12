using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer;

// One caller text, never rewritten: with parameters one RPC to sp_executesql, without them one SQL batch (spec §3.4).
[Experimental("DRDATA001")]
internal sealed class SqlServerCommand(SqlServerConnection connection, string sql) : DatabaseCommand
{
    private readonly SqlServerParameterWriter _parameters = new();

    public override ParameterWriter Parameters => _parameters;

    // The sum of every result's RecordsAffected, a result without a count adding 0.
    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        SqlServerRowReader reader = await connection.ExecuteAsync(sql, _parameters, cancellationToken).ConfigureAwait(false);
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

    public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default) =>
        await connection.ExecuteAsync(sql, _parameters, cancellationToken).ConfigureAwait(false);
}
