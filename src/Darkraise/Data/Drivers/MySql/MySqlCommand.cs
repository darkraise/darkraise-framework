using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.MySql;

// One caller statement, never rewritten: prepared with COM_STMT_PREPARE, executed with COM_STMT_EXECUTE and its
// parameters in binary, its rows read in binary (spec §3.4).
[Experimental("DRDATA001")]
internal sealed class MySqlCommand(MySqlConnection connection, string sql) : DatabaseCommand
{
    private readonly MySqlParameterWriter _parameters = new(connection.Options);
    private readonly int _lease = connection.Lease;

    public override ParameterWriter Parameters => _parameters;

    public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        PrependReset();
        MySqlRowReader reader = await connection.ExecuteAsync(sql, _parameters, Timeout, cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            // A CALL's count arrives with its trailing OK, after its results.
            do
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
            } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

            return reader.RecordsAffected;
        }
    }

    public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
    {
        connection.CheckLease(_lease);
        PrependReset();
        return await connection.ExecuteAsync(sql, _parameters, Timeout, cancellationToken).ConfigureAwait(false);
    }

    private void PrependReset()
    {
        if (connection.Options.PrependResetForTest)
        {
            connection.PrependResetForTest();
        }
    }
}
