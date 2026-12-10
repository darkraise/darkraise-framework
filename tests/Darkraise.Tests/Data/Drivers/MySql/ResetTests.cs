using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Logging;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

// Spec §3.5's fallback, ruled for Task 10: every connection that ran a caller statement since its last reset gets
// COM_RESET_CONNECTION, the session setup, COM_INIT_DB and the role statement ahead of its next command.
public sealed class ResetTests
{
    private const byte ComInitDb = 0x02;
    private const byte ComQuery = 0x03;
    private const byte ComResetConnection = 0x1F;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtExecute = 0x17;

    private static readonly string[] SetupTexts =
    [
        "SET NAMES utf8mb4 COLLATE utf8mb4_0900_ai_ci",
        "SET SESSION session_track_state_change=ON, session_track_schema=ON, session_track_transaction_info=STATE, autocommit=1, completion_type=NO_CHAIN",
    ];

    // The first rent caches SELECT ? by a prepare whose command then fails on its parameter count (nothing runs);
    // then, except for "nothing", it runs DO 1, answered as the case says. The second rent runs SELECT ?.
    [Theory]
    [InlineData("nothing")]
    [InlineData("ok")]
    [InlineData("state change")]
    [InlineData("err")]
    [InlineData("schema")]
    [InlineData("schema without database")]
    public async Task Reset_rule(string answer)
    {
        string? database = answer == "schema without database" ? null : "d";
        byte[] first = answer switch
        {
            "nothing" => [],
            "ok" => Join(PrepareAnswer(2), OkAnswer()),
            "state change" => Join(PrepareAnswer(2), OkAnswer(state: (SessionTrack.StateChange, [0x31]))),
            "err" => Join(PrepareAnswer(2), Err(1146)),
            _ => Join(PrepareAnswer(2), OkAnswer(state: (SessionTrack.Schema, LengthEncoded("other")))),
        };
        int resets = database is null ? 4 : 5;
        byte[] second = Join([.. Enumerable.Repeat(OkAnswer(), answer == "nothing" ? 0 : resets)]);
        if (answer != "nothing")
        {
            second = Join(second, PrepareAnswer(3, parameters: 1));
        }

        byte[] script = Join(PrepareAnswer(1, parameters: 1), first, second, OkAnswer(5));
        var writes = new List<byte[]>();
        var log = new RecordingLogger();
        await using MySqlConnection connection = Connection(script, writes, database, log: log);

        await Assert.ThrowsAsync<ArgumentException>(async () => await connection.CreateCommand("SELECT ?").ExecuteAsync());
        if (answer == "err")
        {
            await Assert.ThrowsAsync<DatabaseServerException>(async () => await connection.CreateCommand("DO 1").ExecuteAsync());
        }
        else if (answer != "nothing")
        {
            await connection.CreateCommand("DO 1").ExecuteAsync();
        }

        Assert.True(await connection.ReturnToIdleAsync() || answer == "schema without database");
        if (answer == "schema without database")
        {
            Assert.True(connection.IsBroken);
            Assert.True(connection.Unusable(out string? reason));
            Assert.Contains("default database", reason, StringComparison.Ordinal);
            Assert.Contains(log.Lines, line => line.Contains("default database", StringComparison.Ordinal));
            return;
        }

        writes.Clear();
        DatabaseCommand command = connection.CreateCommand("SELECT ?");
        command.Parameters.Add(4);
        Assert.Equal(5, await command.ExecuteAsync());

        if (answer == "nothing")
        {
            // Nothing ran since the last reset (the login): no reset, and the cache kept SELECT ?.
            Assert.Equal([ComStmtExecute], Commands(Assert.Single(writes)));
            return;
        }

        Assert.Equal(2, writes.Count);
        Assert.Equal([ComResetConnection, ComQuery, ComQuery, ComInitDb, ComQuery, ComStmtPrepare], Commands(writes[0]));
        Assert.Equal([ComStmtExecute], Commands(writes[1]));
        Assert.Equal(3u, BitConverter.ToUInt32(Payloads(writes[1])[0], 1));
    }

