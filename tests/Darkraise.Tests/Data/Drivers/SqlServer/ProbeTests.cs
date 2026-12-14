using System.Buffers.Binary;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Data.Testing;
using Darkraise.Data.Testing.Behaviour.SqlServer;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

// The protocol probes of spec S26 (Riskiest assumption): caller-built messages sent through the probe hooks (`SqlServerConnection.SendRawForTestAsync`) to every
// announced SQL Server, each response's token sequence written to standard error for the task notes. Opt-in
// (DARKRAISE_DATA_PROBES=1): the driver's own tests pin what spec §3.4 relies on.
public sealed class ProbeTests
{
    private const string ProbesVariable = "DARKRAISE_DATA_PROBES";
    private const byte ResetConnection = 0x08;
    private const ushort SelectCommand = 0xC1;

    // The driver's begin and end requests (spec §3.4).
    private const string Begin = "BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON";
    private const string Rollback = "SET IMPLICIT_TRANSACTIONS OFF; IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public Task Begin_order() =>
        OnEveryServerAsync(
            nameof(Begin_order),
            async (server, report) =>
            {
                await using (SqlServerConnection connection = await OpenAsync(server))
                {
                    IReadOnlyList<ProbeToken> tokens = await BatchAsync(
                        connection,
                        "SET IMPLICIT_TRANSACTIONS ON; BEGIN TRANSACTION; SELECT @@TRANCOUNT"
                    );
                    report("implicit first", tokens);
                    Assert.Equal(2, RowInt(tokens));
                    report("cleanup", await BatchAsync(connection, Rollback));
                }

                await using (SqlServerConnection connection = await OpenAsync(server))
                {
                    IReadOnlyList<ProbeToken> tokens = await BatchAsync(
                        connection,
                        "BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON; SELECT @@TRANCOUNT"
                    );
                    report("begin first", tokens);
                    Assert.Equal(1, RowInt(tokens));
                    Assert.Equal([EnvChangeType.BeginTransaction], EnvChanges(tokens));
                    report("cleanup", await BatchAsync(connection, Rollback));
                }
            }
        );

    [Fact]
    public Task Mid_request_rollback() =>
        OnEveryServerAsync(
            nameof(Mid_request_rollback),
            async (server, report) =>
            {
                await using Tables tables = await Tables.CreateAsync(server);
                await using (SqlServerConnection connection = await OpenAsync(server))
                {
                    report("begin", await BatchAsync(connection, "SET XACT_ABORT ON; " + Begin));
                    IReadOnlyList<ProbeToken> tokens = await RpcAsync(
                        connection,
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 1),
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 10),
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 11)
                    );
                    report("2627 under XACT_ABORT", tokens);
                    Assert.Contains(2627, Errors(tokens));
                    // The error aborts the rest of the message: only the first call's DONEPROC arrives.
                    Assert.Equal([EnvChangeType.RollbackTransaction], EnvChanges(tokens));
                    Assert.Single(Dones(tokens), done => done.Type == TokenType.DoneProc);
                    report("rollback request", await BatchAsync(connection, Rollback));
                    Assert.Equal(0L, connection.TransactionDescriptor);
                    Assert.Equal(0, await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id >= 10"));
                }

