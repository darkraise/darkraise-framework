using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Testing;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Drivers;

// Acceptance tests of the PostgreSQL driver spec (docs/dforge/specs/2026-11-30-data-postgres-driver-design.md), written from
// its Acceptance section. A statement with a test here is named a<n>_...; the statements that only a CI run, a pool run or
// a NativeAOT publish can show (A23, A24, A27, and the NativeAOT half of A33) have no test in this file.
// The tests that need a server read the servers file named by DARKRAISE_DATA_SERVERS (tools/data/servers.py up) and run
// against every PostgreSQL server in it; the tests that need a server the real ones cannot be (a refusing, a lying or a
// stalling server) script one on the loopback interface.
// One collection with BehaviourSuiteTests: a33 runs that class in a second process on the same servers, and its rows
// that count the server's schemas or its sessions in a transaction fail when the two processes overlap.
[Collection("DataServers")]
public sealed class DataPostgresDriverAcceptance
{
    private const string Utf8Marker = "qa";

    // ------------------------------------------------------------------ helpers

    private static List<DatabaseServer> Servers()
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        List<DatabaseServer> servers = [.. announcement.Servers.Where(server => server.Provider == "postgres")];
        Assert.SkipUnless(servers.Count > 0, "no PostgreSQL server announced in DARKRAISE_DATA_SERVERS");
        return servers;
    }

    private static PostgresSourceOptions Opts(
        DatabaseServer server,
        string? role = null,
        PostgresSslMode mode = PostgresSslMode.VerifyFull
    )
    {
        DatabaseRole? login = role is null ? null : server.Roles[role];
        return new PostgresSourceOptions
        {
            Host = server.Host,
            Port = server.Port,
            Database = server.Database,
            Username = login?.User ?? server.User,
            Password = login?.Password ?? server.Password,
            SslMode = mode,
            RootCertificate = mode is PostgresSslMode.VerifyFull or PostgresSslMode.VerifyCA ? server.Ca : null,
            ApplicationName = $"{Utf8Marker}-{Guid.NewGuid():N}",
        };
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string Escape(string value) => Uri.EscapeDataString(value);

    private static async Task ExecAsync(DatabaseConnection connection, string sql)
    {
        await connection.CreateCommand(sql).ExecuteAsync();
    }

    private static async Task<long> CountAsync(DatabaseConnection connection, string sql)
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        long value = reader.GetInt64(0);
        Assert.False(await reader.ReadAsync());
        return value;
    }

    private static async Task<string> TextAsync(DatabaseConnection connection, string sql)
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        string value = reader.GetString(0);
        Assert.False(await reader.ReadAsync());
        return value;
    }

    private static async Task<int> SelectOneAsync(PostgresSource source)
    {
        await using DatabaseConnection connection = await source.OpenConnectionAsync();
        DatabaseCommand command = connection.CreateCommand("SELECT 1");
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetInt32(0);
    }

    // The next command on a pooled connection sees exactly its own result: one row, its own marker, nothing else.
    private static async Task AssertNextCommandOwnAsync(PostgresSource source, int marker, string from = "")
    {
        await using DatabaseConnection connection = await source.OpenConnectionAsync();
        DatabaseCommand command = connection.CreateCommand($"SELECT $1::int4 AS marker, 'own'::text AS tag {from}");
        command.Parameters.Add(marker);
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(marker, reader.GetInt32(0));
        Assert.Equal("own", reader.GetString(1));
        Assert.False(await reader.ReadAsync());
        Assert.False(await reader.NextResultAsync());
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
        {
            root = Path.GetDirectoryName(root);
        }

        Assert.NotNull(root);
        return root;
    }

    private static string Show(object? value) =>
        value switch
        {
            null => "<null>",
            byte[] bytes => Convert.ToHexString(bytes),
            DateTime time => time.ToString("O", CultureInfo.InvariantCulture) + "/" + time.Kind,
            DateTimeOffset offset => offset.ToString("O", CultureInfo.InvariantCulture),
            float single => single.ToString("R", CultureInfo.InvariantCulture),
            double number => number.ToString("R", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

    private static string Digits(string text) =>
        text.Replace(",", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal);

    private static async Task<(int Exit, string Output)> RunTestHostAsync(
        string dll,
        IEnumerable<string> arguments,
        TimeSpan timeout,
        IDictionary<string, string>? environment = null
    )
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(dll);
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach ((string key, string value) in environment)
            {
                start.Environment[key] = value;
            }
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{dll} {string.Join(' ', arguments)} did not finish within {timeout}");
        }

        return (process.ExitCode, await output + await error);
    }

    // ------------------------------------------------------------------ scripted servers

    private static byte[] Msg(byte type, Action<Wire>? fill = null)
    {
        var body = new Wire();
        fill?.Invoke(body);
        byte[] bytes = body.ToArray();
        var message = new byte[5 + bytes.Length];
        message[0] = type;
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(1), bytes.Length + 4);
        bytes.CopyTo(message, 5);
        return message;
    }

    private static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(part => part)];

    private static byte[] ErrorMessage(string sqlState, string message, string severity = "ERROR", string? routine = null) =>
        Msg(
            (byte)'E',
            w =>
            {
                w.B((byte)'S').Z(severity).B((byte)'V').Z(severity).B((byte)'C').Z(sqlState).B((byte)'M').Z(message);
                if (routine is not null)
                {
                    w.B((byte)'R').Z(routine);
                }

                w.B(0);
            }
        );

    private static byte[] ReadyMessage(char status = 'I') => Msg((byte)'Z', w => w.B((byte)status));

    private static byte[] RowDescription(int columns, int typeOid, short typeLength, string prefix = "c") =>
        Msg(
            (byte)'T',
            w =>
            {
                w.I16((short)columns);
                for (int i = 0; i < columns; i++)
                {
                    w.Z($"{prefix}{i}").I32(0).I16(0).I32(typeOid).I16(typeLength).I32(-1).I16(1);
                }
            }
        );

    private static byte[] Int4Row(int columns, int value) =>
        Msg(
            (byte)'D',
            w =>
            {
                w.I16((short)columns);
                for (int i = 0; i < columns; i++)
                {
                    w.I32(4).I32(value + i);
                }
            }
        );

    private static byte[] TextRow(params int[] lengths) =>
        Msg(
            (byte)'D',
            w =>
            {
                w.I16((short)lengths.Length);
                foreach (int length in lengths)
                {
                    w.I32(length).Raw(new byte[length]);
                }
            }
        );

    private static byte[] StartupReply() =>
        Cat(
            Msg((byte)'R', w => w.I32(0)),
            Msg((byte)'S', w => w.Z("server_version").Z("16.0")),
            Msg((byte)'S', w => w.Z("server_encoding").Z("UTF8")),
            Msg((byte)'S', w => w.Z("client_encoding").Z("UTF8")),
            Msg((byte)'S', w => w.Z("DateStyle").Z("ISO, MDY")),
            Msg((byte)'S', w => w.Z("integer_datetimes").Z("on")),
            Msg((byte)'S', w => w.Z("standard_conforming_strings").Z("on")),
            Msg((byte)'K', w => w.I32(4242).I32(1717)),
            ReadyMessage()
        );

    // The answer of a server to one extended-query pipeline of "SELECT <value>" (one int4 column): what a PostgreSQL
    // server sends for Parse, Bind, Describe, Execute, Close and Sync, in the order they came.
    private static byte[] StandardReply(IReadOnlyList<(byte Type, byte[] Body)> pipeline, int value)
    {
        var reply = new List<byte[]>();
        foreach ((byte type, byte[] body) in pipeline)
        {
            switch ((char)type)
            {
                case 'P':
                    reply.Add(Msg((byte)'1'));
                    break;
                case 'B':
                    reply.Add(Msg((byte)'2'));
                    break;
                case 'D' when body[0] == (byte)'S':
                    reply.Add(Msg((byte)'t', w => w.I16(0)));
                    reply.Add(RowDescription(1, 23, 4, "v"));
                    break;
                case 'D':
                    reply.Add(RowDescription(1, 23, 4, "v"));
                    break;
                case 'E':
                    reply.Add(Int4Row(1, value));
                    reply.Add(Msg((byte)'C', w => w.Z("SELECT 1")));
                    break;
                case 'C':
                    reply.Add(Msg((byte)'3'));
                    break;
                case 'S':
                    reply.Add(ReadyMessage());
                    break;
            }
        }

        return Cat([.. reply]);
    }

    private static PostgresSourceOptions Scripted(int port, Action<PostgresSourceOptions>? configure = null)
    {
        var options = new PostgresSourceOptions
        {
            Host = "127.0.0.1",
            Port = port,
            Database = "scripted",
            Username = "scripted-user",
            Password = "scripted-PASSWORD-9f3a",
            SslMode = PostgresSslMode.Disable,
            Pooling = false,
            Timeout = TimeSpan.FromSeconds(10),
            CommandTimeout = TimeSpan.FromSeconds(20),
        };
        configure?.Invoke(options);
        return options;
    }

    private static async Task ServeAsync(
        QaSession session,
        int value,
        CancellationToken cancellation,
        Func<List<(byte Type, byte[] Body)>, int, byte[]?>? intercept = null
    )
    {
        await session.AcceptStartupAsync(cancellation);
        await session.SendAsync(StartupReply());
        int index = 0;
        while (true)
        {
            List<(byte Type, byte[] Body)> pipeline = await session.ReadPipelineAsync(cancellation);
            byte[]? custom = intercept?.Invoke(pipeline, index++);
            await session.SendAsync(custom ?? StandardReply(pipeline, value));
        }
    }

    // ------------------------------------------------------------------ A1 to A7: connecting

    [Fact]
    public async Task a1_options_string_and_uri_connect_and_select_one_on_every_server()
    {
        foreach (DatabaseServer server in Servers())
        {
            string text =
                $"Host={Quote(server.Host)};Port={server.Port};Database={Quote(server.Database)};Username={Quote(server.User)};"
                + $"Password={Quote(server.Password)};SSL Mode=VerifyFull;Root Certificate={Quote(server.Ca!)}";
            string uri =
                $"postgresql://{Escape(server.User)}:{Escape(server.Password)}@{server.Host}:{server.Port}/{Escape(server.Database)}"
                + $"?sslmode=verify-full&sslrootcert={Escape(server.Ca!)}";
            PostgresSource[] sources = [new PostgresSource(Opts(server)), new PostgresSource(text), new PostgresSource(uri)];
            foreach (PostgresSource source in sources)
            {
                await using (source)
                {
                    Assert.Equal(1, await SelectOneAsync(source));
                    await using DatabaseConnection connection = await source.OpenConnectionAsync();
                    string version = await TextAsync(connection, "SHOW server_version");
                    Assert.StartsWith(server.Version + ".", version, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public async Task a2_default_mode_rejects_an_untrusted_certificate_and_a_server_refusing_tls_and_sends_no_password()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var tap = new QaTap(server.Host, server.Port);
            var options = new PostgresSourceOptions
            {
                Host = "127.0.0.1",
                Port = tap.Port,
                Database = server.Database,
                Username = server.User,
                Password = server.Password,
            };
            Assert.Equal(PostgresSslMode.Require, options.SslMode);
            await using var source = new PostgresSource(options);

            var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await source.OpenConnectionAsync());

            Assert.Contains("RemoteCertificateChainErrors", failure.Message, StringComparison.Ordinal);
            Assert.False(failure.IsTransient);
            Assert.DoesNotContain(server.Password, failure.ToString(), StringComparison.Ordinal);
            byte[] sent = tap.ToServer();
            Assert.False(sent.AsSpan().IndexOf(Encoding.UTF8.GetBytes(server.Password)) >= 0, "the password reached the server");
            Assert.False(sent.AsSpan().IndexOf(Encoding.UTF8.GetBytes(server.User)) >= 0, "a startup message reached the server");
        }

        var received = new List<byte[]>();
        await using var refusing = new QaServer(
            async (session, _, cancellation) =>
            {
                byte[] request = await session.ReadStartupPacketAsync(cancellation);
                lock (received)
                {
                    received.Add(request);
                }

                await session.SendRawAsync([(byte)'N']);
                byte[] rest = await session.ReadToEndAsync(TimeSpan.FromSeconds(3));
                lock (received)
                {
                    received.Add(rest);
                }
            }
        );
        var scripted = Scripted(refusing.Port, o => o.SslMode = PostgresSslMode.Require);
        await using var refused = new PostgresSource(scripted);

        var refusal = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await refused.OpenConnectionAsync());

        Assert.Contains("SSL Mode=Disable", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scripted.Password!, refusal.ToString(), StringComparison.Ordinal);
        await refusing.WhenIdleAsync();
        lock (received)
        {
            Assert.Equal(80877103, BinaryPrimitives.ReadInt32BigEndian(received[0]));
            Assert.Empty(received[1]);
        }
    }

    [Fact]
    public async Task a3_verification_modes_and_trust_server_certificate()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions full = Opts(server);
            await using (var source = new PostgresSource(full))
            {
                Assert.Equal(1, await SelectOneAsync(source));
            }

            PostgresSourceOptions mismatch = Opts(server);
            mismatch.Host = "localhost";
            await using (var source = new PostgresSource(mismatch))
            {
                var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                    await source.OpenConnectionAsync()
                );
                Assert.Contains("RemoteCertificateNameMismatch", failure.Message, StringComparison.Ordinal);
            }

            PostgresSourceOptions ca = Opts(server, mode: PostgresSslMode.VerifyCA);
            ca.Host = "localhost";
            await using (var source = new PostgresSource(ca))
            {
                Assert.Equal(1, await SelectOneAsync(source));
            }

            PostgresSourceOptions trust = Opts(server, mode: PostgresSslMode.Require);
            trust.TrustServerCertificate = true;
            trust.RootCertificate = null;
            await using (var source = new PostgresSource(trust))
            {
                Assert.Equal(1, await SelectOneAsync(source));
            }

            foreach (PostgresSslMode strict in new[] { PostgresSslMode.VerifyFull, PostgresSslMode.VerifyCA })
            {
                PostgresSourceOptions both = Opts(server, mode: strict);
                both.TrustServerCertificate = true;
                await Assert.ThrowsAsync<ArgumentException>(async () =>
                {
                    await using var source = new PostgresSource(both);
                    await source.OpenConnectionAsync();
                });
                Assert.Throws<ArgumentException>(() =>
                    PostgresSourceOptions.Parse($"Host={server.Host};Username=u;SSL Mode={strict};Trust Server Certificate=true")
                );
            }
        }
    }

    [Fact]
    public async Task a4_password_methods_authenticate_and_cleartext_is_refused_over_plaintext()
    {
        foreach (DatabaseServer server in Servers())
        {
            foreach (string role in new[] { "scram", "password", "md5", "scram_nfkc" })
            {
                await using var source = new PostgresSource(Opts(server, role));
                await using DatabaseConnection connection = await source.OpenConnectionAsync();
                Assert.Equal(server.Roles[role].User, await TextAsync(connection, "SELECT current_user::text"));
            }

            await using var admin = new PostgresSource(Opts(server));
            await using DatabaseConnection check = await admin.OpenConnectionAsync();
            DatabaseCommand stored = check.CreateCommand("SELECT rolpassword LIKE 'md5%' FROM pg_authid WHERE rolname = $1");
            stored.Parameters.Add(server.Roles["md5"].User);
            await using RowReader reader = await stored.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.True(reader.GetBoolean(0), "the md5 role's stored password does not start with md5");
        }

        byte[] afterRequest = [1];
        await using var server_ = new QaServer(
            async (session, _, cancellation) =>
            {
                await session.AcceptStartupAsync(cancellation);
                await session.SendAsync(Msg((byte)'R', w => w.I32(3)));
                afterRequest = await session.ReadToEndAsync(TimeSpan.FromSeconds(3));
            }
        );
        var options = Scripted(server_.Port);
        await using var source_ = new PostgresSource(options);

        var refusal = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await source_.OpenConnectionAsync());

        Assert.Contains("cleartext", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(options.Password!, refusal.ToString(), StringComparison.Ordinal);
        await server_.WhenIdleAsync();
        Assert.Empty(afterRequest);
    }

    [Fact]
    public async Task a5_scram_server_final_with_a_wrong_signature_and_a_foreign_nonce_fail_the_connection()
    {
        const string password = "scram-PASSWORD-QA-1";

        // The control: a server that proves itself connects, so the failures below come from the checks.
        await using (
            var good = new QaServer(
                (session, _, cancellation) => ScramServerAsync(session, password, ScramFault.None, 4096, cancellation)
            )
        )
        {
            await using var source = new PostgresSource(Scripted(good.Port, o => o.Password = password));
            await using DatabaseConnection connection = await source.OpenConnectionAsync();
        }

        foreach (ScramFault fault in new[] { ScramFault.WrongSignature, ScramFault.ForeignNonce })
        {
            await using var bad = new QaServer(
                (session, _, cancellation) => ScramServerAsync(session, password, fault, 4096, cancellation)
            );
            await using var source = new PostgresSource(Scripted(bad.Port, o => o.Password = password));

            var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await source.OpenConnectionAsync());

            Assert.DoesNotContain(password, failure.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task a30_a_scram_server_demanding_two_billion_iterations_fails_within_a_second_naming_the_limit()
    {
        const string password = "scram-PASSWORD-QA-2";
        await using (
            var good = new QaServer(
                (session, _, cancellation) => ScramServerAsync(session, password, ScramFault.None, 4096, cancellation)
            )
        )
        {
            await using var warm = new PostgresSource(Scripted(good.Port, o => o.Password = password));
            await using DatabaseConnection connection = await warm.OpenConnectionAsync();
        }

        await using var server = new QaServer(
            (session, _, cancellation) => ScramServerAsync(session, password, ScramFault.None, int.MaxValue, cancellation)
        );
        await using var source = new PostgresSource(Scripted(server.Port, o => o.Password = password));
        var watch = Stopwatch.StartNew();

        var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await source.OpenConnectionAsync());

        watch.Stop();
        Assert.Contains("MaxScramIterations", failure.Message, StringComparison.Ordinal);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task a6_no_log_line_exception_or_to_string_holds_the_password_or_a_parameter_value()
    {
        foreach (DatabaseServer server in Servers())
        {
            var logger = new QaLogger();
            var texts = new List<string>();
            PostgresSourceOptions options = Opts(server);
            options.Logger = logger;
            await using var source = new PostgresSource(options);

            await using (DatabaseConnection connection = await source.OpenConnectionAsync())
            {
                DatabaseCommand ok = connection.CreateCommand("SELECT $1::text");
                ok.Parameters.Add("SECRETPARAM-ONE");
                await using (RowReader reader = await ok.ExecuteReaderAsync())
                {
                    Assert.True(await reader.ReadAsync());
                }

                DatabaseCommand json = connection.CreateCommand("SELECT $1::jsonb");
                json.Parameters.Add("{bad-SECRETJSON-TWO");
                var invalid = await Assert.ThrowsAsync<DatabaseServerException>(async () => await json.ExecuteAsync());
                texts.Add(invalid.ToString());
                texts.Add(invalid.Message);
                texts.Add(invalid.MessageText ?? "");
                Assert.Null(invalid.Detail);

                await ExecAsync(connection, "CREATE TEMP TABLE u (c text PRIMARY KEY)");
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    DatabaseCommand insert = connection.CreateCommand("INSERT INTO u VALUES ($1)");
                    insert.Parameters.Add("SECRETUNIQUE-THREE");
                    if (attempt == 0)
                    {
                        await insert.ExecuteAsync();
                    }
                    else
                    {
                        var duplicate = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                            await insert.ExecuteAsync()
                        );
                        Assert.Equal("23505", duplicate.SqlState);
                        texts.Add(duplicate.ToString());
                        texts.Add(duplicate.Message);
                        Assert.Null(duplicate.Detail);
                    }
                }

                DatabaseCommand wide = connection.CreateCommand("SELECT $1::int4 AS bigcolumn");
                wide.Parameters.Add(987654321);
                await using (RowReader reader = await wide.ExecuteReaderAsync())
                {
                    Assert.True(await reader.ReadAsync());
                    var range = Assert.Throws<InvalidCastException>(() => reader.GetInt16(0));
                    texts.Add(range.ToString());
                    Assert.Contains("bigcolumn", range.Message, StringComparison.Ordinal);
                    var wrong = Assert.Throws<InvalidCastException>(() => reader.GetString(0));
                    texts.Add(wrong.ToString());
                }

                DatabaseCommand local = connection.CreateCommand("SELECT $1::text");
                var localFailure = await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
                {
                    local.Parameters.Add(new DateTime(2031, 4, 5, 6, 7, 8, DateTimeKind.Local));
                    await local.ExecuteAsync();
                });
                texts.Add(localFailure.ToString());
                DatabaseCommand lone = connection.CreateCommand("SELECT $1::text");
                var loneFailure = await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
                {
                    lone.Parameters.Add("SECRETLONE-FOUR-\uD800");
                    await lone.ExecuteAsync();
                });
                texts.Add(loneFailure.ToString());
            }

            PostgresSourceOptions wrongPassword = Opts(server);
            wrongPassword.Password = "WRONG-PASSWORD-FIVE";
            wrongPassword.Logger = logger;
            await using (var wrong = new PostgresSource(wrongPassword))
            {
                var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                    await wrong.OpenConnectionAsync()
                );
                texts.Add(failure.ToString());
                Assert.False(failure.ToString().Contains("WRONG-PASSWORD-FIVE", StringComparison.Ordinal));
            }

            PostgresSourceOptions untrusted = Opts(server, mode: PostgresSslMode.Require);
            untrusted.RootCertificate = null;
            untrusted.Logger = logger;
            await using (var rejected = new PostgresSource(untrusted))
            {
                var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                    await rejected.OpenConnectionAsync()
                );
                texts.Add(failure.ToString());
            }

            var parse = Assert.Throws<ArgumentException>(() =>
                PostgresSourceOptions.Parse($"Host=h;Username=u;Password={Quote(server.Password)};Unknown Keyword Six=1")
            );
            texts.Add(parse.ToString());
            texts.Add(options.ToString());

            string everything = string.Join("\n", texts) + "\n" + logger.Text;
            Assert.Contains("SELECT", logger.Text, StringComparison.Ordinal);
            foreach (
                string secret in new[]
                {
                    server.Password,
                    "WRONG-PASSWORD-FIVE",
                    "SECRETPARAM-ONE",
                    "SECRETJSON-TWO",
                    "SECRETUNIQUE-THREE",
                    "SECRETLONE-FOUR",
                    "987654321",
                }
            )
            {
                Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
            }

            PostgresSourceOptions detailed = Opts(server);
            detailed.IncludeErrorDetail = true;
            await using var withDetail = new PostgresSource(detailed);
            await using DatabaseConnection detailedConnection = await withDetail.OpenConnectionAsync();
            await ExecAsync(detailedConnection, "CREATE TEMP TABLE u (c text PRIMARY KEY)");
            await ExecAsync(detailedConnection, "INSERT INTO u VALUES ('x')");
            var withValue = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                await ExecAsync(detailedConnection, "INSERT INTO u VALUES ('x')")
            );
            Assert.NotNull(withValue.Detail);
        }
    }

    [Fact]
    public async Task a7_server_errors_carry_sqlstate_detail_only_on_request_and_transient_flags()
    {
        foreach (DatabaseServer server in Servers())
        {
            foreach (bool detail in new[] { false, true })
            {
                PostgresSourceOptions options = Opts(server);
                options.IncludeErrorDetail = detail;
                await using var source = new PostgresSource(options);
                await using DatabaseConnection connection = await source.OpenConnectionAsync();
                await ExecAsync(connection, "CREATE TEMP TABLE e (c int4 PRIMARY KEY)");
                await ExecAsync(connection, "INSERT INTO e VALUES (1)");

                var duplicate = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await ExecAsync(connection, "INSERT INTO e VALUES (1)")
                );

                Assert.Equal("23505", duplicate.SqlState);
                Assert.Equal(detail, duplicate.Detail is not null);
                Assert.False(duplicate.IsTransient);
            }

            PostgresSourceOptions wrong = Opts(server, "scram");
            wrong.Password = "not-the-password";
            await using (var source = new PostgresSource(wrong))
            {
                var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                    await source.OpenConnectionAsync()
                );
                Assert.False(failure.IsTransient);
                var inner = Assert.IsType<DatabaseServerException>(failure.InnerException);
                Assert.StartsWith("28", inner.SqlState, StringComparison.Ordinal);
            }

            PostgresSourceOptions untrusted = Opts(server, mode: PostgresSslMode.Require);
            untrusted.RootCertificate = null;
            await using (var source = new PostgresSource(untrusted))
            {
                var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                    await source.OpenConnectionAsync()
                );
                Assert.False(failure.IsTransient);
            }
        }

        foreach (string state in new[] { "40001", "40P01" })
        {
            await using var scripted = new QaServer(
                (session, _, cancellation) =>
                    ServeAsync(session, 1, cancellation, (_, _) => Cat(ErrorMessage(state, "scripted failure"), ReadyMessage()))
            );
            await using var source = new PostgresSource(Scripted(scripted.Port));
            await using DatabaseConnection connection = await source.OpenConnectionAsync();

            var failure = await Assert.ThrowsAsync<DatabaseServerException>(async () => await ExecAsync(connection, "SELECT 1"));

            Assert.Equal(state, failure.SqlState);
            Assert.True(failure.IsTransient);
        }
    }

    // ------------------------------------------------------------------ A8 to A10: values

    [Fact]
    public async Task a8_every_kind_and_null_round_trips_through_a_parameter_and_a_column_of_its_written_type()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var source = new PostgresSource(Opts(server));
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            await ExecAsync(
                c,
                "CREATE TEMP TABLE rt (id int4, b bool, i2 int2, i4 int4, i8 int8, f4 float4, f8 float8, n numeric, t text, y bytea, "
                    + "g uuid, d date, tm time, iv interval, tz timestamptz, ts timestamp, tzo timestamptz)"
            );
            byte[] allBytes = [.. Enumerable.Range(0, 256).Select(i => (byte)i)];
            var guid = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            var utc = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc).AddTicks(1234560);
            var unspecified = new DateTime(2024, 3, 10, 2, 30, 0, DateTimeKind.Unspecified).AddTicks(1230);
            var offset = new DateTimeOffset(2024, 5, 6, 7, 8, 9, TimeSpan.FromMinutes(330)).AddTicks(1230);
            object[][] rows =
            [
                [
                    true,
                    (short)-12,
                    1234567,
                    9876543210L,
                    1.5f,
                    2.25e100,
                    -1234567890.123456789m,
                    "héllo 日本語 \U0001F600",
                    allBytes,
                    guid,
                    new DateOnly(2024, 2, 29),
                    new TimeOnly(23, 59, 59).Add(TimeSpan.FromTicks(9999990)),
                    new TimeSpan(3, 4, 5, 6).Add(TimeSpan.FromTicks(1230)),
                    utc,
                    unspecified,
                    offset,
                ],
                [
                    false,
                    short.MinValue,
                    int.MinValue,
                    long.MaxValue,
                    float.MinValue,
                    double.MaxValue,
                    decimal.MaxValue,
                    "",
                    Array.Empty<byte>(),
                    Guid.Empty,
                    DateOnly.MinValue,
                    TimeOnly.MinValue,
                    TimeSpan.FromDays(-400),
                    new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
                    new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero),
                ],
            ];
            for (int r = 0; r < rows.Length; r++)
            {
                DatabaseCommand insert = c.CreateCommand(
                    "INSERT INTO rt VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17)"
                );
                insert.Parameters.Add(r);
                object[] v = rows[r];
                insert.Parameters.Add((bool)v[0]);
                insert.Parameters.Add((short)v[1]);
                insert.Parameters.Add((int)v[2]);
                insert.Parameters.Add((long)v[3]);
                insert.Parameters.Add((float)v[4]);
                insert.Parameters.Add((double)v[5]);
                insert.Parameters.Add((decimal)v[6]);
                insert.Parameters.Add((string)v[7]);
                insert.Parameters.Add((byte[])v[8]);
                insert.Parameters.Add((Guid)v[9]);
                insert.Parameters.Add((DateOnly)v[10]);
                insert.Parameters.Add((TimeOnly)v[11]);
                insert.Parameters.Add((TimeSpan)v[12]);
                insert.Parameters.Add((DateTime)v[13]);
                insert.Parameters.Add((DateTime)v[14]);
                insert.Parameters.Add((DateTimeOffset)v[15]);
                await insert.ExecuteAsync();
            }

            DatabaseCommand nulls = c.CreateCommand(
                "INSERT INTO rt VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17)"
            );
            nulls.Parameters.Add(99);
            ScalarKind[] kinds =
            [
                ScalarKind.Boolean,
                ScalarKind.Int16,
                ScalarKind.Int32,
                ScalarKind.Int64,
                ScalarKind.Single,
                ScalarKind.Double,
                ScalarKind.Decimal,
                ScalarKind.String,
                ScalarKind.Bytes,
                ScalarKind.Guid,
                ScalarKind.DateOnly,
                ScalarKind.TimeOnly,
                ScalarKind.TimeSpan,
                ScalarKind.DateTime,
                ScalarKind.DateTime,
                ScalarKind.DateTimeOffset,
            ];
            foreach (ScalarKind kind in kinds)
            {
                nulls.Parameters.AddNull(kind);
            }

            await nulls.ExecuteAsync();

            for (int r = 0; r < rows.Length; r++)
            {
                DatabaseCommand select = c.CreateCommand(
                    "SELECT b, i2, i4, i8, f4, f8, n, t, y, g, d, tm, iv, tz, ts, tzo FROM rt WHERE id = $1"
                );
                select.Parameters.Add(r);
                await using RowReader reader = await select.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                object[] v = rows[r];
                Assert.Equal((bool)v[0], reader.GetBoolean(0));
                Assert.Equal((short)v[1], reader.GetInt16(1));
                Assert.Equal((int)v[2], reader.GetInt32(2));
                Assert.Equal((long)v[3], reader.GetInt64(3));
                Assert.Equal((float)v[4], reader.GetSingle(4));
                Assert.Equal((double)v[5], reader.GetDouble(5));
                Assert.Equal((decimal)v[6], reader.GetDecimal(6));
                Assert.Equal((string)v[7], reader.GetString(7));
                Assert.Equal(Show(v[8]), Show(reader.GetBytes(8)));
                Assert.Equal((Guid)v[9], reader.GetGuid(9));
                Assert.Equal((DateOnly)v[10], reader.GetDateOnly(10));
                Assert.Equal((TimeOnly)v[11], reader.GetTimeOnly(11));
                Assert.Equal((TimeSpan)v[12], reader.GetTimeSpan(12));
                Assert.Equal(Show(v[13]), Show(reader.GetDateTime(13)));
                Assert.Equal(Show(v[14]), Show(reader.GetDateTime(14)));
                DateTimeOffset readOffset = reader.GetDateTimeOffset(15);
                Assert.Equal(Show(((DateTimeOffset)v[15]).ToUniversalTime()), Show(readOffset));
                Assert.Equal(TimeSpan.Zero, readOffset.Offset);
            }

            DatabaseCommand selectNulls = c.CreateCommand(
                "SELECT b, i2, i4, i8, f4, f8, n, t, y, g, d, tm, iv, tz, ts, tzo FROM rt WHERE id = 99"
            );
            await using (RowReader reader = await selectNulls.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                for (int column = 0; column < 16; column++)
                {
                    Assert.True(reader.IsNull(column), $"column {column} is not NULL");
                }
            }

            DatabaseCommand text = c.CreateCommand(
                "SELECT 'va'::varchar AS a, 'bp'::bpchar(4) AS b, '{\"k\":1}'::json AS c, '{\"k\":1}'::jsonb AS d, 7::int2 AS e, 8::int4 AS f"
            );
            await using (RowReader reader = await text.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal("va", reader.GetString(0));
                Assert.Equal("bp  ", reader.GetString(1));
                Assert.Equal("{\"k\":1}", reader.GetString(2));
                Assert.Equal("{\"k\": 1}", reader.GetString(3));
                Assert.Equal(7L, reader.GetInt64(4));
                Assert.Equal(8L, reader.GetInt64(5));
            }
        }
    }

    [Fact]
    public async Task a9_a_getter_on_the_wrong_type_or_on_null_and_a_bad_datetime_throw_before_any_io()
    {
        foreach (DatabaseServer server in Servers())
        {
            int writes = 0;
            PostgresSourceOptions options = Opts(server);
            options.WriteObserver = _ => Interlocked.Increment(ref writes);
            await using var source = new PostgresSource(options);
            await using DatabaseConnection c = await source.OpenConnectionAsync();

            DatabaseCommand command = c.CreateCommand("SELECT 5::int4 AS numbercolumn, NULL::int4 AS nullcolumn");
            await using (RowReader reader = await command.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                var wrong = Assert.Throws<InvalidCastException>(() => reader.GetString(0));
                Assert.Contains("numbercolumn", wrong.Message, StringComparison.Ordinal);
                Assert.True(
                    wrong.Message.Contains("int4", StringComparison.OrdinalIgnoreCase)
                        || wrong.Message.Contains("integer", StringComparison.OrdinalIgnoreCase),
                    wrong.Message
                );
                var onNull = Assert.Throws<InvalidCastException>(() => reader.GetInt32(1));
                Assert.Contains("nullcolumn", onNull.Message, StringComparison.Ordinal);
            }

            int before = Volatile.Read(ref writes);
            DatabaseCommand local = c.CreateCommand("SELECT $1::timestamptz");
            await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
            {
                local.Parameters.Add(new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Local));
                await local.ExecuteAsync();
            });
            DateTime[] mixed = [new(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc), new(2030, 1, 2, 3, 4, 5, DateTimeKind.Unspecified)];
            DatabaseCommand array = c.CreateCommand("SELECT unnest($1)");
            await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
            {
                array.Parameters.AddArray<DateTime>(mixed);
                await array.ExecuteAsync();
            });
            Assert.Equal(before, Volatile.Read(ref writes));
            Assert.Equal(1, await CountAsync(c, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a10_arrays_of_every_kind_unnest_any_works_and_jsonb_text_reads_back()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var source = new PostgresSource(Opts(server));
            await using DatabaseConnection c = await source.OpenConnectionAsync();

            await AssertUnnestAsync<bool?>(c, [true, null, false], (r, i) => r.GetBoolean(i));
            await AssertUnnestAsync<short?>(c, [1, null, -3], (r, i) => r.GetInt16(i));
            await AssertUnnestAsync<int?>(c, [1, null, int.MinValue], (r, i) => r.GetInt32(i));
            await AssertUnnestAsync<long?>(c, [1L, null, long.MaxValue], (r, i) => r.GetInt64(i));
            await AssertUnnestAsync<float?>(c, [1.5f, null, -2.25f], (r, i) => r.GetSingle(i));
            await AssertUnnestAsync<double?>(c, [1.5, null, -2.25e100], (r, i) => r.GetDouble(i));
            await AssertUnnestAsync<decimal?>(c, [1.25m, null, -3.5m], (r, i) => r.GetDecimal(i));
            await AssertUnnestAsync<string>(c, ["a", null!, "héllo"], (r, i) => r.GetString(i));
            await AssertUnnestAsync<byte[]>(
                c,
                [
                    [1, 2],
                    null!,
                    [0, 255],
                ],
                (r, i) => r.GetBytes(i)
            );
            await AssertUnnestAsync<Guid?>(
                c,
                [Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301"), null, Guid.Empty],
                (r, i) => r.GetGuid(i)
            );
            await AssertUnnestAsync<DateOnly?>(
                c,
                [new DateOnly(2024, 2, 29), null, DateOnly.MinValue],
                (r, i) => r.GetDateOnly(i)
            );
            await AssertUnnestAsync<TimeOnly?>(c, [new TimeOnly(1, 2, 3), null, TimeOnly.MinValue], (r, i) => r.GetTimeOnly(i));
            await AssertUnnestAsync<TimeSpan?>(
                c,
                [TimeSpan.FromHours(5), null, TimeSpan.FromDays(-2)],
                (r, i) => r.GetTimeSpan(i)
            );
            await AssertUnnestAsync<DateTime?>(
                c,
                [new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), null, new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc)],
                (r, i) => r.GetDateTime(i)
            );
            await AssertUnnestAsync<DateTimeOffset?>(
                c,
                [
                    new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero),
                    null,
                    new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero),
                ],
                (r, i) => r.GetDateTimeOffset(i).ToUniversalTime()
            );

            await AssertArrayTypeAsync(
                c,
                [new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc)],
                "timestamp with time zone[]"
            );
            await AssertArrayTypeAsync(
                c,
                [
                    new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
                    new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Unspecified),
                ],
                "timestamp without time zone[]"
            );
            await AssertArrayTypeAsync(c, [], "timestamp with time zone[]");

            await ExecAsync(c, "CREATE TEMP TABLE anyt (i int4, s text)");
            await ExecAsync(c, "INSERT INTO anyt VALUES (1, 'a'), (2, 'b'), (3, 'c'), (NULL, NULL)");
            DatabaseCommand ints = c.CreateCommand("SELECT count(*) FROM anyt WHERE i = ANY($1)");
            ints.Parameters.AddArray<int?>([1, null, 3]);
            await using (RowReader reader = await ints.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal(2L, reader.GetInt64(0));
            }

            DatabaseCommand strings = c.CreateCommand("SELECT count(*) FROM anyt WHERE s = ANY($1)");
            strings.Parameters.AddArray<string>(["a", null!, "c", "zzz"]);
            await using (RowReader reader = await strings.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal(2L, reader.GetInt64(0));
            }

            await ExecAsync(c, "CREATE TEMP TABLE jt (j jsonb)");
            const string json = "{\"a\": 1, \"b\": [1, 2, 3]}";
            DatabaseCommand insert = c.CreateCommand("INSERT INTO jt VALUES ($1::jsonb)");
            insert.Parameters.Add(json);
            await insert.ExecuteAsync();
            Assert.Equal(json, await TextAsync(c, "SELECT j FROM jt"));
        }
    }

    private static async Task AssertUnnestAsync<T>(DatabaseConnection connection, T[] values, Func<RowReader, int, object> read)
    {
        DatabaseCommand command = connection.CreateCommand("SELECT unnest($1)");
        command.Parameters.AddArray<T>(values);
        var actual = new List<string>();
        await using (RowReader reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                actual.Add(reader.IsNull(0) ? Show(null) : Show(read(reader, 0)));
            }
        }

        Assert.Equal(values.Select(value => Show(value)), actual);
    }

    private static async Task AssertArrayTypeAsync(DatabaseConnection connection, DateTime[] values, string expected)
    {
        DatabaseCommand command = connection.CreateCommand("SELECT pg_typeof($1)::text");
        command.Parameters.AddArray<DateTime>(values);
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(expected, reader.GetString(0));
    }

    // ------------------------------------------------------------------ A11 to A14: batches, prepared statements, transactions, timeouts

    [Fact]
    public async Task a11_a_batch_is_one_round_trip_reports_records_affected_and_names_the_failed_statement()
    {
        foreach (DatabaseServer server in Servers())
        {
            int writes = 0;
            PostgresSourceOptions options = Opts(server);
            options.WriteObserver = _ => Interlocked.Increment(ref writes);
            await using var source = new PostgresSource(options);
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            await ExecAsync(c, "CREATE TEMP TABLE bt (i int4)");
            await ExecAsync(c, "CREATE TEMP TABLE bf (i int4)");

            DatabaseBatch batch = c.CreateBatch();
            batch.Add("INSERT INTO bt VALUES (1), (2), (3)");
            ParameterWriter update = batch.Add("UPDATE bt SET i = i + 10 WHERE i < $1");
            update.Add(3);
            ParameterWriter delete = batch.Add("DELETE FROM bt WHERE i = $1");
            delete.Add(3);
            int before = Volatile.Read(ref writes);
            var affected = new List<long>();
            await using (RowReader reader = await batch.ExecuteReaderAsync())
            {
                do
                {
                    while (await reader.ReadAsync()) { }

                    affected.Add(reader.RecordsAffected);
                } while (await reader.NextResultAsync());
            }

            Assert.Equal(1, Volatile.Read(ref writes) - before);
            Assert.Equal([3L, 2L, 1L], affected);

            DatabaseBatch summed = c.CreateBatch();
            summed.Add("INSERT INTO bt VALUES (1), (2), (3)");
            summed.Add("DELETE FROM bt WHERE i > 2");
            summed.Add("DELETE FROM bt WHERE i = 1");
            before = Volatile.Read(ref writes);
            long total = await summed.ExecuteAsync();
            Assert.Equal(1, Volatile.Read(ref writes) - before);
            Assert.True(total > 0);

            DatabaseBatch failing = c.CreateBatch();
            failing.Add("INSERT INTO bf VALUES (1)");
            failing.Add("SELECT 1 / 0");
            failing.Add("INSERT INTO bf VALUES (2)");
            var failure = await Assert.ThrowsAsync<DatabaseServerException>(async () => await failing.ExecuteAsync());

            Assert.Equal(1, failure.StatementIndex);
            Assert.Equal("22012", failure.SqlState);
            Assert.Equal(0L, await CountAsync(c, "SELECT count(*) FROM bf"));
        }
    }

    [Fact]
    public async Task a12_statements_are_prepared_on_the_second_use_the_cache_is_bounded_and_stale_plans_recover()
    {
        foreach (DatabaseServer server in Servers())
        {
            var types = new ConcurrentQueue<byte>();
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            options.WriteObserver = bytes =>
            {
                ReadOnlySpan<byte> span = bytes.Span;
                int at = 0;
                while (at + 5 <= span.Length)
                {
                    types.Enqueue(span[at]);
                    at += 1 + BinaryPrimitives.ReadInt32BigEndian(span.Slice(at + 1, 4));
                }
            };
            await using var source = new PostgresSource(options);
            await using DatabaseConnection c = await source.OpenConnectionAsync();

            var perRun = new List<byte[]>();
            for (int run = 0; run < 4; run++)
            {
                types.Clear();
                DatabaseCommand command = c.CreateCommand("SELECT $1::int4 + 41");
                command.Parameters.Add(1);
                await using (RowReader reader = await command.ExecuteReaderAsync())
                {
                    Assert.True(await reader.ReadAsync());
                    Assert.Equal(42, reader.GetInt32(0));
                }

                perRun.Add([.. types]);
            }

            Assert.Contains((byte)'P', perRun[0]);
            Assert.Contains((byte)'P', perRun[1]);
            foreach (byte[] later in perRun.Skip(2))
            {
                Assert.DoesNotContain((byte)'P', later);
                Assert.DoesNotContain((byte)'D', later);
                Assert.Contains((byte)'B', later);
            }
        }

        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions bounded = Opts(server);
            bounded.MaxAutoPrepare = 3;
            bounded.MaximumPoolSize = 1;
            await using var source = new PostgresSource(bounded);
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            for (int statement = 0; statement < 8; statement++)
            {
                for (int use = 0; use < 2; use++)
                {
                    DatabaseCommand command = c.CreateCommand($"SELECT $1::int4 + {statement}");
                    command.Parameters.Add(use);
                    await command.ExecuteAsync();
                }
            }

            Assert.Equal(3L, await CountAsync(c, "SELECT count(*) FROM pg_prepared_statements"));
        }

        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            await using var source = new PostgresSource(options);
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            await ExecAsync(c, "CREATE TEMP TABLE alt (a int4)");
            await ExecAsync(c, "INSERT INTO alt VALUES (1)");

            // DEALLOCATE ALL outside a transaction: the next execution succeeds.
            await PrepareAsync(c, "SELECT $1::int4 + 100");
            await ExecAsync(c, "DEALLOCATE ALL");
            Assert.Equal(101, await RunPlusAsync(c, "SELECT $1::int4 + 100"));

            // Inside a transaction it throws, and the one after that succeeds.
            await PrepareAsync(c, "SELECT $1::int4 + 100");
            await ExecAsync(c, "DEALLOCATE ALL");
            await using (DatabaseTransaction transaction = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted))
            {
                var stale = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await RunPlusAsync(c, "SELECT $1::int4 + 100")
                );
                Assert.Equal("26000", stale.SqlState);
            }

            Assert.Equal(101, await RunPlusAsync(c, "SELECT $1::int4 + 100"));

            // ALTER TABLE changing the result type of a prepared query, outside a transaction.
            await PrepareAsync(c, "SELECT * FROM alt");
            await ExecAsync(c, "ALTER TABLE alt ADD COLUMN b int4");
            Assert.Equal(2, await FieldCountAsync(c, "SELECT * FROM alt"));

            // And inside one.
            await PrepareAsync(c, "SELECT * FROM alt");
            await using (DatabaseTransaction transaction = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted))
            {
                await ExecAsync(c, "ALTER TABLE alt ADD COLUMN c int4");
                var changed = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await FieldCountAsync(c, "SELECT * FROM alt")
                );
                Assert.Equal("0A000", changed.SqlState);
            }

            Assert.Equal(2, await FieldCountAsync(c, "SELECT * FROM alt"));
        }

        // A 0A000 whose message is not English is still recognised by its SQLSTATE and routine.
        var seen = new List<string>();
        await using var scripted = new QaServer(
            (session, _, cancellation) =>
                ServeAsync(
                    session,
                    7,
                    cancellation,
                    (pipeline, index) =>
                    {
                        lock (seen)
                        {
                            seen.Add(new string([.. pipeline.Select(m => (char)m.Type)]));
                        }

                        bool boundOnly = pipeline.Any(m => m.Type == (byte)'B') && pipeline.All(m => m.Type != (byte)'P');
                        return boundOnly
                            ? Cat(
                                ErrorMessage(
                                    "0A000",
                                    "кэшированный план не должен изменять тип результата",
                                    routine: "RevalidateCachedQuery"
                                ),
                                ReadyMessage()
                            )
                            : null;
                    }
                )
        );
        await using var source_ = new PostgresSource(Scripted(scripted.Port, o => o.NoResetOnClose = true));
        await using DatabaseConnection scriptedConnection = await source_.OpenConnectionAsync();
        for (int run = 0; run < 3; run++)
        {
            DatabaseCommand command = scriptedConnection.CreateCommand("SELECT 7");
            await using RowReader reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(7, reader.GetInt32(0));
        }

        lock (seen)
        {
            Assert.Equal(4, seen.Count);
            Assert.Contains('P', seen[3]);
        }
    }

    private static async Task PrepareAsync(DatabaseConnection connection, string sql)
    {
        for (int i = 0; i < 3; i++)
        {
            DatabaseCommand command = connection.CreateCommand(sql);
            if (sql.Contains("$1", StringComparison.Ordinal))
            {
                command.Parameters.Add(1);
            }

            await using RowReader reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) { }
        }
    }

    private static async Task<int> RunPlusAsync(DatabaseConnection connection, string sql)
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        command.Parameters.Add(1);
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetInt32(0);
    }

    private static async Task<int> FieldCountAsync(DatabaseConnection connection, string sql)
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        await using RowReader reader = await command.ExecuteReaderAsync();
        int count = reader.FieldCount;
        while (await reader.ReadAsync()) { }

        return count;
    }

    [Fact]
    public async Task a13_isolation_levels_snapshot_disposal_and_commit_of_a_failed_transaction()
    {
        foreach (DatabaseServer server in Servers())
        {
            int writes = 0;
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            options.WriteObserver = _ => Interlocked.Increment(ref writes);
            await using var source = new PostgresSource(options);
            await using DatabaseConnection c = await source.OpenConnectionAsync();

            (IsolationLevel Level, string Name)[] levels =
            [
                (IsolationLevel.ReadUncommitted, "read uncommitted"),
                (IsolationLevel.ReadCommitted, "read committed"),
                (IsolationLevel.RepeatableRead, "repeatable read"),
                (IsolationLevel.Serializable, "serializable"),
            ];
            foreach ((IsolationLevel level, string name) in levels)
            {
                await using DatabaseTransaction transaction = await c.BeginTransactionAsync(level);
                Assert.Equal(name, await TextAsync(c, "SELECT current_setting('transaction_isolation')"));
                await transaction.CommitAsync();
            }

            foreach (IsolationLevel unsupported in new[] { IsolationLevel.Snapshot, IsolationLevel.Chaos })
            {
                int before = Volatile.Read(ref writes);
                await Assert.ThrowsAsync<NotSupportedException>(async () => await c.BeginTransactionAsync(unsupported));
                Assert.Equal(before, Volatile.Read(ref writes));
            }

            await ExecAsync(c, "CREATE TEMP TABLE tx (i int4)");
            await using (DatabaseTransaction transaction = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted))
            {
                await ExecAsync(c, "INSERT INTO tx VALUES (1)");
            }

            Assert.Equal(0L, await CountAsync(c, "SELECT count(*) FROM tx"));

            await using (DatabaseTransaction transaction = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted))
            {
                await ExecAsync(c, "INSERT INTO tx VALUES (2)");
                await transaction.CommitAsync();
            }

            Assert.Equal(1L, await CountAsync(c, "SELECT count(*) FROM tx"));

            await using DatabaseTransaction failed = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await Assert.ThrowsAsync<DatabaseServerException>(async () => await ExecAsync(c, "SELECT 1 / 0"));
            var commit = await Assert.ThrowsAnyAsync<DatabaseException>(async () => await failed.CommitAsync());
            Assert.Contains("rolled back", commit.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task a14_a_command_timeout_and_a_cancelled_token_stop_the_command_and_leave_the_pool_usable()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            await using var source = new PostgresSource(options);

            var watch = Stopwatch.StartNew();
            await using (DatabaseConnection c = await source.OpenConnectionAsync())
            {
                DatabaseCommand sleep = c.CreateCommand("SELECT pg_sleep(10)");
                sleep.Timeout = TimeSpan.FromSeconds(1);
                await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
                {
                    await using RowReader reader = await sleep.ExecuteReaderAsync();
                    while (await reader.ReadAsync()) { }
                });
            }

            watch.Stop();
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"the timeout took {watch.Elapsed}");
            await AssertNextCommandOwnAsync(source, 14);

            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            watch.Restart();
            await using (DatabaseConnection c = await source.OpenConnectionAsync())
            {
                DatabaseCommand sleep = c.CreateCommand("SELECT pg_sleep(10)");
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                {
                    await using RowReader reader = await sleep.ExecuteReaderAsync(cancel.Token);
                    while (await reader.ReadAsync(cancel.Token)) { }
                });
            }

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"the cancellation took {watch.Elapsed}");
            await AssertNextCommandOwnAsync(source, 15);
        }
    }

    // ------------------------------------------------------------------ A15 to A18, A28, A31, A32: pooling

    [Fact]
    public async Task a15_the_idle_rule_cases_leave_the_next_command_with_only_its_own_results()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            await using var source = new PostgresSource(options);
            await using var admin = new PostgresSource(WithoutPool(Opts(server)));
            string table = "qa_idle_" + Guid.NewGuid().ToString("N");
            await using (DatabaseConnection setup = await admin.OpenConnectionAsync())
            {
                await ExecAsync(setup, $"CREATE TABLE {table} (i int4)");
            }

            try
            {
                // 1. A cancelled token in the middle of a result.
                using (var cancel = new CancellationTokenSource())
                {
                    await using DatabaseConnection c = await source.OpenConnectionAsync();
                    DatabaseCommand big = c.CreateCommand("SELECT g, repeat('x', 500) FROM generate_series(1, 200000) g");
                    await using RowReader reader = await big.ExecuteReaderAsync(cancel.Token);
                    Assert.True(await reader.ReadAsync(cancel.Token));
                    await cancel.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                    {
                        while (await reader.ReadAsync(cancel.Token)) { }
                    });
                }

                await AssertNextCommandOwnAsync(source, 101);

                // 2. A timeout in the middle of a result.
                await using (DatabaseConnection c = await source.OpenConnectionAsync())
                {
                    DatabaseCommand slow = c.CreateCommand(
                        "SELECT repeat('x', 20000) AS v UNION ALL SELECT repeat('y', 20000) FROM pg_sleep(10)"
                    );
                    slow.Timeout = TimeSpan.FromSeconds(1);
                    await using RowReader reader = await slow.ExecuteReaderAsync();
                    await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
                    {
                        while (await reader.ReadAsync()) { }
                    });
                }

                await AssertNextCommandOwnAsync(source, 102);

                // 3. A disposal with an unread reader.
                await using (DatabaseConnection c = await source.OpenConnectionAsync())
                {
                    DatabaseCommand many = c.CreateCommand("SELECT g FROM generate_series(1, 1000) g");
                    await using RowReader reader = await many.ExecuteReaderAsync();
                    Assert.True(await reader.ReadAsync());
                }

                await AssertNextCommandOwnAsync(source, 103);

                // 4. A disposal inside a transaction.
                await using (DatabaseConnection c = await source.OpenConnectionAsync())
                {
                    await c.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    await ExecAsync(c, $"INSERT INTO {table} VALUES (1)");
                }

                await AssertNextCommandOwnAsync(source, 104);
                await using (DatabaseConnection check = await admin.OpenConnectionAsync())
                {
                    Assert.Equal(0L, await CountAsync(check, $"SELECT count(*) FROM {table}"));
                }

                // 5. A reader disposed early, then a command on the same connection inside the transaction.
                await using (DatabaseConnection c = await source.OpenConnectionAsync())
                {
                    await using DatabaseTransaction transaction = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    DatabaseCommand many = c.CreateCommand("SELECT g FROM generate_series(1, 100) g");
                    await using (RowReader reader = await many.ExecuteReaderAsync())
                    {
                        Assert.True(await reader.ReadAsync());
                    }

                    DatabaseCommand next = c.CreateCommand("SELECT $1::int4");
                    next.Parameters.Add(777);
                    await using RowReader own = await next.ExecuteReaderAsync();
                    Assert.True(await own.ReadAsync());
                    Assert.Equal(777, own.GetInt32(0));
                    Assert.False(await own.ReadAsync());
                }

                await AssertNextCommandOwnAsync(source, 105);
            }
            finally
            {
                await using DatabaseConnection cleanup = await admin.OpenConnectionAsync();
                await ExecAsync(cleanup, $"DROP TABLE IF EXISTS {table}");
            }

            // 5, over the drain cap: the cancel aborts the transaction, so the next command sees 25P02 or a broken connection.
            PostgresSourceOptions capped = Opts(server);
            capped.MaximumPoolSize = 1;
            capped.Limits = new DatabaseLimits { MaxDrainBytes = 100_000 };
            await using var cappedSource = new PostgresSource(capped);
            await using (DatabaseConnection c = await cappedSource.OpenConnectionAsync())
            {
                await using DatabaseTransaction transaction = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                DatabaseCommand huge = c.CreateCommand("SELECT repeat('z', 2000) FROM generate_series(1, 20000)");
                Exception? outcome = await Record.ExceptionAsync(async () =>
                {
                    await using (RowReader reader = await huge.ExecuteReaderAsync())
                    {
                        Assert.True(await reader.ReadAsync());
                    }

                    DatabaseCommand next = c.CreateCommand("SELECT 777");
                    await using RowReader own = await next.ExecuteReaderAsync();
                    while (await own.ReadAsync()) { }
                });

                Assert.NotNull(outcome);
                Assert.True(
                    outcome is DatabaseServerException { SqlState: "25P02" } or DatabaseConnectionException,
                    $"expected 25P02 or a broken connection, got {outcome}"
                );
            }

            await AssertNextCommandOwnAsync(cappedSource, 106);
        }
    }

    [Fact]
    public async Task a15_a_cancel_request_held_until_the_command_finished_never_reaches_the_next_command()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            options.BeforeCancelSend = cancellation => Task.Delay(TimeSpan.FromSeconds(3), cancellation);
            await using var source = new PostgresSource(options);

            Exception? outcome;
            await using (DatabaseConnection c = await source.OpenConnectionAsync())
            {
                DatabaseCommand slow = c.CreateCommand("SELECT 5 FROM pg_sleep(2)");
                slow.Timeout = TimeSpan.FromSeconds(1);
                outcome = await Record.ExceptionAsync(async () =>
                {
                    await using RowReader reader = await slow.ExecuteReaderAsync();
                    while (await reader.ReadAsync()) { }
                });
            }

            Assert.True(outcome is null or DatabaseException, $"{outcome}");
            for (int round = 0; round < 4; round++)
            {
                await AssertNextCommandOwnAsync(source, 200 + round, "FROM pg_sleep(1)");
            }
        }
    }

    [Fact]
    public async Task a16_and_a28_sixteen_tasks_on_a_pool_of_four_stay_correct_within_the_bound_and_the_counters_settle()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 4;
            string name = $"{options.Host}:{options.Port}/{options.Database}";
            var measurements = new ConcurrentQueue<(string Instrument, double Value, string? State, string? Pool)>();
            var published = new ConcurrentQueue<string>();
            using var listener = new MeterListener();
            listener.InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == "Darkraise.Data")
                {
                    published.Enqueue(instrument.Name);
                    l.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<int>((i, v, t, _) => measurements.Enqueue(Measured(i, v, t)));
            listener.SetMeasurementEventCallback<long>((i, v, t, _) => measurements.Enqueue(Measured(i, v, t)));
            listener.SetMeasurementEventCallback<double>((i, v, t, _) => measurements.Enqueue(Measured(i, v, t)));
            listener.Start();

            int maxOpen = 0;
            await using (var source = new PostgresSource(options))
            await using (var observer = new PostgresSource(WithoutPool(Opts(server))))
            {
                await using DatabaseConnection watch = await observer.OpenConnectionAsync();
                using var done = new CancellationTokenSource();
                Task monitor = Task.Run(async () =>
                {
                    while (!done.IsCancellationRequested)
                    {
                        DatabaseCommand count = watch.CreateCommand(
                            "SELECT count(*) FROM pg_stat_activity WHERE application_name = $1"
                        );
                        count.Parameters.Add(options.ApplicationName!);
                        await using RowReader reader = await count.ExecuteReaderAsync();
                        await reader.ReadAsync();
                        maxOpen = Math.Max(maxOpen, (int)reader.GetInt64(0));
                        await Task.Delay(5);
                    }
                });

                int correct = 0;
                Task[] workers =
                [
                    .. Enumerable
                        .Range(0, 16)
                        .Select(task =>
                            Task.Run(async () =>
                            {
                                for (int op = 0; op < 125; op++)
                                {
                                    await using DatabaseConnection c = await source.OpenConnectionAsync();
                                    DatabaseCommand command = c.CreateCommand("SELECT $1::int4 * 2");
                                    int input = (task * 1000) + op;
                                    command.Parameters.Add(input);
                                    await using RowReader reader = await command.ExecuteReaderAsync();
                                    Assert.True(await reader.ReadAsync());
                                    Assert.Equal(input * 2, reader.GetInt32(0));
                                    Assert.False(await reader.ReadAsync());
                                    Interlocked.Increment(ref correct);
                                }
                            })
                        ),
                ];
                await Task.WhenAll(workers);
                await done.CancelAsync();
                await monitor;

                Assert.Equal(2000, correct);
                Assert.True(maxOpen <= 4, $"{maxOpen} connections were open at once");
                Assert.True(maxOpen >= 1);

                listener.RecordObservableInstruments();
                (string Instrument, double Value, string? State, string? Pool)[] last =
                [
                    .. measurements.Where(m => m.Pool == name),
                ];
                double Latest(string instrument, string? state) =>
                    last.Last(m => m.Instrument == instrument && m.State == state).Value;
                Assert.Equal(0, Latest("db.client.connection.count", "used"));
                Assert.InRange(Latest("db.client.connection.count", "idle"), 0, 4);
                Assert.Equal(0, Latest("db.client.connection.pending_requests", null));
                foreach (
                    string instrument in new[]
                    {
                        "db.client.connection.count",
                        "db.client.connection.pending_requests",
                        "db.client.connection.timeouts",
                        "db.client.connection.wait_time",
                    }
                )
                {
                    Assert.Contains(instrument, published);
                }

                Assert.Contains(last, m => m.Instrument == "db.client.connection.wait_time");
            }
        }
    }

    private static (string Instrument, double Value, string? State, string? Pool) Measured<T>(
        Instrument instrument,
        T value,
        ReadOnlySpan<KeyValuePair<string, object?>> tags
    )
        where T : struct
    {
        string? state = null;
        string? pool = null;
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            if (tag.Key == "db.client.connection.state")
            {
                state = tag.Value?.ToString();
            }
            else if (tag.Key == "db.client.connection.pool.name")
            {
                pool = tag.Value?.ToString();
            }
        }

        return (instrument.Name, Convert.ToDouble(value, CultureInfo.InvariantCulture), state, pool);
    }

    private static PostgresSourceOptions WithoutPool(PostgresSourceOptions options)
    {
        options.Pooling = false;
        return options;
    }

    [Fact]
    public async Task a17_pool_timeout_names_its_counts_idle_connections_prune_and_a_closed_idle_connection_is_replaced()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 3;
            options.Timeout = TimeSpan.FromSeconds(1);
            await using var source = new PostgresSource(options);
            DatabaseConnection[] held =
            [
                .. await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ => await source.OpenConnectionAsync())),
            ];
            try
            {
                Task<DatabaseConnection>[] waiting =
                [
                    .. Enumerable.Range(0, 2).Select(async _ => (DatabaseConnection)await source.OpenConnectionAsync()),
                ];
                DatabaseTimeoutException[] failures =
                [
                    .. await Task.WhenAll(
                        waiting.Select(task => Assert.ThrowsAsync<DatabaseTimeoutException>(async () => await task))
                    ),
                ];
                foreach (DatabaseTimeoutException failure in failures)
                {
                    Assert.Contains(server.Host, failure.Message, StringComparison.Ordinal);
                    Assert.Contains(server.Database, failure.Message, StringComparison.Ordinal);
                    Assert.Contains("3", failure.Message, StringComparison.Ordinal);
                }

                Assert.Contains(failures, failure => Regex.IsMatch(failure.Message, @"\b2\b"));
            }
            finally
            {
                foreach (DatabaseConnection connection in held)
                {
                    await connection.DisposeAsync();
                }
            }

            PostgresSourceOptions pruning = Opts(server);
            pruning.MinimumPoolSize = 1;
            pruning.MaximumPoolSize = 5;
            pruning.ConnectionIdleLifetime = TimeSpan.FromSeconds(1);
            pruning.ConnectionPruningInterval = TimeSpan.FromSeconds(1);
            await using var pruned = new PostgresSource(pruning);
            await using var observer = new PostgresSource(WithoutPool(Opts(server)));
            await using DatabaseConnection watch = await observer.OpenConnectionAsync();
            DatabaseConnection[] busy =
            [
                .. await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ => await pruned.OpenConnectionAsync())),
            ];
            foreach (DatabaseConnection connection in busy)
            {
                await ExecAsync(connection, "SELECT 1");
            }

            Assert.Equal(4L, await OpenCountAsync(watch, pruning.ApplicationName!));
            foreach (DatabaseConnection connection in busy)
            {
                await connection.DisposeAsync();
            }

            long remaining = 4;
            DateTime give = DateTime.UtcNow.AddSeconds(30);
            while (remaining > 1 && DateTime.UtcNow < give)
            {
                await Task.Delay(500);
                remaining = await OpenCountAsync(watch, pruning.ApplicationName!);
            }

            Assert.Equal(1L, remaining);
            await Task.Delay(3000);
            Assert.Equal(1L, await OpenCountAsync(watch, pruning.ApplicationName!));
        }

        var closing = new TaskCompletionSource();
        await using var scripted = new QaServer(
            async (session, index, cancellation) =>
            {
                if (index == 0)
                {
                    await session.AcceptStartupAsync(cancellation);
                    await session.SendAsync(StartupReply());
                    List<(byte Type, byte[] Body)> pipeline = await session.ReadPipelineAsync(cancellation);
                    await session.SendAsync(StandardReply(pipeline, 1));
                    await closing.Task.WaitAsync(cancellation);
                    session.Close();
                }
                else
                {
                    await ServeAsync(session, 2, cancellation);
                }
            }
        );
        var logger = new QaLogger();
        await using var source_ = new PostgresSource(
            Scripted(
                scripted.Port,
                o =>
                {
                    o.Pooling = true;
                    o.NoResetOnClose = true;
                    o.Logger = logger;
                }
            )
        );
        await using (DatabaseConnection first = await source_.OpenConnectionAsync())
        {
            await using RowReader reader = await first.CreateCommand("SELECT 1").ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(1, reader.GetInt32(0));
        }

        closing.SetResult();
        await Task.Delay(500);

        await using (DatabaseConnection second = await source_.OpenConnectionAsync())
        {
            await using RowReader reader = await second.CreateCommand("SELECT 2").ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(2, reader.GetInt32(0));
        }

        Assert.Contains("evict", logger.Text, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<long> OpenCountAsync(DatabaseConnection watch, string application)
    {
        DatabaseCommand count = watch.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE application_name = $1");
        count.Parameters.Add(application);
        await using RowReader reader = await count.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetInt64(0);
    }

    [Fact]
    public async Task a18_a_returned_connection_has_its_settings_reset_but_keeps_its_prepared_statements()
    {
        foreach (DatabaseServer server in Servers())
        {
            var types = new ConcurrentQueue<byte>();
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            options.WriteObserver = bytes =>
            {
                ReadOnlySpan<byte> span = bytes.Span;
                int at = 0;
                while (at + 5 <= span.Length)
                {
                    types.Enqueue(span[at]);
                    at += 1 + BinaryPrimitives.ReadInt32BigEndian(span.Slice(at + 1, 4));
                }
            };
            await using var source = new PostgresSource(options);

            string pid;
            await using (DatabaseConnection c = await source.OpenConnectionAsync())
            {
                for (int run = 0; run < 3; run++)
                {
                    Assert.Equal(43, await RunPlusAsync(c, "SELECT $1::int4 + 42"));
                }

                await ExecAsync(c, "SET search_path TO pg_catalog");
                Assert.Equal("pg_catalog", await TextAsync(c, "SHOW search_path"));
                pid = await TextAsync(c, "SELECT pg_backend_pid()::text");
            }

            await using (DatabaseConnection c = await source.OpenConnectionAsync())
            {
                Assert.Equal("\"$user\", public", await TextAsync(c, "SHOW search_path"));
                Assert.Equal(pid, await TextAsync(c, "SELECT pg_backend_pid()::text"));
                Assert.True(await CountAsync(c, "SELECT count(*) FROM pg_prepared_statements") >= 1);
                types.Clear();
                Assert.Equal(43, await RunPlusAsync(c, "SELECT $1::int4 + 42"));
                Assert.DoesNotContain((byte)'P', types.ToArray());
            }
        }
    }

    [Fact]
    public async Task a31_utc_into_timestamptz_and_unspecified_into_timestamp_ignore_the_session_time_zone()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var source = new PostgresSource(Opts(server));
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            await ExecAsync(c, "SET TIME ZONE 'America/New_York'");
            await ExecAsync(c, "CREATE TEMP TABLE tzt (a timestamptz, b timestamp)");
            var utc = new DateTime(2024, 7, 4, 12, 34, 56, 789, DateTimeKind.Utc).AddTicks(1230);
            var unspecified = new DateTime(2024, 3, 10, 2, 30, 0, DateTimeKind.Unspecified).AddTicks(1230);
            DatabaseCommand insert = c.CreateCommand("INSERT INTO tzt VALUES ($1, $2)");
            insert.Parameters.Add(utc);
            insert.Parameters.Add(unspecified);
            await insert.ExecuteAsync();

            await using RowReader reader = await c.CreateCommand("SELECT a, b FROM tzt").ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(Show(utc), Show(reader.GetDateTime(0)));
            Assert.Equal(Show(unspecified), Show(reader.GetDateTime(1)));
        }
    }

    [Fact]
    public async Task a32_an_idle_pooled_connection_still_holds_its_advisory_lock_until_its_next_use()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = Opts(server);
            options.MaximumPoolSize = 1;
            await using var source = new PostgresSource(options);
            await using var observer = new PostgresSource(WithoutPool(Opts(server)));
            await using DatabaseConnection watch = await observer.OpenConnectionAsync();

            await using (DatabaseConnection c = await source.OpenConnectionAsync())
            {
                await ExecAsync(c, "SELECT pg_advisory_lock(1)");
            }

            Assert.False(await TryLockAsync(watch), "the lock was free while its connection was idle");

            await using (DatabaseConnection c = await source.OpenConnectionAsync())
            {
                Assert.Equal(1L, await CountAsync(c, "SELECT 1"));
            }

            Assert.True(await TryLockAsync(watch), "the lock was still held after the connection's next use");
            await ExecAsync(watch, "SELECT pg_advisory_unlock(1)");
        }
    }

    private static async Task<bool> TryLockAsync(DatabaseConnection connection)
    {
        await using RowReader reader = await connection.CreateCommand("SELECT pg_try_advisory_lock(1)").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetBoolean(0);
    }

    // ------------------------------------------------------------------ A19 to A22: untrusted input, limits, allocation, guards

    [Theory]
    [InlineData("data-postgres-messages")]
    [InlineData("data-postgres-values")]
    [InlineData("data-postgres-scram")]
    [InlineData("data-postgres-connstring")]
    public void a19_every_fuzz_target_runs_its_committed_seeds_without_a_finding(string targetId)
    {
        FuzzTarget target = FuzzTargets.Find(targetId) ?? throw new InvalidOperationException($"no fuzz target {targetId}");
        string root = VerificationAssets.Path($"fuzz/{targetId}");
        string[] seeds =
        [
            .. new[] { "corpus", "repros" }
                .Select(part => Path.Combine(root, part))
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateFiles)
                .Where(file => !Path.GetFileName(file).StartsWith('.'))
                .Order(StringComparer.Ordinal),
        ];
        Assert.NotEmpty(seeds);

        using var oracle = new FuzzOracle();
        foreach (string seed in seeds)
        {
            FuzzVerdict verdict = oracle.Evaluate(target, File.ReadAllBytes(seed), FuzzOracle.TheoryDeadline);
            Assert.True(
                verdict.Kind == FuzzKind.Pass,
                $"{Path.GetFileName(seed)}: {verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
            );
            Assert.True(
                verdict.MaxRequestBytes <= target.Budgets.MaxRequest,
                $"{Path.GetFileName(seed)} requested {verdict.MaxRequestBytes} bytes"
            );
        }
    }

    private static readonly PostgresSourceOptions StreamOptions = new()
    {
        Host = "stream",
        Username = "u",
        Database = "d",
        SslMode = PostgresSslMode.Disable,
        Pooling = false,
    };

    private static PostgresSourceOptions StreamOptionsWith(DatabaseLimits limits) =>
        new()
        {
            Host = "stream",
            Username = "u",
            Database = "d",
            SslMode = PostgresSslMode.Disable,
            Pooling = false,
            Limits = limits,
        };

    [Fact]
    public async Task a20_a_message_row_field_or_column_count_above_its_cap_fails_naming_the_limit_before_the_buffer()
    {
        byte[] prefix = Cat(Msg((byte)'1'), Msg((byte)'2'));
        (string Limit, int Cap, DatabaseLimits Limits, byte[] Reply, int Declared)[] cases =
        [
            (
                "MaxFieldBytes",
                100_000,
                new DatabaseLimits { MaxFieldBytes = 100_000 },
                Cat(prefix, RowDescription(1, 25, -1), TextRow(100_001), Msg((byte)'C', w => w.Z("SELECT 1")), ReadyMessage()),
                100_001
            ),
            (
                "MaxRowBytes",
                100_000,
                new DatabaseLimits { MaxRowBytes = 100_000 },
                Cat(
                    prefix,
                    RowDescription(2, 25, -1),
                    TextRow(60_000, 60_000),
                    Msg((byte)'C', w => w.Z("SELECT 1")),
                    ReadyMessage()
                ),
                120_000
            ),
            (
                "MaxMessageBytes",
                100_000,
                new DatabaseLimits { MaxMessageBytes = 100_000 },
                Cat(prefix, Msg((byte)'N', w => w.Raw(new byte[100_001])), RowDescription(1, 23, 4), ReadyMessage()),
                100_001
            ),
            ("MaxColumns", 3, new DatabaseLimits { MaxColumns = 3 }, Cat(prefix, RowDescription(4, 23, 4), ReadyMessage()), 4),
        ];
        foreach ((string limit, int cap, DatabaseLimits limits, byte[] reply, int declared) in cases)
        {
            var stream = new QaStream(reply);
            await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptionsWith(limits));
            long largest = 0;
            DatabaseBuffers.RequestedForTests = request => largest = Math.Max(largest, request);
            try
            {
                var failure = await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
                {
                    DatabaseCommand command = connection.CreateCommand("SELECT 1");
                    await using RowReader reader = await command.ExecuteReaderAsync();
                    while (await reader.ReadAsync()) { }
                });

                string message = Digits(failure.Message);
                Assert.Contains(limit, message, StringComparison.Ordinal);
                Assert.Contains(cap.ToString(CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
                if (limit is "MaxFieldBytes" or "MaxColumns")
                {
                    Assert.Contains(declared.ToString(CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
                }

                if (limit != "MaxColumns")
                {
                    Assert.True(
                        largest < declared,
                        $"{limit}: a buffer of {largest} bytes was requested for a declared {declared}"
                    );
                }
            }
            finally
            {
                DatabaseBuffers.RequestedForTests = null;
            }
        }

        foreach (DatabaseServer server in Servers())
        {
            int writes = 0;
            PostgresSourceOptions options = Opts(server);
            options.Limits = new DatabaseLimits { MaxArrayLength = 1000 };
            options.WriteObserver = _ => Interlocked.Increment(ref writes);
            await using var source = new PostgresSource(options);
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            int before = Volatile.Read(ref writes);

            DatabaseCommand over = c.CreateCommand("SELECT count(*) FROM unnest($1)");
            var failure = await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
            {
                over.Parameters.AddArray<int>(new int[1001]);
                await over.ExecuteAsync();
            });

            Assert.Contains("MaxArrayLength", failure.Message, StringComparison.Ordinal);
            Assert.Equal(before, Volatile.Read(ref writes));
            DatabaseCommand exact = c.CreateCommand("SELECT count(*) FROM unnest($1)");
            exact.Parameters.AddArray<int>(new int[1000]);
            await using (RowReader reader = await exact.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal(1000L, reader.GetInt64(0));
            }

            Assert.Equal(1L, await CountAsync(c, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a21_reading_rows_allocates_nothing_per_row_and_a_prepared_query_ignores_its_column_count()
    {
        const int rows = 1000;
        byte[] reply = Cat(
            Msg((byte)'1'),
            Msg((byte)'2'),
            RowDescription(3, 23, 4),
            Cat([.. Enumerable.Range(0, rows).Select(i => Int4Row(3, i))]),
            Msg((byte)'C', w => w.Z($"SELECT {rows}")),
            ReadyMessage()
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(new QaStream(reply, 1500), StreamOptions);
        DatabaseCommand command = connection.CreateCommand("SELECT a, b, c FROM t");
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        long sum = reader.GetInt32(0) + reader.GetInt32(1) + reader.GetInt32(2);
        int read = 1;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        while (await reader.ReadAsync())
        {
            read++;
            sum += reader.GetInt32(0) + reader.GetInt32(1) + reader.GetInt32(2);
        }

        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(rows, read);
        Assert.True(sum > 0);

        long one = await PreparedAllocationAsync(1);
        long ten = await PreparedAllocationAsync(10);
        Assert.Equal(one, ten);
        Assert.SkipWhen(
            Postgres.ReaderTests.IsDebugBuild,
            "Per-row allocation is measured in Release: run tools/test.sh --project core -c Release a21_reading_rows"
        );
        Assert.Equal(0L, allocated);
    }

    private static async Task<long> PreparedAllocationAsync(int columns)
    {
        const int warm = 6;
        const int measured = 60;
        byte[] first = Cat(
            Msg((byte)'1'),
            Msg((byte)'2'),
            RowDescription(columns, 23, 4),
            Int4Row(columns, 1),
            Msg((byte)'C', w => w.Z("SELECT 1")),
            ReadyMessage()
        );
        byte[] second = Cat(
            Msg((byte)'1'),
            Msg((byte)'t', w => w.I16(0)),
            RowDescription(columns, 23, 4),
            Msg((byte)'2'),
            Int4Row(columns, 1),
            Msg((byte)'C', w => w.Z("SELECT 1")),
            ReadyMessage()
        );
        byte[] later = Cat(Msg((byte)'2'), Int4Row(columns, 1), Msg((byte)'C', w => w.Z("SELECT 1")), ReadyMessage());
        byte[] reply = Cat(first, second, Cat([.. Enumerable.Repeat(later, warm + measured)]));
        await using PostgresConnection connection = PostgresConnection.ForStream(new QaStream(reply), StreamOptions);
        string sql = "SELECT " + string.Join(", ", Enumerable.Range(0, columns).Select(i => $"{i + 1}"));
        long total = 0;
        for (int run = 0; run < 2 + warm + measured; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            DatabaseCommand command = connection.CreateCommand(sql);
            await using (RowReader reader = await command.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                long sum = 0;
                for (int column = 0; column < columns; column++)
                {
                    sum += reader.GetInt32(column);
                }

                Assert.True(sum > 0);
                Assert.False(await reader.ReadAsync());
            }

            if (run >= 2 + warm)
            {
                total += GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }

        return total;
    }

    [Fact]
    public async Task a22_the_guard_tests_pass_over_the_driver_and_the_core_build_adds_no_warning()
    {
        string root = RepositoryRoot();
        string dll = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.dll");
        Assert.Contains(typeof(PostgresSource).Assembly.GetTypes(), type => type.Namespace == "Darkraise.Data.Drivers.Postgres");

        (int exit, string output) = await RunTestHostAsync(
            dll,
            [
                "--filter-class",
                "*.ModuleGuardTests",
                "--filter-class",
                "*.LayerRuleTests",
                "--filter-class",
                "*.MemberRuleTests",
                "--filter-class",
                "*.NamespaceGuardTests",
                "--no-ansi",
                "--progress",
                "off",
            ],
            TimeSpan.FromMinutes(10)
        );
        Assert.True(exit == 0, output);
        Assert.Matches(@"failed: 0", output);

        string scratch = Path.Combine(Path.GetTempPath(), "qa-a22-" + Guid.NewGuid().ToString("N"));
        try
        {
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (
                string argument in new[]
                {
                    "build",
                    Path.Combine(root, "src", "Darkraise", "Darkraise.csproj"),
                    "-c",
                    "Release",
                    "--no-incremental",
                    "-nologo",
                    "-v:m",
                    "-clp:Summary",
                    "-o",
                    scratch,
                }
            )
            {
                start.ArgumentList.Add(argument);
            }

            using Process build = Process.Start(start)!;
            Task<string> text = build.StandardOutput.ReadToEndAsync();
            Task<string> errors = build.StandardError.ReadToEndAsync();
            using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            await build.WaitForExitAsync(cancel.Token);
            string log = await text + await errors;
            Assert.True(build.ExitCode == 0, log);
            Assert.Matches(@"\b0 Warning\(s\)", log);
            Assert.Matches(@"\b0 Error\(s\)", log);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
    }

    // ------------------------------------------------------------------ A25, A26: connection strings and documentation

    [Fact]
    public void a25_unknown_and_unsupported_keywords_and_sslmode_allow_throw_naming_themselves_and_hide_the_password()
    {
        var unknown = Assert.Throws<ArgumentException>(() => PostgresSourceOptions.Parse("Host=h;Username=u;Frobnicate Level=3"));
        Assert.Contains("Frobnicate", unknown.Message, StringComparison.OrdinalIgnoreCase);

        var unsupported = Assert.Throws<ArgumentException>(() =>
            PostgresSourceOptions.Parse("Host=h;Username=u;Multiplexing=true")
        );
        Assert.Contains("Multiplexing", unsupported.Message, StringComparison.OrdinalIgnoreCase);

        var allowString = Assert.Throws<ArgumentException>(() => PostgresSourceOptions.Parse("Host=h;Username=u;SSL Mode=allow"));
        Assert.Contains("allow", allowString.Message, StringComparison.OrdinalIgnoreCase);
        var allowUri = Assert.Throws<ArgumentException>(() => new PostgresSource("postgresql://u@h/d?sslmode=allow"));
        Assert.Contains("allow", allowUri.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Prefer", allowUri.Message, StringComparison.Ordinal);

        const string password = "Pa55w0rd-QA-secret";
        var hidden = Assert.Throws<ArgumentException>(() =>
            PostgresSourceOptions.Parse($"Host=h;Username=u;Password={password};Bogus Keyword=1")
        );
        Assert.DoesNotContain(password, hidden.ToString(), StringComparison.Ordinal);
        var hiddenUri = Assert.Throws<ArgumentException>(() =>
            PostgresSourceOptions.Parse($"postgresql://u:{password}@h/d?bogus_key=1")
        );
        Assert.DoesNotContain(password, hiddenUri.ToString(), StringComparison.Ordinal);

        PostgresSourceOptions parsed = PostgresSourceOptions.Parse($"Host=h;Username=u;Password={password};Database=d");
        Assert.Contains("Password=***", parsed.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(password, parsed.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void a26_the_readme_sample_equals_the_test_body_and_every_public_driver_type_is_documented()
    {
        string root = RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Data", "README.md"));
        int heading = Array.FindIndex(readme, line => Regex.IsMatch(line, @"^##\s+.*Postgre", RegexOptions.IgnoreCase));
        Assert.True(heading >= 0, "the README has no PostgreSQL driver section");
        int open = Array.FindIndex(readme, heading, line => line.TrimStart().StartsWith("```csharp", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open > heading && close > open);
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim()).Where(line => line.Length > 0)];

        string[] source = File.ReadAllLines(
            Path.Combine(root, "tests", "Darkraise.Data.Testing", "Behaviour", "Postgres", "Readme.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:postgres-driver");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.True(start >= 0 && end > start);
        string[] body = [.. source[(start + 1)..end].Select(line => line.Trim()).Where(line => line.Length > 0)];
        Assert.NotEmpty(body);
        Assert.Equal(body, sample);

        Assert.Contains(
            "CS1591.severity = error",
            File.ReadAllText(Path.Combine(root, "src", "Darkraise", "Data", ".editorconfig")),
            StringComparison.Ordinal
        );
        XDocument documentation = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Darkraise.xml"));
        Dictionary<string, string> summaries = documentation
            .Descendants("member")
            .Where(member =>
                (string?)member.Attribute("name") is { } name
                && name.StartsWith("T:Darkraise.Data.Drivers", StringComparison.Ordinal)
            )
            .ToDictionary(
                member => ((string)member.Attribute("name")!)[2..],
                member => member.Element("summary")?.Value.Trim() ?? ""
            );
        Type[] publicTypes =
        [
            .. typeof(DatabaseSource)
                .Assembly.GetExportedTypes()
                .Where(type => type.Namespace?.StartsWith("Darkraise.Data.Drivers", StringComparison.Ordinal) == true),
        ];
        Assert.Contains(publicTypes, type => type == typeof(PostgresSource));
        foreach (Type type in publicTypes)
        {
            string key = type.FullName!.Replace('+', '.');
            Assert.True(summaries.TryGetValue(key, out string? summary) && summary.Length > 0, $"{key} has no XML summary");
        }
    }

    // ------------------------------------------------------------------ A29, A36: broken sockets and a full pipe

    [Fact]
    public async Task a29_a_socket_broken_after_the_write_is_outcome_unknown_and_one_broken_before_it_is_transient()
    {
        await using (
            var afterWrite = new QaServer(
                async (session, _, cancellation) =>
                {
                    await session.AcceptStartupAsync(cancellation);
                    await session.SendAsync(StartupReply());
                    await session.ReadPipelineAsync(cancellation);
                    session.Close();
                }
            )
        )
        {
            await using var source = new PostgresSource(Scripted(afterWrite.Port));
            await using DatabaseConnection c = await source.OpenConnectionAsync();

            var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            {
                await using RowReader reader = await c.CreateCommand("SELECT 1").ExecuteReaderAsync();
                while (await reader.ReadAsync()) { }
            });

            Assert.True(failure.OutcomeUnknown);
            Assert.False(failure.IsTransient);
        }

        await using (
            var beforeWrite = new QaServer(
                async (session, _, cancellation) =>
                {
                    await session.AcceptStartupAsync(cancellation);
                    await session.SendAsync(StartupReply());
                    await session.ReadExactAsync(1, cancellation);
                    session.Reset();
                }
            )
        )
        {
            await using var source = new PostgresSource(Scripted(beforeWrite.Port));
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            DatabaseCommand huge = c.CreateCommand("SELECT length($1::text)");
            huge.Parameters.Add(new string('x', 40_000_000));

            var failure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            {
                await using RowReader reader = await huge.ExecuteReaderAsync();
                while (await reader.ReadAsync()) { }
            });

            Assert.True(failure.IsTransient);
        }
    }

    [Fact]
    public async Task a36_a_batch_larger_than_the_socket_buffers_completes_and_one_to_a_server_that_never_reads_times_out()
    {
        const int statements = 8;
        const int each = 200_000;
        await using (
            var echo = new QaServer(
                async (session, _, cancellation) =>
                {
                    await session.AcceptStartupAsync(cancellation);
                    await session.SendAsync(StartupReply());
                    while (true)
                    {
                        (byte type, byte[] body) = await session.ReadMessageAsync(cancellation);
                        switch ((char)type)
                        {
                            case 'P':
                                await session.SendAsync(Msg((byte)'1'));
                                break;
                            case 'B':
                                await session.SendAsync(Msg((byte)'2'));
                                break;
                            case 'D':
                                await session.SendAsync(RowDescription(1, 25, -1, "v"));
                                break;
                            case 'E':
                                await session.SendAsync(TextRow(each), Msg((byte)'C', w => w.Z("SELECT 1")));
                                break;
                            case 'S':
                                await session.SendAsync(ReadyMessage());
                                break;
                        }
                    }
                },
                bufferSize: 4096
            )
        )
        {
            await using var source = new PostgresSource(
                Scripted(
                    echo.Port,
                    o =>
                    {
                        o.SocketBufferSize = 4096;
                        o.CommandTimeout = TimeSpan.FromSeconds(60);
                    }
                )
            );
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            DatabaseBatch batch = c.CreateBatch();
            for (int i = 0; i < statements; i++)
            {
                batch.Add($"SELECT $1::text AS c{i}").Add(new string('q', each));
            }

            await using RowReader reader = await batch.ExecuteReaderAsync();
            int results = 0;
            do
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal(each, reader.GetString(0).Length);
                results++;
            } while (await reader.NextResultAsync());

            Assert.Equal(statements, results);
        }

        await using (
            var silent = new QaServer(
                async (session, _, cancellation) =>
                {
                    await session.AcceptStartupAsync(cancellation);
                    await session.SendAsync(StartupReply());
                    await Task.Delay(Timeout.Infinite, cancellation);
                },
                bufferSize: 4096
            )
        )
        {
            await using var source = new PostgresSource(
                Scripted(
                    silent.Port,
                    o =>
                    {
                        o.SocketBufferSize = 4096;
                        o.CommandTimeout = TimeSpan.FromSeconds(2);
                    }
                )
            );
            await using DatabaseConnection c = await source.OpenConnectionAsync();
            DatabaseBatch batch = c.CreateBatch();
            for (int i = 0; i < 6; i++)
            {
                batch.Add($"SELECT $1::text AS c{i}").Add(new string('q', 1_000_000));
            }

            var watch = Stopwatch.StartNew();
            await Assert.ThrowsAsync<DatabaseTimeoutException>(async () => await batch.ExecuteAsync());
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"took {watch.Elapsed}");
        }
    }

    // ------------------------------------------------------------------ A33 to A35: suites and guards

    [Fact]
    public async Task a33_the_postgres_behaviour_suite_passes_twice_in_succession_against_the_same_servers()
    {
        Servers();
        string dll = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.dll");
        string servers = Environment.GetEnvironmentVariable(DatabaseServers.ServersVariable)!;
        for (int run = 0; run < 2; run++)
        {
            (int exit, string output) = await RunTestHostAsync(
                dll,
                ["--filter-class", "*.BehaviourSuiteTests", "--no-ansi", "--progress", "off"],
                TimeSpan.FromMinutes(20),
                new Dictionary<string, string> { [DatabaseServers.ServersVariable] = servers }
            );
            Assert.True(exit == 0, $"run {run + 1}: {output}");
            Assert.Matches(@"failed: 0", output);
            Assert.Matches(@"succeeded: [1-9]", output);
            Assert.DoesNotMatch(@"skipped: [1-9]", output);
        }
    }

    [Fact]
    public void a34_the_row_source_yields_one_named_test_when_the_variable_names_it_and_all_rows_when_it_does_not()
    {
        var server = new DatabaseServer("postgres-x", "postgres", "18", "h", 1, "u", "p", "d");
        var announcement = new DatabaseAnnouncement(true, [server], []);
        BehaviourTest[] tests =
        [
            .. new[] { "Alpha_first", "Beta_second", "Gamma_third" }.Select(name => new BehaviourTest(
                name,
                (_, _) => Task.CompletedTask,
                ["postgres"]
            )),
        ];

        IReadOnlyList<BehaviourRow> named = BehaviourRows.For(announcement, tests, "Beta_second");
        Assert.Equal(["Beta_second"], named.Select(row => row.Test));
        Assert.All(named, row => Assert.Equal("postgres-x", row.Server));

        Assert.Equal(
            ["Alpha_first", "Gamma_third"],
            BehaviourRows.For(announcement, tests, "Alpha_first,Gamma_third").Select(row => row.Test)
        );
        Assert.Equal(
            ["Alpha_first", "Beta_second", "Gamma_third"],
            BehaviourRows.For(announcement, tests, null).Select(row => row.Test)
        );
        Assert.Equal(
            ["Alpha_first", "Beta_second", "Gamma_third"],
            BehaviourRows.For(announcement, tests, "").Select(row => row.Test)
        );
        Assert.Equal("DARKRAISE_DATA_TESTS", BehaviourRows.FilterVariable);
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(BehaviourRows.FilterVariable)))
        {
            Assert.Equal(3, BehaviourRows.For(announcement, tests).Count);
        }
    }

    [Fact]
    public async Task a35_the_driver_fuzz_guard_fails_when_a_driver_namespace_has_no_registered_fuzz_asset()
    {
        Assert.Contains(typeof(PostgresSource).Assembly.GetTypes(), type => type.Namespace == "Darkraise.Data.Drivers.Postgres");
        string scratch = Path.Combine(Path.GetTempPath(), "qa-a35-" + Guid.NewGuid().ToString("N"));
        try
        {
            string assets = Path.Combine(scratch, "assets", "verification");
            Directory.CreateDirectory(assets);
            string verification = VerificationAssets.LocateRoot();
            File.Copy(Path.Combine(verification, "tolerances.json"), Path.Combine(assets, "tolerances.json"));
            string app = Path.Combine(scratch, "app");
            CopyDirectory(AppContext.BaseDirectory, app);
            string dll = Path.Combine(app, "Darkraise.Tests.dll");
            string[] arguments =
            [
                "--filter-method",
                "*.Every_driver_namespace_has_a_fuzz_target",
                "--no-ansi",
                "--progress",
                "off",
            ];

            JsonNode register = JsonNode.Parse(File.ReadAllText(Path.Combine(verification, "register.json")))!;
            File.WriteAllText(Path.Combine(assets, "register.json"), register.ToJsonString());
            (int controlExit, string control) = await RunTestHostAsync(dll, arguments, TimeSpan.FromMinutes(5));
            Assert.True(controlExit == 0, "the guard fails over the unmodified register: " + control);

            JsonArray all = register["assets"]!.AsArray();
            foreach (JsonNode? asset in all.ToArray())
            {
                if (((string?)asset?["id"])?.StartsWith("fuzz.data", StringComparison.Ordinal) == true)
                {
                    all.Remove(asset);
                }
            }

            File.WriteAllText(Path.Combine(assets, "register.json"), register.ToJsonString());
            (int exit, string output) = await RunTestHostAsync(dll, arguments, TimeSpan.FromMinutes(5));
            Assert.NotEqual(0, exit);
            Assert.Contains("Darkraise.Data.Drivers.Postgres", output, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string directory in Directory.EnumerateDirectories(from))
        {
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }

    // ------------------------------------------------------------------ the scripted SCRAM server

    private enum ScramFault
    {
        None,
        WrongSignature,
        ForeignNonce,
    }

    private static async Task ScramServerAsync(
        QaSession session,
        string password,
        ScramFault fault,
        int iterations,
        CancellationToken cancellation
    )
    {
        await session.AcceptStartupAsync(cancellation);
        await session.SendAsync(Msg((byte)'R', w => w.I32(10).Z("SCRAM-SHA-256").B(0)));
        (_, byte[] initial) = await session.ReadMessageAsync(cancellation);
        int zero = Array.IndexOf(initial, (byte)0);
        int length = BinaryPrimitives.ReadInt32BigEndian(initial.AsSpan(zero + 1));
        string clientFirst = Encoding.UTF8.GetString(initial, zero + 5, length);
        string bare = clientFirst[(clientFirst.IndexOf(",,", StringComparison.Ordinal) + 2)..];
        string clientNonce = bare.Split(',').First(part => part.StartsWith("r=", StringComparison.Ordinal))[2..];
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        string suffix = Convert.ToBase64String(RandomNumberGenerator.GetBytes(12));
        string nonce = fault == ScramFault.ForeignNonce ? "FOREIGN" + suffix : clientNonce + suffix;
        string serverFirst = $"r={nonce},s={Convert.ToBase64String(salt)},i={iterations}";
        await session.SendAsync(Msg((byte)'R', w => w.I32(11).Raw(Encoding.UTF8.GetBytes(serverFirst))));

        (_, byte[] final) = await session.ReadMessageAsync(cancellation);
        string clientFinal = Encoding.UTF8.GetString(final);
        int proofAt = clientFinal.LastIndexOf(",p=", StringComparison.Ordinal);
        string withoutProof = clientFinal[..proofAt];
        string authMessage = $"{bare},{serverFirst},{withoutProof}";
        byte[] salted = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32
        );
        byte[] clientKey = HMACSHA256.HashData(salted, "Client Key"u8);
        byte[] storedKey = SHA256.HashData(clientKey);
        byte[] clientSignature = HMACSHA256.HashData(storedKey, Encoding.UTF8.GetBytes(authMessage));
        byte[] expectedProof = [.. clientKey.Zip(clientSignature, (a, b) => (byte)(a ^ b))];
        byte[] proof = Convert.FromBase64String(clientFinal[(proofAt + 3)..]);
        if (!proof.AsSpan().SequenceEqual(expectedProof))
        {
            await session.SendAsync(ErrorMessage("28P01", "scripted: the proof is wrong"));
            return;
        }

        byte[] serverKey = HMACSHA256.HashData(salted, "Server Key"u8);
        byte[] signature = HMACSHA256.HashData(serverKey, Encoding.UTF8.GetBytes(authMessage));
        if (fault == ScramFault.WrongSignature)
        {
            signature[0] ^= 0xFF;
        }

        await session.SendAsync(
            Msg((byte)'R', w => w.I32(12).Raw(Encoding.UTF8.GetBytes("v=" + Convert.ToBase64String(signature))))
        );
        await session.SendAsync(StartupReply());
        await session.ReadToEndAsync(TimeSpan.FromSeconds(5));
    }
}

// ---------------------------------------------------------------------- scripted-server plumbing

internal sealed class Wire
{
    private readonly List<byte> _bytes = [];

    public Wire I32(int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        _bytes.AddRange(buffer.ToArray());
        return this;
    }

    public Wire I16(short value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(buffer, value);
        _bytes.AddRange(buffer.ToArray());
        return this;
    }

    public Wire B(byte value)
    {
        _bytes.Add(value);
        return this;
    }

    public Wire Raw(byte[] value)
    {
        _bytes.AddRange(value);
        return this;
    }

    public Wire Z(string value)
    {
        _bytes.AddRange(Encoding.UTF8.GetBytes(value));
        _bytes.Add(0);
        return this;
    }

    public byte[] ToArray() => [.. _bytes];
}

internal sealed class QaSession(Socket socket) : IDisposable
{
    private readonly NetworkStream _stream = new(socket, ownsSocket: false);

    public async Task<byte[]> ReadExactAsync(int count, CancellationToken cancellation)
    {
        byte[] buffer = new byte[count];
        int read = 0;
        while (read < count)
        {
            int n = await _stream.ReadAsync(buffer.AsMemory(read), cancellation);
            if (n == 0)
            {
                throw new EndOfStreamException();
            }

            read += n;
        }

        return buffer;
    }

    public async Task<byte[]> ReadStartupPacketAsync(CancellationToken cancellation)
    {
        byte[] head = await ReadExactAsync(4, cancellation);
        return await ReadExactAsync(BinaryPrimitives.ReadInt32BigEndian(head) - 4, cancellation);
    }

    public async Task<byte[]> AcceptStartupAsync(CancellationToken cancellation)
    {
        byte[] body = await ReadStartupPacketAsync(cancellation);
        if (BinaryPrimitives.ReadInt32BigEndian(body) == 80877103)
        {
            await SendRawAsync([(byte)'N']);
            body = await ReadStartupPacketAsync(cancellation);
        }

        return body;
    }

    public async Task<(byte Type, byte[] Body)> ReadMessageAsync(CancellationToken cancellation)
    {
        byte[] head = await ReadExactAsync(5, cancellation);
        byte[] body = await ReadExactAsync(BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(1)) - 4, cancellation);
        return (head[0], body);
    }

    public async Task<List<(byte Type, byte[] Body)>> ReadPipelineAsync(CancellationToken cancellation)
    {
        var messages = new List<(byte Type, byte[] Body)>();
        while (true)
        {
            (byte Type, byte[] Body) message = await ReadMessageAsync(cancellation);
            messages.Add(message);
            if (message.Type is (byte)'S' or (byte)'X')
            {
                return messages;
            }
        }
    }

    public async Task SendAsync(params byte[][] messages)
    {
        await _stream.WriteAsync(messages.SelectMany(message => message).ToArray());
    }

    public async Task SendRawAsync(byte[] bytes)
    {
        await _stream.WriteAsync(bytes);
    }

    public async Task<byte[]> ReadToEndAsync(TimeSpan wait)
    {
        using var timeout = new CancellationTokenSource(wait);
        var all = new MemoryStream();
        byte[] buffer = new byte[4096];
        try
        {
            while (true)
            {
                int n = await _stream.ReadAsync(buffer, timeout.Token);
                if (n == 0)
                {
                    break;
                }

                all.Write(buffer, 0, n);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException) { }

        return all.ToArray();
    }

    public void Close() => socket.Close();

    public void Reset()
    {
        socket.LingerState = new LingerOption(true, 0);
        socket.Close();
    }

    public void Dispose() => socket.Dispose();
}

internal sealed class QaServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<QaSession, int, CancellationToken, Task> _script;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _scripts = [];
    private readonly List<QaSession> _sessions = [];
    private readonly int? _bufferSize;
    private readonly Task _accepting;

    public QaServer(Func<QaSession, int, CancellationToken, Task> script, int? bufferSize = null)
    {
        _script = script;
        _bufferSize = bufferSize;
        if (bufferSize is int size)
        {
            _listener.Server.ReceiveBufferSize = size;
        }

        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public async Task WhenIdleAsync()
    {
        Task[] running;
        lock (_scripts)
        {
            running = [.. _scripts];
        }

        await Task.WhenAny(Task.WhenAll(running), Task.Delay(TimeSpan.FromSeconds(15)));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _accepting;
        }
        catch (Exception) { }

        lock (_scripts)
        {
            foreach (QaSession session in _sessions)
            {
                session.Dispose();
            }
        }

        Task[] running;
        lock (_scripts)
        {
            running = [.. _scripts];
        }

        await Task.WhenAny(Task.WhenAll(running), Task.Delay(TimeSpan.FromSeconds(5)));
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        int index = 0;
        while (true)
        {
            Socket socket;
            try
            {
                socket = await _listener.AcceptSocketAsync(_stop.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            if (_bufferSize is int size)
            {
                socket.SendBufferSize = size;
                socket.ReceiveBufferSize = size;
            }

            var session = new QaSession(socket);
            int mine = index++;
            lock (_scripts)
            {
                _sessions.Add(session);
                _scripts.Add(RunAsync(session, mine));
            }
        }
    }

    private async Task RunAsync(QaSession session, int index)
    {
        try
        {
            await _script(session, index, _stop.Token);
        }
        catch (Exception) { }
        finally
        {
            session.Dispose();
        }
    }
}

internal sealed class QaTap : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly MemoryStream _toServer = new();
    private readonly string _host;
    private readonly int _port;
    private readonly Task _accepting;

    public QaTap(string host, int port)
    {
        _host = host;
        _port = port;
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public byte[] ToServer()
    {
        lock (_toServer)
        {
            return _toServer.ToArray();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _accepting;
        }
        catch (Exception) { }

        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptSocketAsync(_stop.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                var server = new Socket(SocketType.Stream, ProtocolType.Tcp);
                await server.ConnectAsync(_host, _port, _stop.Token);
                await Task.WhenAll(PumpAsync(client, server, record: true), PumpAsync(server, client, record: false));
                client.Dispose();
                server.Dispose();
            });
        }
    }

    private async Task PumpAsync(Socket from, Socket to, bool record)
    {
        byte[] buffer = new byte[16384];
        try
        {
            while (true)
            {
                int n = await from.ReceiveAsync(buffer, _stop.Token);
                if (n == 0)
                {
                    break;
                }

                if (record)
                {
                    lock (_toServer)
                    {
                        _toServer.Write(buffer, 0, n);
                    }
                }

                await to.SendAsync(buffer.AsMemory(0, n), _stop.Token);
            }
        }
        catch (Exception) { }
        finally
        {
            try
            {
                to.Shutdown(SocketShutdown.Send);
            }
            catch (Exception) { }
        }
    }
}

internal sealed class QaLogger : ISimpleLogger
{
    private readonly ConcurrentQueue<string> _lines = new();

    public string CategoryName => "qa";

    public string Text => string.Join("\n", _lines);

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null) =>
        _lines.Enqueue($"{level}: {message}{(exception is null ? "" : "\n" + exception)}");

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        _lines.Enqueue($"{level}: {message} [{string.Join(", ", properties)}]{(exception is null ? "" : "\n" + exception)}");

    public void Log(LogEvent logEvent) =>
        _lines.Enqueue(
            $"{logEvent.Level}: {logEvent.RenderedMessage} {logEvent.MessageTemplate} [{string.Join(", ", logEvent.Properties)}] {logEvent.Exception}"
        );
}

internal sealed class QaStream(byte[] data, int maxRead = int.MaxValue) : Stream
{
    private int _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(Span<byte> buffer)
    {
        int count = Math.Min(Math.Min(buffer.Length, maxRead), data.Length - _position);
        data.AsSpan(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        new(Read(buffer.Span));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.FromResult(Read(buffer.AsSpan(offset, count)));

    public override void Write(ReadOnlySpan<byte> buffer) { }

    public override void Write(byte[] buffer, int offset, int count) { }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public override void Flush() { }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
