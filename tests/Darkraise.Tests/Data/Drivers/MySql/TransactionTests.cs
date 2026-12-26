using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class TransactionTests
{
    private const byte ComQuery = 0x03;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtExecute = 0x17;
    private const byte ComSetOption = 0x1B;
    private const byte VarString = 253;
    private const ushort InTransaction = 0x0001;
    private const ushort Autocommit = 0x0002;
    private const ushort SessionStateChanged = 0x4000;
    private const byte TransactionStateEntry = 5;

    [Theory]
    [InlineData(IsolationLevel.Unspecified, null)]
    [InlineData(IsolationLevel.ReadUncommitted, "SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED")]
    [InlineData(IsolationLevel.ReadCommitted, "SET TRANSACTION ISOLATION LEVEL READ COMMITTED")]
    [InlineData(IsolationLevel.RepeatableRead, "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ")]
    [InlineData(IsolationLevel.Serializable, "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE")]
    public async Task Begin_is_not_a_round_trip(IsolationLevel level, string? isolation)
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            BeginAnswers(isolation is not null),
            PrepareAnswer(1),
            OkAnswer(InTransaction, affected: 1),
            CommitAnswers()
        );
        await using MySqlConnection connection = Connection(script, writes);
        await Assert.ThrowsAsync<NotSupportedException>(() => connection.BeginTransactionAsync(IsolationLevel.Snapshot).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => connection.BeginTransactionAsync(IsolationLevel.Chaos).AsTask());
        Assert.Empty(writes);

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(level);
        Assert.Empty(writes);
        Assert.True(connection.InTransaction);
        await Assert.ThrowsAsync<InvalidOperationException>(() => connection.BeginTransactionAsync(level).AsTask());

        Assert.Equal(1, await connection.CreateCommand("INSERT INTO a VALUES (1)").ExecuteAsync());
        await transaction.CommitAsync();
        Assert.False(connection.InTransaction);
        Assert.False(connection.IsBroken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.CommitAsync().AsTask());
        await transaction.DisposeAsync();

        Assert.Equal(3, writes.Count);
        string[] prefix = isolation is null
            ? ["SET autocommit=0", "START TRANSACTION"]
            : ["SET autocommit=0", isolation, "START TRANSACTION"];
        Assert.Equal(prefix, Queries(writes[0]));
        Assert.Equal(ComStmtPrepare, Commands(writes[0])[^1]);
        Assert.Equal([ComStmtExecute], Commands(writes[1]));
        Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[2]));
    }

    [Fact]
    public async Task Unused_transaction_ends_without_a_write()
    {
        var writes = new List<byte[]>();
        await using MySqlConnection connection = Connection([], writes);
        DatabaseTransaction committed = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await committed.CommitAsync();
        DatabaseTransaction rolledBack = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        await rolledBack.RollbackAsync();
        await using (await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted)) { }

        Assert.False(connection.InTransaction);
        Assert.Empty(writes);
    }

    [Fact]
    public async Task Inside_a_driver_transaction()
    {
        var writes = new List<byte[]>();
        const string Insert = "INSERT INTO a VALUES (?)";
        const string Script = "INSERT INTO a VALUES (1), (2)";
        byte[] script = Join(
            BeginAnswers(isolation: false),
            PrepareAnswer(1, parameters: 1),
            OkAnswer(InTransaction, affected: 1),
            OkAnswer(InTransaction, affected: 1),
            OkAnswer(InTransaction, affected: 1),
            OkAnswer(InTransaction, affected: 1),
            OkAnswer(InTransaction, affected: 1),
            OkAnswer(InTransaction, affected: 1),
            SetOptionAnswer(),
            OkAnswer(InTransaction, affected: 2),
            SetOptionAnswer(),
            Err(1243, "HY000"),
            RollbackAnswers()
        );
        await using MySqlConnection connection = Connection(script, writes);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        for (int run = 0; run < 2; run++)
        {
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add(Insert).Add(1);
            batch.Add(Insert).Add(2);
            batch.Add(Insert).Add(3);
            var affected = new List<long>();
            await using (RowReader reader = await batch.ExecuteReaderAsync())
            {
                do
                {
                    affected.Add(reader.RecordsAffected);
                } while (await reader.NextResultAsync());
            }

            Assert.Equal([1L, 1L, 1L], affected);
        }

        Assert.Equal(3, writes.Count);
        Assert.Equal([ComQuery, ComQuery, ComStmtPrepare], Commands(writes[0]));
        Assert.Equal([ComStmtExecute, ComStmtExecute, ComStmtExecute], Commands(writes[1]));
        Assert.Equal([ComStmtExecute, ComStmtExecute, ComStmtExecute], Commands(writes[2]));

        Assert.Equal(2, await connection.ExecuteScriptAsync(Script, CancellationToken.None));
        Assert.Equal(4, writes.Count);
        Assert.Equal([ComSetOption, ComQuery, ComSetOption], Commands(writes[3]));
        Assert.Equal([Script], Queries(writes[3]));

        DatabaseCommand command = connection.CreateCommand(Insert);
        command.Parameters.Add(4);
        DatabaseServerException lost = await Assert.ThrowsAsync<DatabaseServerException>(() => command.ExecuteAsync().AsTask());
        Assert.Equal(1243, lost.ErrorNumber);
        Assert.Equal(5, writes.Count);
        Assert.Equal([ComStmtExecute], Commands(writes[4]));

        await transaction.RollbackAsync();
        Assert.Equal(6, writes.Count);
        Assert.Equal(["ROLLBACK", "SET autocommit=1"], Queries(writes[5]));
        Assert.False(connection.IsBroken);
    }

    public static TheoryData<string> LostCases() =>
        [
            "deadlock",
            "timeout rolled back",
            "timeout kept",
            "caller commit",
            "failed DDL then implicit",
            "caller DDL then inserts",
            "unlisted rollback",
            "caller BEGIN after a write",
            "caller BEGIN alone",
        ];

    [Theory]
    [MemberData(nameof(LostCases))]
    public async Task Lost_states(string name)
    {
        LostCase lost = Case(name);
        var writes = new List<byte[]>();
        var parts = new List<byte[]> { BeginAnswers(isolation: false) };
        for (int i = 0; i < lost.Answers.Length; i++)
        {
            parts.Add(PrepareAnswer((uint)(i + 1)));
        }

        parts.AddRange(lost.Answers);
        parts.Add(lost.State is null ? CommitAnswers() : RollbackAnswers());
        await using MySqlConnection connection = Connection(Join([.. parts]), writes, lost.RollbackOnTimeout);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);

        DatabaseServerException? failure =
            await Record.ExceptionAsync(async () =>
            {
                if (lost.Answers.Length == 1)
                {
                    await connection.CreateCommand("STATEMENT 0").ExecuteAsync();
                    return;
                }

                DatabaseBatch batch = connection.CreateBatch();
                for (int i = 0; i < lost.Answers.Length; i++)
                {
                    batch.Add($"STATEMENT {i}");
                }

                await batch.ExecuteAsync();
            }) as DatabaseServerException;
        Assert.Equal(lost.ErrorNumber, failure?.ErrorNumber);

        int written = writes.Count;
        if (lost.State is null)
        {
            await transaction.CommitAsync();
            Assert.Equal(written + 1, writes.Count);
            Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
            return;
        }

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connection.CreateCommand("DO 1").ExecuteAsync().AsTask()
        );
        Assert.Contains(lost.State, refused.Message, StringComparison.Ordinal);
        Assert.Contains($"statement {lost.Index}", refused.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connection.ExecuteScriptAsync("DO 1; DO 2", CancellationToken.None).AsTask()
        );
        DatabaseBatch refusedBatch = connection.CreateBatch();
        refusedBatch.Add("DO 1");
        refusedBatch.Add("DO 2");
        await Assert.ThrowsAsync<InvalidOperationException>(() => refusedBatch.ExecuteAsync().AsTask());

        DatabaseException commit = await Assert.ThrowsAsync<DatabaseException>(() => transaction.CommitAsync().AsTask());
        Assert.IsNotType<DatabaseServerException>(commit);
        Assert.Equal(lost.OutcomeUnknown, commit.OutcomeUnknown);
        Assert.Contains(lost.Commit, commit.Message, StringComparison.Ordinal);
        Assert.Equal(written, writes.Count);

        await transaction.RollbackAsync();
        Assert.Equal(written + 1, writes.Count);
        Assert.Equal(["ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
        Assert.False(connection.InTransaction);
        Assert.False(connection.IsBroken);
    }

    // After a caller's error nothing has shown whether the transaction survived it, so the commit asks first: a DO 0
    // whose answer shows the transaction alive lets the commit go on, and one that shows it gone refuses the commit.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Commit_after_an_error_checks_the_transaction(bool alive)
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            BeginAnswers(isolation: false),
            PrepareAnswer(1),
            PrepareAnswer(2),
            OkAnswer(InTransaction, affected: 1, tracker: "T___W___"),
            Err(alive ? 1062 : 1050, alive ? "23000" : "42S01"),
            alive ? OkAnswer(InTransaction) : OkAnswer(0, tracker: "________"),
            alive ? CommitAnswers() : RollbackAnswers()
        );
        await using MySqlConnection connection = Connection(script, writes);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("INSERT INTO a VALUES (1)");
        batch.Add("CREATE TABLE a (n INT)");
        await Assert.ThrowsAsync<DatabaseServerException>(() => batch.ExecuteAsync().AsTask());

        if (alive)
        {
            await transaction.CommitAsync();
            Assert.Equal(["DO 0"], Queries(writes[^2]));
            Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
            return;
        }

        DatabaseException commit = await Assert.ThrowsAsync<DatabaseException>(() => transaction.CommitAsync().AsTask());
        Assert.True(commit.OutcomeUnknown);
        Assert.Contains("statement 1", commit.Message, StringComparison.Ordinal);
        Assert.Equal(["DO 0"], Queries(writes[^1]));
        await transaction.RollbackAsync();
        Assert.Equal(["ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
    }

    [Fact]
    public async Task Prefix_error_breaks()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(OkAnswer(0), Err(1568, "25001"), PrepareAnswer(1));
        await using MySqlConnection connection = Connection(script, writes);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            connection.CreateCommand("INSERT INTO a VALUES (1)").ExecuteAsync().AsTask()
        );

        Assert.True(error.OutcomeUnknown);
        Assert.Contains("START TRANSACTION", error.Message, StringComparison.Ordinal);
        Assert.Equal(1568, Assert.IsType<DatabaseServerException>(error.InnerException).ErrorNumber);
        Assert.True(connection.IsBroken);

        // The broken session took the transaction with it: disposing it writes nothing.
        await transaction.DisposeAsync();
        Assert.Single(writes);
    }

    [Fact]
    public async Task A_command_after_a_refused_rollback_names_the_refusal()
    {
        byte[] script = Join(
            BeginAnswers(isolation: false),
            PrepareAnswer(1),
            OkAnswer(InTransaction, affected: 1),
            Err(1399, "XAE07"),
            OkAnswer(Autocommit)
        );
        await using MySqlConnection connection = Connection(script, []);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        await connection.CreateCommand("INSERT INTO a VALUES (1)").ExecuteAsync();
        await transaction.RollbackAsync();

        DatabaseConnectionException broken = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            connection.CreateCommand("SELECT 1").ExecuteAsync().AsTask()
        );
        Assert.Contains("ROLLBACK was refused", broken.Message, StringComparison.Ordinal);
        Assert.Contains("1399", broken.Message, StringComparison.Ordinal);
    }

    private static LostCase Case(string name) =>
        name switch
        {
            "deadlock" => new(
                [OkAnswer(InTransaction, affected: 1), Err(1213, "40001")],
                1213,
                "rolled back by the server",
                1,
                false,
                "rolled back"
            ),
            "timeout rolled back" => new(
                [OkAnswer(InTransaction, affected: 1), Err(1205, "HY000")],
                1205,
                "rolled back by the server",
                1,
                false,
                "rolled back",
                RollbackOnTimeout: true
            ),
            "timeout kept" => new(
                [OkAnswer(InTransaction, affected: 1), Err(1205, "HY000"), OkAnswer(InTransaction, affected: 1)],
                1205,
                null,
                0,
                false,
                ""
            ),
            "caller commit" => new([OkAnswer(Autocommit)], null, "ended by the caller", 0, true, "may have been committed"),
            "failed DDL then implicit" => new(
                [
                    OkAnswer(InTransaction, affected: 1, tracker: "T___W___"),
                    Err(1050, "42S01"),
                    OkAnswer(InTransaction, affected: 1, tracker: "I___W___"),
                ],
                1050,
                "ended",
                2,
                true,
                "may have been committed"
            ),
            "caller DDL then inserts" => new(
                [
                    OkAnswer(0, tracker: "________"),
                    OkAnswer(InTransaction, affected: 1, tracker: "I___W___"),
                    OkAnswer(InTransaction, affected: 1),
                ],
                null,
                "ended by the caller",
                0,
                true,
                "may have been committed"
            ),
            "unlisted rollback" => new(
                [OkAnswer(InTransaction, affected: 1), Err(1206, "HY000"), OkAnswer(0)],
                1206,
                "ended",
                2,
                true,
                "may have been committed"
            ),
            "caller BEGIN after a write" => new(
                [OkAnswer(InTransaction, affected: 1, tracker: "T___W___"), OkAnswer(InTransaction, tracker: "T_______")],
                null,
                "ended by the caller",
                1,
                true,
                "may have been committed"
            ),
            "caller BEGIN alone" => new([OkAnswer(InTransaction, tracker: "T_______")], null, null, 0, false, ""),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    private static MySqlConnection Connection(byte[] script, List<byte[]> writes, bool rollbackOnTimeout = false)
    {
        var options = new MySqlSourceOptions
        {
            Server = "localhost",
            UserId = "u",
            SslMode = MySqlSslMode.None,
            // The COM_QUIT of the dispose is left out.
            WriteObserver = bytes =>
            {
                if (bytes.Length != 5 || bytes.Span[4] != 0x01)
                {
                    writes.Add(bytes.ToArray());
                }
            },
        };
        return MySqlConnection.ForStream(new MySqlScriptedStream(script), options, rollbackOnTimeout);
    }

    // The prefix's SET autocommit=0, the isolation level's statement when there is one, and START TRANSACTION, whose
    // answer shows the transaction the tracker reports as T_______.
    private static byte[] BeginAnswers(bool isolation) =>
        Join(OkAnswer(0), isolation ? OkAnswer(0) : [], OkAnswer(InTransaction, tracker: "T_______"));

    private static byte[] CommitAnswers() => Join(OkAnswer(0), OkAnswer(0), OkAnswer(Autocommit));

    private static byte[] RollbackAnswers() => Join(OkAnswer(0), OkAnswer(Autocommit));

    private static byte[] OkAnswer(ushort status, ulong affected = 0, string? tracker = null)
    {
        if (tracker is null)
        {
            return Packet(1, [0], LengthEncoded(affected), [0], UInt16(status), [0, 0]);
        }

        byte[] entry = LengthEncoded(tracker);
        byte[] state = Join([TransactionStateEntry], LengthEncoded((ulong)entry.Length), entry);
        return Packet(
            1,
            [0],
            LengthEncoded(affected),
            [0],
            UInt16((ushort)(status | SessionStateChanged)),
            [0, 0],
            LengthEncoded(""),
            LengthEncoded((ulong)state.Length),
            state
        );
    }

    private static byte[] Err(int error, string sqlState) =>
        Packet(1, [0xFF], UInt16((ushort)error), Encoding.ASCII.GetBytes("#" + sqlState), "refused"u8.ToArray());

    // COM_SET_OPTION answers with an OK packet whose header is 0xFE under CLIENT_DEPRECATE_EOF.
    private static byte[] SetOptionAnswer() => Packet(1, [0xFE, 0, 0], UInt16(InTransaction), [0, 0]);

    // PREPARE_OK, then a definition per parameter.
    private static byte[] PrepareAnswer(uint statementId, int parameters = 0)
    {
        var parts = new List<byte[]>
        {
            Packet(1, Join([0], UInt32(statementId), UInt16(0), UInt16((ushort)parameters), [0], UInt16(0))),
        };
        for (int i = 0; i < parameters; i++)
        {
            parts.Add(Packet((byte)(2 + i), Parameter()));
        }

        return Join([.. parts]);
    }

    private static byte[] Parameter() =>
        Join(
            LengthEncoded("def"),
            LengthEncoded(""),
            LengthEncoded(""),
            LengthEncoded(""),
            LengthEncoded("?"),
            LengthEncoded(""),
            [0x0C],
            UInt16(255),
            UInt32(0),
            [VarString],
            UInt16(0),
            [0, 0, 0]
        );

    // The command byte of each packet in one write.
    private static byte[] Commands(byte[] write) => [.. Payloads(write).Select(p => p[0])];

    // The text of each COM_QUERY in one write.
    private static string[] Queries(byte[] write) =>
        [.. Payloads(write).Where(p => p[0] == ComQuery).Select(p => Encoding.UTF8.GetString(p.AsSpan(1)))];

    private static List<byte[]> Payloads(byte[] written)
    {
        var payloads = new List<byte[]>();
        int position = 0;
        while (position < written.Length)
        {
            int length = written[position] | (written[position + 1] << 8) | (written[position + 2] << 16);
            payloads.Add(written[(position + 4)..(position + 4 + length)]);
            position += 4 + length;
        }

        return payloads;
    }

    // A lost-state case: the caller statements' answers (one command when there is one, else a batch), the error the
    // command throws, the state the refusal names (null: the transaction stays usable) at its statement index, and the
    // commit's OutcomeUnknown and wording.
    private sealed record LostCase(
        byte[][] Answers,
        int? ErrorNumber,
        string? State,
        int Index,
        bool OutcomeUnknown,
        string Commit,
        bool RollbackOnTimeout = false
    );
}
