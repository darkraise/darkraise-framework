using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer;

// One caller text, never rewritten: with parameters one RPC to sp_executesql, without them one SQL batch (spec §3.4).
[Experimental("DRDATA001")]
internal sealed class SqlServerCommand(SqlServerConnection connection, string sql) : DatabaseCommand
{
    private readonly SqlServerParameterWriter _parameters = new();

    public override ParameterWriter Parameters => _parameters;

    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        SqlServerRowReader reader = await connection
            .ExecuteAsync(sql, _parameters, Timeout, cancellationToken)
            .ConfigureAwait(false);
        return await SumAffectedAsync(reader, cancellationToken).ConfigureAwait(false);
    }

    public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default) =>
        await connection.ExecuteAsync(sql, _parameters, Timeout, cancellationToken).ConfigureAwait(false);

    // Reads the response to its end, dropping rows, and disposes the reader: the sum of every result's RecordsAffected,
    // a result without a count adding 0.
    internal static async ValueTask<long> SumAffectedAsync(SqlServerRowReader reader, CancellationToken cancellationToken)
    {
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
}