    // The reset's packets lead the command's write, with no UNLOCK TABLES, DO RELEASE_ALL_LOCKS() or UNLOCK INSTANCE:
    // COM_INIT_DB only with an options database, SET ROLE ALL when activate_all_roles_on_login was on at login.
    [Theory]
    [InlineData("d", false)]
    [InlineData(null, true)]
    public async Task Reset_writes(string? database, bool activateAllRoles)
    {
        int resets = database is null ? 4 : 5;
        byte[] script = Join(OkAnswer(), Join([.. Enumerable.Repeat(OkAnswer(), resets)]), OkAnswer(7));
        var writes = new List<byte[]>();
        await using MySqlConnection connection = Connection(
            script,
            writes,
            database,
            text: true,
            activateAllRoles: activateAllRoles
        );

        await connection.CreateCommand("DO 1").ExecuteAsync();
        Assert.True(await connection.ReturnToIdleAsync());
        writes.Clear();
        Assert.Equal(7, await connection.CreateCommand("DO 2").ExecuteAsync());

        List<string> texts = Texts(Assert.Single(writes));
        string role = activateAllRoles ? "SET ROLE ALL" : "SET ROLE DEFAULT";
        List<string> expected = ["", .. SetupTexts, .. database is null ? (string[])[] : [database], role, "DO 2"];
        Assert.Equal(expected, texts);
        byte[] commands = Commands(writes[0]);
        Assert.Equal(ComResetConnection, commands[0]);
        Assert.Equal(database is null ? -1 : 3, Array.IndexOf(commands, ComInitDb));
        Assert.DoesNotContain(
            texts,
            t => t.Contains("UNLOCK", StringComparison.Ordinal) || t.Contains("RELEASE", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Reset_writes_none_when_turned_off()
    {
        var writes = new List<byte[]>();
        await using MySqlConnection connection = Connection(
            Join(OkAnswer(), OkAnswer(7)),
            writes,
            "d",
            text: true,
            connectionReset: false
        );

        await connection.CreateCommand("DO 1").ExecuteAsync();
        Assert.True(await connection.ReturnToIdleAsync());
        writes.Clear();
        Assert.Equal(7, await connection.CreateCommand("DO 2").ExecuteAsync());

        Assert.Equal(["DO 2"], Texts(Assert.Single(writes)));
    }

    // An ERR in the reset prefix: the command behind it may have run, so the outcome is unknown and the connection is
    // closed.
    [Fact]
    public async Task Reset_writes_refused_breaks()
    {
        var writes = new List<byte[]>();
        await using MySqlConnection connection = Connection(Join(OkAnswer(), Err(1047)), writes, "d", text: true);

        await connection.CreateCommand("DO 1").ExecuteAsync();
        Assert.True(await connection.ReturnToIdleAsync());
        DatabaseConnectionException failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await connection.CreateCommand("DO 2").ExecuteAsync()
        );

        Assert.True(failure.OutcomeUnknown);
        Assert.True(connection.IsBroken);
        Assert.IsType<DatabaseServerException>(failure.InnerException);
    }

    // Through the pool: C-11's counter records kind full for every reset and never clean, and each reset logs one
    // debug line naming the per-rent reset and what the previous rent left: a tracker entry, or an ERR number.
    [Fact]
    public async Task Reset_writes_count_and_log()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var received = new ConcurrentQueue<byte>();
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                received.Enqueue((await session.ReadPacketAsync(cancellation))![0]);
                await session.SendOkAsync(sessionState: [(SessionTrack.StateChange, [0x31])], cancellationToken: cancellation);
                for (int rent = 0; rent < 2; rent++)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        received.Enqueue((await session.ReadPacketAsync(cancellation))![0]);
                        await session.SendOkAsync(cancellationToken: cancellation);
                    }

                    received.Enqueue((await session.ReadPacketAsync(cancellation))![0]);
                    if (rent == 0)
                    {
                        await session.SendErrAsync(1146, "42S02", "Table 'd.t' doesn't exist", cancellation);
                    }
                    else
                    {
                        await session.SendOkAsync(cancellationToken: cancellation);
                    }
                }

