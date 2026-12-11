using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Providers.MySql;

/// <summary>The server settings the provider depends on, as one session of a source reported them.</summary>
/// <param name="SqlMode">The session's <c>sql_mode</c>.</param>
/// <param name="LowerCaseTableNames">The server's <c>lower_case_table_names</c>: 0 compares table names as written.</param>
[Experimental("DRDATA001")]
internal sealed record MySqlServerSettings(string SqlMode, int LowerCaseTableNames)
{
    /// <summary>The statement that reads the settings.</summary>
    public const string Statement = "SELECT @@SESSION.sql_mode, @@lower_case_table_names";

    /// <summary>Refuses a <c>sql_mode</c> holding neither strict flag.</summary>
    /// <param name="sqlMode">The session's <c>sql_mode</c>, its flags separated by commas.</param>
    /// <exception cref="InvalidOperationException">Neither <c>STRICT_TRANS_TABLES</c> nor <c>STRICT_ALL_TABLES</c> is set.</exception>
    public static void Check(string sqlMode)
    {
        ArgumentNullException.ThrowIfNull(sqlMode);
        foreach (string flag in sqlMode.Split(','))
        {
            if (flag.Trim() is "STRICT_TRANS_TABLES" or "STRICT_ALL_TABLES")
                return;
        }
        // Without strict mode MySQL truncates or zeroes a value a column cannot hold and only warns, so a save would
        // report success over changed data.
        throw new InvalidOperationException(
            $"The MySQL session's sql_mode is '{sqlMode}', which holds neither STRICT_TRANS_TABLES nor STRICT_ALL_TABLES: "
                + "without strict mode the server stores a value a column cannot hold as a truncated or zero value with only "
                + "a warning. Add STRICT_TRANS_TABLES to the server's sql_mode."
        );
    }

    /// <summary>One source's settings, read on its connections until a read passes, then kept.</summary>
    [Experimental("DRDATA001")]
    internal sealed class Cache
    {
        private volatile MySqlServerSettings? settings;

        /// <summary>The settings of the read that passed, or null before one has.</summary>
        public MySqlServerSettings? Settings => settings;

        /// <summary>
        /// Reads the settings on <paramref name="connection"/> unless a read already passed, and refuses a non-strict
        /// <c>sql_mode</c>. A refused read is not kept, so the next connection reads again.
        /// </summary>
        /// <exception cref="InvalidOperationException">The session's <c>sql_mode</c> is not strict.</exception>
        public async ValueTask CheckAsync(DatabaseConnection connection, CancellationToken cancellationToken)
        {
            if (settings is not null)
                return;
            MySqlServerSettings read = await ReadAsync(connection, cancellationToken).ConfigureAwait(false);
            Check(read.SqlMode);
            settings = read;
        }

        private static async ValueTask<MySqlServerSettings> ReadAsync(
            DatabaseConnection connection,
            CancellationToken cancellationToken
        )
        {
            RowReader reader = await connection
                .CreateCommand(Statement)
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    throw new DatabaseProtocolException("The server answered the settings query with no row.");
                var read = new MySqlServerSettings(reader.GetString(0), checked((int)reader.GetInt64(1)));
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
                while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)) { }
                return read;
            }
        }
    }
}