                await using (SqlServerConnection connection = await OpenAsync(server))
                {
                    report("begin", await BatchAsync(connection, "SET DEADLOCK_PRIORITY LOW; " + Begin));
                    report("lock", await BatchAsync(connection, $"UPDATE {tables.A} SET v = v + 1 WHERE id = 1"));
                    IReadOnlyList<ProbeToken> tokens = await DeadlockAsync(
                        server,
                        tables,
                        connection,
                        () =>
                            Rpc(
                                Call(connection, $"UPDATE {tables.B} SET v = v + @p0 WHERE id = 1", 1),
                                Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 12),
                                Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 13)
                            )
                    );
                    report("deadlock victim", tokens);
                    Assert.Contains(1205, Errors(tokens));
                    Assert.Equal(EnvChangeType.RollbackTransaction, EnvChanges(tokens)[0]);
                    report("rollback request", await BatchAsync(connection, Rollback));
                    Assert.Equal(0L, connection.TransactionDescriptor);
                    Assert.Equal(0, await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id >= 10"));
                }
            }
        );

    [Fact]
    public Task Stale_descriptor() =>
        OnEveryServerAsync(
            nameof(Stale_descriptor),
            async (server, report) =>
            {
                await using Tables tables = await Tables.CreateAsync(server);
                await using SqlServerConnection connection = await OpenAsync(server);
                IReadOnlyList<ProbeToken> begin = await BatchAsync(connection, "SET XACT_ABORT ON; " + Begin);
                report("begin", begin);
                long old = BeginDescriptor(begin);
                report(
                    "2627 under XACT_ABORT",
                    await RpcAsync(
                        connection,
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 1),
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 10)
                    )
                );
                report("rollback request", await BatchAsync(connection, Rollback));

                IReadOnlyList<ProbeToken> zero = await BatchAsync(connection, "SELECT 1", descriptor: 0);
                report("descriptor 0", zero);
                Assert.Empty(Errors(zero));
                Assert.Equal(1, RowInt(zero));

                IReadOnlyList<ProbeToken> stale = await BatchAsync(connection, "SELECT 1", descriptor: old);
                report($"old descriptor {old:X16}", stale);
                // Observed on 2022 and 2025 (task 9): INFO 3926, ERROR 3971, and the connection stays usable.
                Assert.Contains(3971, Errors(stale));
                Assert.Equal(1, await ScalarAsync(connection, "SELECT 1"));
            }
        );

    [Fact]
    public Task Implicit_inside_sp_executesql() =>
        OnEveryServerAsync(
            nameof(Implicit_inside_sp_executesql),
            async (server, report) =>
            {
                await using Tables tables = await Tables.CreateAsync(server);
                await using SqlServerConnection connection = await OpenAsync(server);
                report("implicit on", await BatchAsync(connection, "SET IMPLICIT_TRANSACTIONS ON"));
                Assert.Equal(0L, connection.TransactionDescriptor);
                IReadOnlyList<ProbeToken> tokens = await RpcAsync(
                    connection,
                    Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 40)
                );
                report("parameterized INSERT", tokens);
                Assert.Equal([EnvChangeType.BeginTransaction], EnvChanges(tokens));
                Assert.DoesNotContain(266, Errors(tokens));
                Assert.Empty(Errors(tokens));
                report("rollback request", await BatchAsync(connection, Rollback));
                Assert.Equal(0, await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id = 40"));
            }
        );

    [Fact]
    public Task Parameter_limit() =>
        OnEveryServerAsync(
            nameof(Parameter_limit),
            async (server, report) =>
            {
                await using SqlServerConnection connection = await OpenAsync(server);
                DatabaseCommand command = connection.CreateCommand("SELECT @p0 + @p2097");
                for (int i = 0; i < RequestWriter.MaxParameters; i++)
                {
                    command.Parameters.Add(i);
                }

                RowReader reader = await command.ExecuteReaderAsync(Cancellation);
                await using (reader)
                {
                    Assert.True(await reader.ReadAsync(Cancellation));
                    Assert.Equal(2097, reader.GetInt32(0));
                }

                // RequestWriter refuses a 2,099th parameter, so it is appended to the encoded call by hand.
                var parameters = new SqlServerParameterWriter();
                for (int i = 0; i < RequestWriter.MaxParameters; i++)
                {
                    parameters.Add(i);
                }

                byte[] call = Encode(writer =>
                    RequestWriter.WriteRpc(
                        writer,
                        connection.TransactionDescriptor,
                        connection.Collation,
                        "SELECT @p0",
                        parameters
                    )
                );
                string name = "@p" + RequestWriter.MaxParameters;
                byte[] extra = [(byte)name.Length, .. Encoding.Unicode.GetBytes(name), 0, ColumnMetadata.IntN, 4, 4, 1, 0, 0, 0];
                IReadOnlyList<ProbeToken> tokens = await connection.SendRawForTestAsync(
                    PacketType.Rpc,
                    (byte[])[.. call, .. extra],
                    0,
                    Cancellation
                );
                report("2,099 caller parameters", tokens);
                Assert.NotEmpty(Errors(tokens));
                Assert.Equal(1, await ScalarAsync(connection, "SELECT 1"));
            }
        );

    [Fact]
    public Task Count_tokens() =>
        OnEveryServerAsync(
            nameof(Count_tokens),
            async (server, report) =>
            {
                await using Tables tables = await Tables.CreateAsync(server);
                await using SqlServerConnection connection = await OpenAsync(server);
                await ScalarAsync(connection, $"INSERT INTO {tables.A} (id, v) VALUES (2, 0); SELECT 0");

                IReadOnlyList<ProbeToken> update = await RpcAsync(
                    connection,
                    Call(connection, $"UPDATE {tables.A} SET v = v + @p0 WHERE id IN (1, 2)", 1)
                );
                report("UPDATE of two rows", update);
                Done counted = Assert.Single(Dones(update), done => done.Type == TokenType.DoneInProc);
                Assert.True((counted.Status & DoneStatus.Count) != 0, "the UPDATE's DONEINPROC carries Count");
                Assert.Equal(2L, counted.Count);
                Assert.NotEqual(SelectCommand, counted.Command);

                IReadOnlyList<ProbeToken> output = await RpcAsync(
                    connection,
                    Call(connection, $"INSERT INTO {tables.A} (id, v) OUTPUT inserted.id VALUES (@p0, 0)", 3)
                );
                report("INSERT … OUTPUT", output);
                Assert.Single(output, token => token.Type == TokenType.ColMetadata);
                Assert.Single(output, token => token.Type is TokenType.Row or TokenType.NbcRow);
                Done inserted = Assert.Single(Dones(output), done => done.Type == TokenType.DoneInProc);
                Assert.True((inserted.Status & DoneStatus.Count) != 0, "the INSERT's DONEINPROC carries Count");
                Assert.Equal(1L, inserted.Count);

                report("begin", await BatchAsync(connection, Begin));
                IReadOnlyList<ProbeToken> save = await RpcAsync(connection, Call(connection, "SAVE TRANSACTION s"));
                report("SAVE TRANSACTION", save);
                Assert.DoesNotContain(save, token => token.Type == TokenType.ColMetadata);
                Assert.Empty(Errors(save));
                report("rollback request", await BatchAsync(connection, Rollback));
            }
        );

    [Fact]
    public Task Batch_aborting_errors() =>
        OnEveryServerAsync(
            nameof(Batch_aborting_errors),
            async (server, report) =>
            {
                await using Tables tables = await Tables.CreateAsync(server);
                await using (SqlServerConnection connection = await OpenAsync(server))
                {
                    IReadOnlyList<ProbeToken> tokens = await RpcAsync(
                        connection,
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 30),
                        Call(connection, "SELECT CONVERT(int, N'x' + CONVERT(nvarchar(10), @p0))", 1),
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 31)
                    );
                    report("245 in the second call", tokens);
                    Assert.Contains(245, Errors(tokens));
                    // 245 aborts the rest of the message: the third call does not run.
                    Assert.Equal(2, Dones(tokens).Count(done => done.Type == TokenType.DoneProc));
                    Assert.Equal(1, await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id = 30"));
                    Assert.Equal(0, await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id = 31"));

                    // A statement-level error (2627 with XACT_ABORT off) lets the later calls run.
                    IReadOnlyList<ProbeToken> statement = await RpcAsync(
                        connection,
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 32),
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 1),
                        Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 33)
                    );
                    report("2627 in the second call", statement);
                    Assert.Contains(2627, Errors(statement));
                    Assert.Equal(3, Dones(statement).Count(done => done.Type == TokenType.DoneProc));
                    Assert.Equal(1, await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id = 33"));
                }

                await using (SqlServerConnection connection = await OpenAsync(server))
                {
                    report("begin", await BatchAsync(connection, "SET DEADLOCK_PRIORITY LOW; BEGIN TRANSACTION"));
                    report("lock", await BatchAsync(connection, $"UPDATE {tables.A} SET v = v + 1 WHERE id = 1"));
                    IReadOnlyList<ProbeToken> tokens = await DeadlockAsync(
                        server,
                        tables,
                        connection,
                        () =>
                            Rpc(
                                Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 20),
                                Call(connection, $"UPDATE {tables.B} SET v = v + @p0 WHERE id = 1", 1),
                                Call(connection, $"INSERT INTO {tables.A} (id, v) VALUES (@p0, 0)", 21)
                            )
                    );
                    report("1205 in the second call", tokens);
                    Assert.Contains(1205, Errors(tokens));
                    Assert.Equal(TokenType.DoneProc, tokens[^1].Type);
                    Assert.Equal(0, Dones(tokens)[^1].Status & DoneStatus.More);
                    // 1205 aborts the rest of the message too: the third call does not run.
                    Assert.Equal(2, Dones(tokens).Count(done => done.Type == TokenType.DoneProc));
                    report("rollback request", await BatchAsync(connection, Rollback));
                    int third = await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id = 21");
                    int first = await ScalarAsync(connection, $"SELECT COUNT(*) FROM {tables.A} WHERE id = 20");
                    Console.Error.WriteLine(
                        $"probe {nameof(Batch_aborting_errors)} {server.Id}: after the 1205, row 20 count {first}, row 21 (third call) count {third}"
                    );
                    Assert.Equal(0, first);
                }
            }
        );

    [Fact]
    public Task Reset_ack_position() =>
        OnEveryServerAsync(
            nameof(Reset_ack_position),
            async (server, report) =>
            {
                await using SqlServerConnection connection = await OpenAsync(server);
                IReadOnlyList<ProbeToken> tokens = await BatchAsync(connection, "SELECT 1", status: ResetConnection);
                report("reset request", tokens);
                int ack = IndexOfEnvChange(tokens, EnvChangeType.ResetAck);
                Assert.True(ack >= 0, "the response carries ENVCHANGE 18");
                Assert.Equal(0, ack);
                Assert.Equal(1, RowInt(tokens));
            }
        );

    [Fact]
    public Task User_options() =>
        OnEveryServerAsync(
            nameof(User_options),
            async (server, report) =>
            {
                // The admin login has no user in the test database, so it works from master.
                SqlServerSourceOptions adminOptions = SqlServerServers.Options(server, "admin");
                adminOptions.Pooling = false;
                adminOptions.InitialCatalog = "master";
                await using var adminSource = new SqlServerSource(adminOptions);
                DatabaseConnection admin = await adminSource.OpenConnectionAsync(Cancellation);
                await using (admin)
                {
                    int original = await ScalarAsync(
                        admin,
                        "SELECT CONVERT(int, value_in_use) FROM sys.configurations WHERE name = 'user options'"
                    );
                    var findings = new List<string>();
                    try
                    {
                        foreach (int bit in (int[])[2, 512, 16384])
                        {
                            await using SqlServerConnection before = await OpenAsync(server);
                            await admin
                                .CreateCommand($"EXEC sp_configure 'user options', {bit | original}; RECONFIGURE")
                                .ExecuteAsync(Cancellation);

                            // Observed on 2022 and 2025: bit 2 never reaches a TDS login (the server turns implicit
                            // transactions off for it), 512 and 16384 do (the session check refuses 512), and a reset
                            // applies the server's current user options, not those of the session's login.
                            string login;
                            try
                            {
                                await using SqlServerConnection after = await OpenAsync(server);
                                int options = await ScalarAsync(after, "SELECT @@OPTIONS");
                                login = $"new login @@OPTIONS {options}";
                                if ((options & bit) == 0 != (bit == 2))
                                {
                                    findings.Add($"bit {bit}: a new login's @@OPTIONS is {options}");
                                }
                            }
                            catch (DatabaseConnectionException e)
                            {
                                login = $"new login refused: {e.Message}";
                                if (bit != 512)
                                {
                                    findings.Add($"bit {bit}: a new login is refused");
                                }
                            }

                            IReadOnlyList<ProbeToken> reset = await BatchAsync(
                                before,
                                "SELECT @@OPTIONS",
                                status: ResetConnection
                            );
                            int resetOptions = RowInt(reset);
                            Console.Error.WriteLine(
                                $"probe {nameof(User_options)} {server.Id}: bit {bit}: {login}; reset of a session logged in before: @@OPTIONS {resetOptions}"
                            );
                            report($"bit {bit}, reset of a session logged in before", reset);
                            if ((resetOptions & bit) == 0 != (bit == 2))
                            {
                                findings.Add($"bit {bit}: a reset of a session logged in before gives @@OPTIONS {resetOptions}");
                            }

                            await admin
                                .CreateCommand($"EXEC sp_configure 'user options', {original}; RECONFIGURE")
                                .ExecuteAsync(Cancellation);
                        }
                    }
                    finally
                    {
                        await admin
                            .CreateCommand($"EXEC sp_configure 'user options', {original}; RECONFIGURE")
                            .ExecuteAsync(CancellationToken.None);
                    }

                    Assert.True(findings.Count == 0, string.Join("; ", findings));
                }
            }
        );

    [Fact]
    public Task Ignore_and_attention() =>
        OnEveryServerAsync(
            nameof(Ignore_and_attention),
            async (server, report) =>
            {
                // Every packet but a message's last is of the negotiated size, or the server closes the connection.
                var outcomes = new List<string>();
                foreach (string step in (string[])["framing", "ignore then SELECT 1", "ignore then attention"])
                {
                    await using SqlServerConnection connection = await OpenAsync(server);
                    byte[] payload = BatchPayload(
                        "SELECT 1 --" + new string('x', connection.PacketSize / 2),
                        connection.TransactionDescriptor
                    );
                    int first = connection.PacketSize - TdsPacketWriter.HeaderSize;
                    byte last =
                        step == "framing" ? PacketStatus.EndOfMessage : (byte)(PacketStatus.EndOfMessage | PacketStatus.Ignore);
                    var packets = new List<(byte Type, byte Status, ReadOnlyMemory<byte> Payload)>
                    {
                        (PacketType.SqlBatch, 0, payload.AsMemory(0, first)),
                        (PacketType.SqlBatch, last, payload.AsMemory(first)),
                    };
                    if (step == "ignore then SELECT 1")
                    {
                        packets.Add(
                            (
                                PacketType.SqlBatch,
                                PacketStatus.EndOfMessage,
                                BatchPayload("SELECT 2", connection.TransactionDescriptor)
                            )
                        );
                    }

                    IReadOnlyList<ProbeToken> tokens;
                    try
                    {
                        tokens = await connection.SendPacketsForTestAsync(
                            packets,
                            thenAttention: step == "ignore then attention",
                            TimeSpan.FromSeconds(2),
                            Cancellation
                        );
                    }
                    catch (DatabaseConnectionException e)
                    {
                        Console.Error.WriteLine($"probe {nameof(Ignore_and_attention)} {server.Id}: {step}: {e.Message}");
                        outcomes.Add($"{step}: {e.Message}");
                        continue;
                    }

                    report(step, tokens);
                    bool expected = step switch
                    {
                        "framing" => Errors(tokens).Count == 0 && RowInt(tokens) == 1,
                        "ignore then SELECT 1" => Errors(tokens).Count == 0 && RowInt(tokens) == 2,
                        _ => Dones(tokens).Count(done => (done.Status & DoneStatus.Attention) != 0) == 1
                            && tokens[^1].Type == TokenType.Done
                            && (Dones(tokens)[^1].Status & DoneStatus.Attention) != 0,
                    };
                    if (!expected)
                    {
                        outcomes.Add($"{step}: {Describe(tokens)}");
                    }
                    else if (await ScalarAsync(connection, "SELECT 1") != 1)
                    {
                        outcomes.Add($"{step}: SELECT 1 after it failed");
                    }
                }

                Assert.True(outcomes.Count == 0, string.Join("; ", outcomes));
            }
        );

    [Fact]
    public Task Snapshot_restore() =>
        OnEveryServerAsync(
            nameof(Snapshot_restore),
            async (server, report) =>
            {
                await using Tables tables = await Tables.CreateAsync(server);
                await using SqlServerConnection connection = await OpenAsync(server);
                report("begin", await BatchAsync(connection, "SET TRANSACTION ISOLATION LEVEL SNAPSHOT; " + Begin));
                IReadOnlyList<ProbeToken> read = await BatchAsync(connection, $"SELECT COUNT(*) FROM {tables.A}");
                report("read", read);
                Assert.Empty(Errors(read));
                IReadOnlyList<ProbeToken> end = await BatchAsync(
                    connection,
                    "SET IMPLICIT_TRANSACTIONS OFF; SET TRANSACTION ISOLATION LEVEL READ COMMITTED; COMMIT TRANSACTION"
                );
                report("end request", end);
                Assert.Empty(Errors(end));
                Assert.Equal([EnvChangeType.CommitTransaction], EnvChanges(end));
                Assert.Equal(0L, connection.TransactionDescriptor);
                Assert.Equal(
                    2,
                    await ScalarAsync(
                        connection,
                        "SELECT CONVERT(int, transaction_isolation_level) FROM sys.dm_exec_sessions WHERE session_id = @@SPID"
                    )
                );
            }
        );

    [Fact]
    public Task Prepare_across_reset() =>
        OnEveryServerAsync(
            nameof(Prepare_across_reset),
            async (server, report) =>
            {
                await using SqlServerConnection connection = await OpenAsync(server);
                IReadOnlyList<ProbeToken> prepare = await BatchAsync(
                    connection,
                    "DECLARE @h int; EXEC sp_prepare @h OUTPUT, N'@p0 int', N'SELECT @p0'; SELECT @h"
                );
                report("sp_prepare", prepare);
                int handle = RowInt(prepare);
                IReadOnlyList<ProbeToken> before = await BatchAsync(connection, $"EXEC sp_execute {handle}, 7");
                report("sp_execute before the reset", before);
                Assert.Empty(Errors(before));

                report("reset request", await BatchAsync(connection, "SELECT 1", status: ResetConnection));
                IReadOnlyList<ProbeToken> after = await BatchAsync(connection, $"EXEC sp_execute {handle}, 7");
                report("sp_execute after the reset", after);
                Assert.NotEmpty(Errors(after));
                Assert.Equal(1, await ScalarAsync(connection, "SELECT 1"));
            }
        );

    private static async Task OnEveryServerAsync(
        string probe,
        Func<DatabaseServer, Action<string, IReadOnlyList<ProbeToken>>, Task> run
    )
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(ProbesVariable) == "1",
            $"the protocol probes run only with {ProbesVariable}=1"
        );
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        Assert.True(announcement.Problems.Count == 0, string.Join("; ", announcement.Problems));
        DatabaseServer[] servers = [.. announcement.Servers.Where(server => server.Provider == "sqlserver")];
        Assert.SkipUnless(servers.Length > 0, "no SQL Server announced (DARKRAISE_DATA_SERVERS)");
        foreach (DatabaseServer server in servers)
        {
            await run(
                server,
                (step, tokens) => Console.Error.WriteLine($"probe {probe} {server.Id}: {step}: {Describe(tokens)}")
            );
        }
    }

    private static async Task<SqlServerConnection> OpenAsync(DatabaseServer server)
    {
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.Pooling = false;
        options.CancellationTimeout = TimeSpan.FromSeconds(30);
        await using var source = new SqlServerSource(options);
        return SqlServerServers.Session(await source.OpenConnectionAsync(Cancellation));
    }

    private static async Task<int> ScalarAsync(DatabaseConnection connection, string sql)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(Cancellation);
        await using (reader)
        {
            Assert.True(await reader.ReadAsync(Cancellation), $"{sql} returns a row");
            return reader.GetInt32(0);
        }
    }

    // Session `victim` holds the lock on row 1 of A inside its transaction. Another session, with the higher deadlock
    // priority, takes row 1 of B and waits for A's row; the victim's request then updates B's row and is chosen.
    private static async Task<IReadOnlyList<ProbeToken>> DeadlockAsync(
        DatabaseServer server,
        Tables tables,
        SqlServerConnection victim,
        Func<ReadOnlyMemory<byte>> request
    )
    {
        await using SqlServerConnection other = await OpenAsync(server);
        await other
            .CreateCommand($"SET DEADLOCK_PRIORITY HIGH; BEGIN TRANSACTION; UPDATE {tables.B} SET v = v + 1 WHERE id = 1")
            .ExecuteAsync(Cancellation);
        Task<long> blocked = other
            .CreateCommand($"UPDATE {tables.A} SET v = v + 1 WHERE id = 1")
            .ExecuteAsync(Cancellation)
            .AsTask();
        await Task.Delay(TimeSpan.FromSeconds(1), Cancellation);
        Assert.False(blocked.IsCompleted, "the other session waits for row 1 of A");
        IReadOnlyList<ProbeToken> tokens = await victim.SendRawForTestAsync(PacketType.Rpc, request(), 0, Cancellation);
        await blocked;
        await other.CreateCommand("ROLLBACK TRANSACTION").ExecuteAsync(Cancellation);
        return tokens;
    }

    private static ValueTask<IReadOnlyList<ProbeToken>> BatchAsync(
        SqlServerConnection connection,
        string sql,
        long? descriptor = null,
        byte status = 0
    ) =>
        connection.SendRawForTestAsync(
            PacketType.SqlBatch,
            BatchPayload(sql, descriptor ?? connection.TransactionDescriptor),
            status,
            Cancellation
        );

    private static byte[] BatchPayload(string sql, long descriptor) =>
        [.. SqlServerConnection.AllHeadersForTest(descriptor).Span, .. Encoding.Unicode.GetBytes(sql)];

    // One sp_executesql call encoded by RequestWriter with the current descriptor, ALL_HEADERS included.
    private static byte[] Call(SqlServerConnection connection, string sql, params int[] values)
    {
        var parameters = new SqlServerParameterWriter();
        foreach (int value in values)
        {
            parameters.Add(value);
        }

        return Encode(writer =>
            RequestWriter.WriteRpc(writer, connection.TransactionDescriptor, connection.Collation, sql, parameters)
        );
    }

    // One RPC message of several calls: ALL_HEADERS once, the calls separated by 0xFF (MS-TDS 2.2.6.6).
    private static byte[] Rpc(params byte[][] calls)
    {
        var message = new List<byte>(calls[0]);
        foreach (byte[] call in calls.Skip(1))
        {
            message.Add(0xFF);
            message.AddRange(call.AsSpan(RequestWriter.AllHeadersLength));
        }

        return [.. message];
    }

    private static ValueTask<IReadOnlyList<ProbeToken>> RpcAsync(SqlServerConnection connection, params byte[][] calls) =>
        connection.SendRawForTestAsync(PacketType.Rpc, Rpc(calls), 0, Cancellation);

    // The payload RequestWriter frames, its packet headers removed.
    private static byte[] Encode(Action<TdsPacketWriter> write)
    {
        using var writer = new TdsPacketWriter(32768);
        write(writer);
        ReadOnlySpan<byte> framed = writer.Complete().Span;
        var payload = new List<byte>(framed.Length);
        while (!framed.IsEmpty)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(framed[2..]);
            payload.AddRange(framed[TdsPacketWriter.HeaderSize..length]);
            framed = framed[length..];
        }

        return [.. payload];
    }

    private readonly record struct Done(byte Type, ushort Status, ushort Command, long Count);

    private static List<Done> Dones(IReadOnlyList<ProbeToken> tokens) =>
        [
            .. tokens
                .Where(token => token.Type is TokenType.Done or TokenType.DoneProc or TokenType.DoneInProc)
                .Select(token => new Done(
                    token.Type,
                    BinaryPrimitives.ReadUInt16LittleEndian(token.Bytes.Span[1..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(token.Bytes.Span[3..]),
                    BinaryPrimitives.ReadInt64LittleEndian(token.Bytes.Span[5..])
                )),
        ];

    private static List<int> Errors(IReadOnlyList<ProbeToken> tokens) =>
        [
            .. tokens
                .Where(token => token.Type == TokenType.Error)
                .Select(token => BinaryPrimitives.ReadInt32LittleEndian(token.Bytes.Span[3..])),
        ];

    // The transaction ENVCHANGEs (8, 9, 10, 17) in order; the session's others are left out.
    private static List<byte> EnvChanges(IReadOnlyList<ProbeToken> tokens) =>
        [
            .. tokens
                .Where(token => token.Type == TokenType.EnvChange)
                .Select(token => token.Bytes.Span[3])
                .Where(type => type is 8 or 9 or 10 or 17),
        ];

    private static int IndexOfEnvChange(IReadOnlyList<ProbeToken> tokens, byte type)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == TokenType.EnvChange && tokens[i].Bytes.Span[3] == type)
            {
                return i;
            }
        }

        return -1;
    }

    private static long BeginDescriptor(IReadOnlyList<ProbeToken> tokens)
    {
        ProbeToken begin = tokens.Single(token =>
            token.Type == TokenType.EnvChange && token.Bytes.Span[3] == EnvChangeType.BeginTransaction
        );
        return BinaryPrimitives.ReadInt64LittleEndian(begin.Bytes.Span[5..]);
    }

    // The last int column of the response's only row: an INT4 or an INTN(4) field ends the token either way.
    private static int RowInt(IReadOnlyList<ProbeToken> tokens) =>
        BinaryPrimitives.ReadInt32LittleEndian(
            tokens.Single(token => token.Type is TokenType.Row or TokenType.NbcRow).Bytes.Span[^4..]
        );

    private static string Describe(IReadOnlyList<ProbeToken> tokens) =>
        string.Join(
            " ",
            tokens.Select(token =>
            {
                ReadOnlySpan<byte> bytes = token.Bytes.Span;
                return token.Type switch
                {
                    TokenType.EnvChange => $"ENVCHANGE({bytes[3]})",
                    TokenType.Error => $"ERROR({BinaryPrimitives.ReadInt32LittleEndian(bytes[3..])},class {bytes[8]})",
                    TokenType.Info => $"INFO({BinaryPrimitives.ReadInt32LittleEndian(bytes[3..])})",
                    TokenType.Done or TokenType.DoneProc or TokenType.DoneInProc =>
                        $"{(token.Type == TokenType.Done ? "DONE" : token.Type == TokenType.DoneProc ? "DONEPROC" : "DONEINPROC")}"
                            + $"(0x{BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]):X2},cmd 0x{BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..]):X2},{BinaryPrimitives.ReadInt64LittleEndian(bytes[5..])})",
                    TokenType.ColMetadata => "COLMETADATA",
                    TokenType.Row => "ROW",
                    TokenType.NbcRow => "NBCROW",
                    TokenType.ReturnStatus => $"RETURNSTATUS({BinaryPrimitives.ReadInt32LittleEndian(bytes[1..])})",
                    TokenType.ReturnValue => "RETURNVALUE",
                    _ => $"0x{token.Type:X2}",
                };
            })
        );

    // Two tables of (id int PRIMARY KEY, v int) holding row (1, 0), dropped through a fresh session.
    private sealed class Tables : IAsyncDisposable
    {
        private readonly DatabaseServer _server;

        private Tables(DatabaseServer server, string name)
        {
            _server = server;
            A = name + "_a";
            B = name + "_b";
        }

        public string A { get; }

        public string B { get; }

        public static async Task<Tables> CreateAsync(DatabaseServer server)
        {
            var tables = new Tables(server, $"probe_{Guid.NewGuid():N}");
            await using SqlServerConnection connection = await OpenAsync(server);
            await connection
                .CreateCommand(
                    $"CREATE TABLE {tables.A} (id int PRIMARY KEY, v int); CREATE TABLE {tables.B} (id int PRIMARY KEY, v int); "
                        + $"INSERT INTO {tables.A} VALUES (1, 0); INSERT INTO {tables.B} VALUES (1, 0)"
                )
                .ExecuteAsync(Cancellation);
            return tables;
        }

        public async ValueTask DisposeAsync()
        {
            await using SqlServerConnection connection = await OpenAsync(_server);
            await connection
                .CreateCommand($"DROP TABLE IF EXISTS {A}; DROP TABLE IF EXISTS {B}")
                .ExecuteAsync(CancellationToken.None);
        }
    }
}