                await session.ReadPacketAsync(cancellation);
            }
        );
        var log = new RecordingLogger();
        var options = new MySqlSourceOptions
        {
            Server = "127.0.0.1",
            Port = server.Port,
            Database = "d",
            UserId = "u",
            Password = "p",
            SslMode = MySqlSslMode.None,
            AllowPublicKeyRetrieval = true,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            MaximumPoolSize = 1,
            ForceTextProtocolForTest = true,
            Logger = log,
        };
        await using var source = new MySqlSource(options);
        var kinds = new ConcurrentQueue<string?>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, source.Pool!.Meter) && instrument.Name == "darkraise.data.connection.resets")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>(
            (_, value, tags, _) =>
            {
                foreach (KeyValuePair<string, object?> tag in tags)
                {
                    if (tag.Key == "kind")
                    {
                        for (long i = 0; i < value; i++)
                        {
                            kinds.Enqueue(tag.Value as string);
                        }
                    }
                }
            }
        );
        listener.Start();

        await using (DatabaseConnection lease = await source.OpenConnectionAsync(timeout.Token))
        {
            await lease.CreateCommand("SET @v = 1").ExecuteAsync(timeout.Token);
        }

        await using (DatabaseConnection lease = await source.OpenConnectionAsync(timeout.Token))
        {
            await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                await lease.CreateCommand("SELECT * FROM t").ExecuteAsync(timeout.Token)
            );
        }

        await using (DatabaseConnection lease = await source.OpenConnectionAsync(timeout.Token))
        {
            await lease.CreateCommand("DO 1").ExecuteAsync(timeout.Token);
        }

        Assert.Equal(
            [
                ComQuery,
                ComResetConnection,
                ComQuery,
                ComQuery,
                ComInitDb,
                ComQuery,
                ComQuery,
                ComResetConnection,
                ComQuery,
                ComQuery,
                ComInitDb,
                ComQuery,
                ComQuery,
            ],
            received.ToArray()
        );
        Assert.Equal(["full", "full"], kinds.ToArray());
        List<string> resets = [.. log.Lines.Where(line => line.StartsWith("Resetting the session", StringComparison.Ordinal))];
        Assert.Equal(2, resets.Count);
        Assert.All(resets, line => Assert.Contains("per-rent reset", line, StringComparison.Ordinal));
        Assert.Contains("statement 0", resets[0], StringComparison.Ordinal);
        Assert.Contains("state change", resets[0], StringComparison.Ordinal);
        Assert.Contains("statement 0", resets[1], StringComparison.Ordinal);
        Assert.Contains("error 1146", resets[1], StringComparison.Ordinal);
    }

    private static MySqlConnection Connection(
        byte[] script,
        List<byte[]> writes,
        string? database,
        bool text = false,
        bool connectionReset = true,
        bool activateAllRoles = false,
        ISimpleLogger? log = null
    )
    {
        var options = new MySqlSourceOptions
        {
            Server = "localhost",
            UserId = "u",
            Database = database,
            SslMode = MySqlSslMode.None,
            ForceTextProtocolForTest = text,
            ConnectionReset = connectionReset,
            Logger = log,
            // The COM_QUIT of the dispose is left out.
            WriteObserver = bytes =>
            {
                if (bytes.Length != 5 || bytes.Span[4] != 0x01)
                {
                    writes.Add(bytes.ToArray());
                }
            },
        };
        return MySqlConnection.ForStream(new MySqlScriptedStream(script), options, activateAllRoles: activateAllRoles);
    }

    // COM_STMT_PREPARE_OK with no columns, then a definition per parameter.
    private static byte[] PrepareAnswer(uint statementId, int parameters = 0)
    {
        var parts = new List<byte[]>
        {
            Packet(1, [0], UInt32(statementId), UInt16(0), UInt16((ushort)parameters), [0], UInt16(0)),
        };
        for (int i = 0; i < parameters; i++)
        {
            parts.Add(Packet((byte)(2 + i), Column("?")));
        }

        return Join([.. parts]);
    }

    private static byte[] Column(string name) =>
        Join(
            LengthEncoded("def"),
            LengthEncoded(""),
            LengthEncoded(""),
            LengthEncoded(""),
            LengthEncoded(name),
            LengthEncoded(""),
            [0x0C],
            UInt16(63),
            UInt32(11),
            [253],
            UInt16(0),
            [0],
            [0, 0]
        );

    private static byte[] OkAnswer(ulong affected = 0, (byte Type, byte[] Data)? state = null)
    {
        if (state is not { } entry)
        {
            return Packet(1, [0], LengthEncoded(affected), [0], UInt16(ServerStatus.Autocommit), [0, 0]);
        }

        byte[] entries = Join([entry.Type], LengthEncoded((ulong)entry.Data.Length), entry.Data);
        return Packet(
            1,
            [0],
            LengthEncoded(affected),
            [0],
            UInt16((ushort)(ServerStatus.Autocommit | ServerStatus.SessionStateChanged)),
            [0, 0],
            LengthEncoded(""),
            LengthEncoded((ulong)entries.Length),
            entries
        );
    }

    private static byte[] Err(int error) => Packet(1, [0xFF], UInt16((ushort)error), "#HY000"u8.ToArray(), "refused"u8.ToArray());

    // The command byte of each packet in one write.
    private static byte[] Commands(byte[] write) => [.. Payloads(write).Select(p => p[0])];

    // Each packet's payload after its command byte, as text.
    private static List<string> Texts(byte[] write) =>
        [.. Payloads(write).Select(p => Encoding.UTF8.GetString(p, 1, p.Length - 1))];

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

    private sealed class RecordingLogger : ISimpleLogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public string CategoryName => "test";

        public IReadOnlyList<string> Lines => [.. _lines];

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => _lines.Enqueue(message);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => _lines.Enqueue(message);

        public void Log(LogEvent logEvent) => _lines.Enqueue(logEvent.RenderedMessage);
    }
}
