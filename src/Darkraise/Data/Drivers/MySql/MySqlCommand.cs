using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.MySql;

// One caller statement, never rewritten: prepared with COM_STMT_PREPARE, executed with COM_STMT_EXECUTE and its
// parameters in binary, its rows read in binary (spec §3.4).
[Experimental("DRDATA001")]
internal sealed class MySqlCommand(MySqlConnection connection, string sql) : DatabaseCommand
{
    private readonly MySqlParameterWriter _parameters = new(connection.Options);

    public override ParameterWriter Parameters => _parameters;

    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        PrependReset();
        MySqlRowReader reader = await connection.ExecuteAsync(sql, _parameters, cancellationToken).ConfigureAwait(false);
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
        PrependReset();
        return await connection.ExecuteAsync(sql, _parameters, cancellationToken).ConfigureAwait(false);
    }

    private void PrependReset()
    {
        if (connection.Options.PrependResetForTest)
        {
            connection.PrependResetForTest();
        }
    }
}
