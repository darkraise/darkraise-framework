using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// Spec §3.5's per-rent reset (the fallback ruled for Task 10): a session that answered a caller statement since its
// last reset owes its next command COM_RESET_CONNECTION, the session setup's statements, COM_INIT_DB with the options'
// database and the role statement login runs, pipelined in the same write. The driver's own answers never count.
[Experimental("DRDATA001")]
internal sealed class SessionReset(MySqlSourceOptions options)
{
    private const byte ComInitDb = 0x02;
    private const byte ComQuery = 0x03;
    private const byte ComResetConnection = 0x1F;

    private bool _used;
    private string? _cause;
    private bool _schemaChanged;

    // The reset the next write must lead with.
    internal bool Pending { get; private set; }

    // A caller's OK: a state-change or schema entry is the first thing the reset's log line names.
    internal void Answered(OkPacket ok, int statementIndex)
    {
        _used = true;
        foreach (SessionStateEntry entry in ok.SessionState)
        {
            if (entry.Type is not (SessionTrack.StateChange or SessionTrack.Schema))
            {
                continue;
            }

            _schemaChanged |= entry.Type == SessionTrack.Schema;
            _cause ??= string.Create(
                CultureInfo.InvariantCulture,
                $"statement {statementIndex} left the tracker entry {(entry.Type == SessionTrack.Schema ? "schema" : "state change")}"
            );
        }
    }

    // A caller's ERR, which carries no tracker data: a procedure may have changed the session before it failed.
    internal void Failed(ErrPacket error, int statementIndex)
    {
        _used = true;
        _cause ??= string.Create(
            CultureInfo.InvariantCulture,
            $"statement {statementIndex} failed with error {error.ErrorNumber}"
        );
    }

    // At a return: a used session owes the reset, unless Connection Reset is off. Nothing short of COM_CHANGE_USER
    // unselects a database, so a caller's USE with no options database to restore returns the reason to close instead.
    internal bool Owe([NotNullWhen(true)] out string? closeReason)
    {
        closeReason = null;
        if (!_used || !options.ConnectionReset)
        {
            return false;
        }

        if (_schemaChanged && string.IsNullOrEmpty(options.Database))
        {
            closeReason = "a statement changed its default database, which no Database option can restore";
            return true;
        }

        Pending = true;
        return false;
    }

    // The reset's packets: the session setup's statements (COM_RESET_CONNECTION took the character set and the pinned
    // variables from the globals), COM_INIT_DB (it keeps a database the caller selected) and the role statement (it
    // keeps the active role). It releases table, GET_LOCK and backup locks itself, so no UNLOCK statement follows.
    // Returns the answers it adds.
    internal int Write(PacketWriter writer, bool activateAllRoles)
    {
        WriteCommand(writer, ComResetConnection, []);
        WriteCommand(writer, ComQuery, Encoding.UTF8.GetBytes(SessionSetup.Names));
        WriteCommand(writer, ComQuery, Encoding.UTF8.GetBytes(SessionSetup.Settings));
        int answers = 4;
        if (!string.IsNullOrEmpty(options.Database))
        {
            WriteCommand(writer, ComInitDb, Encoding.UTF8.GetBytes(options.Database));
            answers++;
        }

        WriteCommand(writer, ComQuery, activateAllRoles ? "SET ROLE ALL"u8 : "SET ROLE DEFAULT"u8);
        return answers;
    }

    // The reset was sent: the session starts clean, and the cause the log line names is handed back.
    internal string? Sent()
    {
        string? cause = _cause;
        Pending = false;
        _used = false;
        _cause = null;
        _schemaChanged = false;
        return cause;
    }

    private static void WriteCommand(PacketWriter writer, byte command, ReadOnlySpan<byte> payload)
    {
        writer.BeginCommand();
        writer.BeginPacket();
        writer.WriteByte(command);
        writer.WriteBytes(payload);
        writer.EndPacket();
    }
}
