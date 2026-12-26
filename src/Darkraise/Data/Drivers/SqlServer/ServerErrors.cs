using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// Turns a server ERROR token into a DatabaseServerException (spec §3.3). SQL Server's messages quote values in many
// errors, so by default the message holds the number, class, state, SQLSTATE, line and procedure, none of them a value,
// and MessageText is null; an error on the allowlist, whose arguments are identifiers only, and every error under
// Include Error Detail carry the server's text in both, escaped and capped in the message and raw in MessageText.
[Experimental("DRDATA001")]
internal static class ServerErrors
{
    private const string GeneralSqlState = "HY000";
    private const int FatalClass = 20;
    private const int MaxServerTextChars = 4096;
    private const int MaxProcedureChars = 128;

    private const int Deadlock = 1205;
    private const int LockTimeout = 1222;
    private const int SnapshotConflict = 3960;
    private const int ServerPaused = 17142;
    private const int ScriptUpgrade = 18401;

    // Errors whose arguments are identifiers, counts or nothing, checked against sys.messages of SQL Server 2022 and
    // 2025 (spec §3.3): 207, 208, 2714, 3701, 4902, 1913, 547 and 515 from the spec; 266, 1088, 1205, 1222, 1779, 2705,
    // 2812, 3621, 3726, 3902, 3903, 3960, 4060, 8134 and 17142 added; 1785, 1801, 3702 and 8102 for what a context's
    // schema operations and bulk updates are refused with. 18401 and 18456 end on a reason argument whose text is not
    // known, and 102, 156, 245, 2627, 2628 and 8114 quote SQL text or values.
    internal static readonly FrozenSet<int> Allowlist = FrozenSet.ToFrozenSet([
        207,
        208,
        266,
        515,
        547,
        1088,
        1205,
        1222,
        1779,
        1785,
        1801,
        1913,
        2705,
        2714,
        2812,
        3621,
        3701,
        3702,
        3726,
        3902,
        3903,
        3960,
        4060,
        4902,
        8102,
        8134,
        17142,
    ]);

    // afterCountedStatement: outside a transaction, another statement of the command finished with a count first, so
    // part of the command's work may stand. An error of class 20 or above ends the session after the write.
    public static DatabaseServerException ToException(
        ErrorToken error,
        SqlServerSourceOptions options,
        int? statementIndex,
        bool afterCountedStatement = false
    )
    {
        bool outcomeUnknown = afterCountedStatement || EndsSession(error);
        bool transient = !outcomeUnknown && error.Number is Deadlock or SnapshotConflict or LockTimeout;
        return Build(error, options, statementIndex, transient, outcomeUnknown);
    }

    // An ERROR read before the login and the session check completed: nothing the caller sent was applied, and only a
    // paused server or one in script upgrade mode can clear by itself.
    public static DatabaseConnectionException LoginFailure(ErrorToken error, SqlServerSourceOptions options, string what)
    {
        bool transient = error.Number is ServerPaused or ScriptUpgrade;
        DatabaseServerException inner = Build(error, options, statementIndex: null, transient, outcomeUnknown: false);
        return new DatabaseConnectionException(what + ": " + inner.Message, transient, outcomeUnknown: false, inner);
    }

    // The server closes the connection after an error of class 20 or above.
    public static bool EndsSession(ErrorToken error) => error.Class >= FatalClass;

    public static string SqlStateOf(int number) =>
        number switch
        {
            2627 or 2601 or 547 or 515 => "23000",
            Deadlock or SnapshotConflict => "40001",
            2628 or 8152 => "22001",
            8115 => "22003",
            512 => "21000",
            245 => "22018",
            8134 => "22012",
            208 => "42S02",
            207 => "42S22",
            _ => GeneralSqlState,
        };

    private static DatabaseServerException Build(
        ErrorToken error,
        SqlServerSourceOptions options,
        int? statementIndex,
        bool transient,
        bool outcomeUnknown
    )
    {
        string sqlState = SqlStateOf(error.Number);
        bool text = options.IncludeErrorDetail || Allowlist.Contains(error.Number);
        var message = new StringBuilder();
        message.Append(
            CultureInfo.InvariantCulture,
            $"SQL Server error {error.Number}, class {error.Class}, state {error.State}, SQLSTATE {sqlState}, line {error.LineNumber}"
        );
        if (error.ProcedureName.Length > 0)
        {
            message.Append(", procedure ");
            LogText.Append(message, error.ProcedureName, MaxProcedureChars);
        }

        if (text)
        {
            message.Append(": ");
            LogText.Append(message, error.Message, MaxServerTextChars);
        }

        if (statementIndex is int index)
        {
            message.Append(CultureInfo.InvariantCulture, $" (statement {index} of the batch)");
        }

        return new DatabaseServerException(
            message.ToString(),
            sqlState,
            error.Class >= FatalClass ? "FATAL" : "ERROR",
            text ? error.Message : null,
            isTransient: transient,
            outcomeUnknown: outcomeUnknown,
            statementIndex: statementIndex,
            errorNumber: error.Number
        );
    }
}
