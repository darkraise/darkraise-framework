using System.Data;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Testing;

namespace Darkraise.Tests.Data.Drivers;

// Acceptance tests of the MySQL driver spec (docs/dforge/specs/2026-12-09-data-mysql-driver-design.md), written from its
// Acceptance section by a seat that had not read the plan. A statement with a test here is named a<n>_...; a statement
// needing a scripted server, a write hook, a CI run or a benchmark has none in this file.
// The tests read the servers file named by DARKRAISE_DATA_SERVERS and run against every MySQL server in it.
// One collection with BehaviourSuiteTests, as the PostgreSQL acceptance file: both use the servers' shared database.
[Collection("DataServers")]
public sealed class DataMysqlDriverAcceptance
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static List<DatabaseServer> Servers()
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        List<DatabaseServer> servers = [.. announcement.Servers.Where(server => server.Provider == "mysql")];
        Assert.SkipUnless(servers.Count > 0, "no MySQL server announced in DARKRAISE_DATA_SERVERS");
        return servers;
    }

    private static MySqlSourceOptions Options(
        DatabaseServer server,
        string? role = null,
        MySqlSslMode mode = MySqlSslMode.Required
    )
    {
        DatabaseRole? login = null;
        if (role is not null)
            login = server.Roles[role];
        var options = new MySqlSourceOptions
        {
            Server = server.Host,
            Port = server.Port,
            Database = server.Database,
            UserId = login?.User ?? server.User,
            Password = login?.Password ?? server.Password,
            SslMode = mode,
            Pooling = false,
        };
        if (mode == MySqlSslMode.None)
            options.AllowPublicKeyRetrieval = true;
        else
            options.SslCa = server.Ca;
        return options;
    }

    private static async Task<DatabaseConnection> Open(MySqlSourceOptions options)
    {
        await using var source = new MySqlSource(options);
        return await source.OpenConnectionAsync(Ct);
    }

    private static async Task Run(DatabaseConnection connection, string sql)
    {
        await connection.CreateCommand(sql).ExecuteAsync(Ct);
    }

    private static async Task<long> Scalar(DatabaseConnection connection, string sql)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetInt64(0);
    }

    private static async Task<string> Text(DatabaseConnection connection, string sql)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetString(0);
    }

    private static async Task<DatabaseConnection> Admin(DatabaseServer server) =>
        await Open(Options(server, "admin", MySqlSslMode.None));

    [Fact]
    public async Task a1_options_and_connection_string_connect_and_select_one()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using (DatabaseConnection connection = await Open(Options(server)))
                Assert.Equal(1L, await Scalar(connection, "SELECT 1"));

            string text =
                $"Server={server.Host};Port={server.Port};User ID={server.User};Password={server.Password};"
                + $"Database={server.Database};SslMode=Required;SslCa={server.Ca};Pooling=false";
            await using var source = new MySqlSource(text);
            await using DatabaseConnection viaString = await source.OpenConnectionAsync(Ct);
            Assert.Equal(1L, await Scalar(viaString, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a2_default_tls_mode_rejects_an_untrusted_certificate()
    {
        foreach (DatabaseServer server in Servers())
        {
            MySqlSourceOptions options = Options(server);
            options.SslCa = null;
            var thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(options));
            Assert.Contains("RemoteCertificateChainErrors", thrown.Message);
            Assert.DoesNotContain(server.Password, thrown.ToString());
            Assert.False(thrown.IsTransient);

            var fresh = new MySqlSourceOptions
            {
                Server = server.Host,
                UserId = "u",
                Password = "p",
            };
            Assert.Equal(MySqlSslMode.Required, fresh.SslMode);
        }
    }

    [Fact]
    public async Task a3_verify_modes_and_trust_server_certificate()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using (DatabaseConnection connection = await Open(Options(server, null, MySqlSslMode.VerifyFull)))
                Assert.Equal(1L, await Scalar(connection, "SELECT 1"));

            MySqlSourceOptions wrongName = Options(server, null, MySqlSslMode.VerifyFull);
            wrongName.Server = "localhost";
            var thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(wrongName));
            Assert.Contains("RemoteCertificateNameMismatch", thrown.Message);

            MySqlSourceOptions ca = Options(server, null, MySqlSslMode.VerifyCA);
            ca.Server = "localhost";
            await using (DatabaseConnection connection = await Open(ca))
                Assert.Equal(1L, await Scalar(connection, "SELECT 1"));

            MySqlSourceOptions trust = Options(server, null, MySqlSslMode.Required);
            trust.SslCa = null;
            trust.TrustServerCertificate = true;
            await using (DatabaseConnection connection = await Open(trust))
                Assert.Equal(1L, await Scalar(connection, "SELECT 1"));

            MySqlSourceOptions both = Options(server, null, MySqlSslMode.VerifyFull);
            both.SslCa = null;
            both.TrustServerCertificate = true;
            await Assert.ThrowsAsync<ArgumentException>(async () => await Open(both));
        }
    }

    [Fact]
    public async Task a4_full_authentication_after_a_cache_flush()
    {
        foreach (DatabaseServer server in Servers())
        {
            async Task Flush()
            {
                await using DatabaseConnection admin = await Admin(server);
                await Run(admin, "FLUSH PRIVILEGES");
            }

            await Flush();
            await using (DatabaseConnection c = await Open(Options(server, "sha2", MySqlSslMode.Required)))
                Assert.Contains("darkraise_sha2", await Text(c, "SELECT CURRENT_USER()"));
            await using (DatabaseConnection c = await Open(Options(server, "sha2", MySqlSslMode.Required)))
                Assert.Equal(1L, await Scalar(c, "SELECT 1"));

            await Flush();
            await using (DatabaseConnection c = await Open(Options(server, "sha2_plain", MySqlSslMode.None)))
                Assert.Contains("darkraise_sha2_plain", await Text(c, "SELECT CURRENT_USER()"));

            string pemPath = Path.Combine(Path.GetTempPath(), $"qa-rsa-{Guid.NewGuid():N}.pem");
            try
            {
                await using (DatabaseConnection admin = await Admin(server))
                {
                    await using RowReader reader = await admin
                        .CreateCommand("SHOW STATUS LIKE 'Caching_sha2_password_rsa_public_key'")
                        .ExecuteReaderAsync(Ct);
                    Assert.True(await reader.ReadAsync(Ct));
                    File.WriteAllText(pemPath, reader.GetString(1));
                }

                await Flush();
                MySqlSourceOptions viaFile = Options(server, "sha2_plain", MySqlSslMode.None);
                viaFile.AllowPublicKeyRetrieval = false;
                viaFile.ServerRsaPublicKeyFile = pemPath;
                await using DatabaseConnection c = await Open(viaFile);
                Assert.Contains("darkraise_sha2_plain", await Text(c, "SELECT CURRENT_USER()"));
            }
            finally
            {
                File.Delete(pemPath);
            }

            await Flush();
            MySqlSourceOptions neither = Options(server, "sha2_plain", MySqlSslMode.None);
            neither.AllowPublicKeyRetrieval = false;
            var thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(neither));
            Assert.Contains("Allow Public Key Retrieval", thrown.Message);
            Assert.Contains("Server RSA Public Key File", thrown.Message);
            Assert.DoesNotContain(server.Roles["sha2_plain"].Password, thrown.ToString());

            await Flush();
            await using (DatabaseConnection c = await Open(Options(server, "sha2_utf8", MySqlSslMode.Required)))
                Assert.Contains("darkraise_sha2_utf8", await Text(c, "SELECT CURRENT_USER()"));
            await Flush();
            await using (DatabaseConnection c = await Open(Options(server, "sha2_utf8", MySqlSslMode.None)))
                Assert.Contains("darkraise_sha2_utf8", await Text(c, "SELECT CURRENT_USER()"));

            if (server.Roles.ContainsKey("native"))
            {
                await using DatabaseConnection c = await Open(Options(server, "native", MySqlSslMode.Required));
                Assert.Contains("darkraise_native", await Text(c, "SELECT CURRENT_USER()"));
            }
        }
    }

    [Fact]
    public async Task a6_no_password_or_parameter_value_in_messages()
    {
        foreach (DatabaseServer server in Servers())
        {
            MySqlSourceOptions bad = Options(server);
            bad.Password = "Wrong_pw_QA_6";
            var thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(bad));
            Assert.DoesNotContain("Wrong_pw_QA_6", thrown.ToString());
            Assert.DoesNotContain("Wrong_pw_QA_6", bad.ToString());

            await using DatabaseConnection connection = await Open(Options(server));
            await Run(connection, "DROP TABLE IF EXISTS qa_a6");
            await Run(connection, "CREATE TABLE qa_a6 (id INT PRIMARY KEY, name VARCHAR(40) UNIQUE)");
            try
            {
                DatabaseCommand insert = connection.CreateCommand("INSERT INTO qa_a6 VALUES (?, ?)");
                insert.Parameters.Add(1);
                insert.Parameters.Add("secret-value-QA6");
                await insert.ExecuteAsync(Ct);

                DatabaseCommand dup = connection.CreateCommand("INSERT INTO qa_a6 VALUES (?, ?)");
                dup.Parameters.Add(2);
                dup.Parameters.Add("secret-value-QA6");
                var failure = await Assert.ThrowsAsync<DatabaseServerException>(async () => await dup.ExecuteAsync(Ct));
                Assert.DoesNotContain("secret-value-QA6", failure.ToString());
                Assert.DoesNotContain("secret-value-QA6", failure.Message);

                MySqlSourceOptions detail = Options(server);
                detail.IncludeErrorDetail = true;
                await using DatabaseConnection detailed = await Open(detail);
                DatabaseCommand dup2 = detailed.CreateCommand("INSERT INTO qa_a6 VALUES (?, ?)");
                dup2.Parameters.Add(3);
                dup2.Parameters.Add("secret-value-QA6");
                var withDetail = await Assert.ThrowsAsync<DatabaseServerException>(async () => await dup2.ExecuteAsync(Ct));
                Assert.Contains("secret-value-QA6", withDetail.Message);
            }
            finally
            {
                await Run(connection, "DROP TABLE IF EXISTS qa_a6");
            }
        }
    }

    [Fact]
    public async Task a7_server_errors_carry_number_and_state_and_transience()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using (DatabaseConnection connection = await Open(Options(server)))
            {
                await Run(connection, "DROP TABLE IF EXISTS qa_a7");
                await Run(connection, "CREATE TABLE qa_a7 (id INT PRIMARY KEY, v INT) ENGINE=InnoDB");
                try
                {
                    await Run(connection, "INSERT INTO qa_a7 VALUES (1, 0), (2, 0)");
                    var duplicate = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                        await Run(connection, "INSERT INTO qa_a7 VALUES (1, 0)")
                    );
                    Assert.Equal(1062, duplicate.ErrorNumber);
                    Assert.Equal("23000", duplicate.SqlState);

                    await using DatabaseConnection a = await Open(Options(server));
                    await using DatabaseConnection b = await Open(Options(server));
                    await using DatabaseTransaction ta = await a.BeginTransactionAsync(IsolationLevel.Unspecified, Ct);
                    await using DatabaseTransaction tb = await b.BeginTransactionAsync(IsolationLevel.Unspecified, Ct);
                    await Run(a, "UPDATE qa_a7 SET v = 1 WHERE id = 1");
                    await Run(b, "UPDATE qa_a7 SET v = 1 WHERE id = 2");
                    Task first = Task.Run(async () => await Run(a, "UPDATE qa_a7 SET v = 2 WHERE id = 2"), Ct);
                    await Task.Delay(1500, Ct);
                    Task second = Task.Run(async () => await Run(b, "UPDATE qa_a7 SET v = 2 WHERE id = 1"), Ct);
                    var failures = new List<DatabaseServerException>();
                    foreach (Task task in new[] { first, second })
                    {
                        try
                        {
                            await task;
                        }
                        catch (DatabaseServerException ex)
                        {
                            failures.Add(ex);
                        }
                    }

                    DatabaseServerException victim = Assert.Single(failures);
                    Assert.Equal(1213, victim.ErrorNumber);
                    Assert.True(victim.IsTransient);
                }
                finally
                {
                    await Run(connection, "DROP TABLE IF EXISTS qa_a7");
                }
            }

            MySqlSourceOptions wrong = Options(server);
            wrong.Password = "definitely-wrong";
            var connectFailure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(wrong));
            Assert.False(connectFailure.IsTransient);
            var inner = Assert.IsType<DatabaseServerException>(connectFailure.InnerException);
            Assert.Equal(1045, inner.ErrorNumber);

            MySqlSourceOptions certificate = Options(server);
            certificate.SslCa = null;
            var tlsFailure = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(certificate));
            Assert.False(tlsFailure.IsTransient);
        }
    }

    [Fact]
    public async Task a8_every_kind_round_trips_through_a_parameter_and_a_column()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, "DROP TABLE IF EXISTS qa_a8");
            await Run(
                c,
                "CREATE TABLE qa_a8 (id INT PRIMARY KEY, b TINYINT(1) NULL, s SMALLINT NULL, i INT NULL, bg BIGINT NULL, f FLOAT NULL, "
                    + "d DOUBLE NULL, dec6 DECIMAL(20,6) NULL, t VARCHAR(100) NULL, bl VARBINARY(16) NULL, dt DATE NULL, "
                    + "tm TIME(6) NULL, ts DATETIME(6) NULL, ui INT UNSIGNED NULL, yr YEAR NULL, bit1 BIT(1) NULL, js JSON NULL, "
                    + "en ENUM('x','y') NULL)"
            );
            try
            {
                DatabaseCommand insert = c.CreateCommand(
                    "INSERT INTO qa_a8 (id,b,s,i,bg,f,d,dec6,t,bl,dt,tm,ts) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)"
                );
                insert.Parameters.Add(1);
                insert.Parameters.Add(true);
                insert.Parameters.Add((short)-1234);
                insert.Parameters.Add(-123456789);
                insert.Parameters.Add(-1234567890123L);
                insert.Parameters.Add(1.5f);
                insert.Parameters.Add(2.718281828459045);
                insert.Parameters.Add(12345.678901m);
                insert.Parameters.Add("héllo wörld \U0001F600");
                insert.Parameters.Add(new byte[] { 1, 2, 3, 0, 255 });
                insert.Parameters.Add(new DateOnly(2026, 12, 9));
                insert.Parameters.Add(TimeSpan.FromHours(100) + TimeSpan.FromTicks(123456 * 10));
                insert.Parameters.Add(new DateTime(2026, 12, 9, 10, 11, 12, DateTimeKind.Utc).AddTicks(1234560));
                Assert.Equal(1, await insert.ExecuteAsync(Ct));

                DatabaseCommand nulls = c.CreateCommand(
                    "INSERT INTO qa_a8 (id,b,s,i,bg,f,d,dec6,t,bl,dt,tm,ts) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)"
                );
                nulls.Parameters.Add(2);
                nulls.Parameters.AddNull(ScalarKind.Boolean);
                nulls.Parameters.AddNull(ScalarKind.Int16);
                nulls.Parameters.AddNull(ScalarKind.Int32);
                nulls.Parameters.AddNull(ScalarKind.Int64);
                nulls.Parameters.AddNull(ScalarKind.Single);
                nulls.Parameters.AddNull(ScalarKind.Double);
                nulls.Parameters.AddNull(ScalarKind.Decimal);
                nulls.Parameters.AddNull(ScalarKind.String);
                nulls.Parameters.AddNull(ScalarKind.Bytes);
                nulls.Parameters.AddNull(ScalarKind.DateOnly);
                nulls.Parameters.AddNull(ScalarKind.TimeOnly);
                nulls.Parameters.AddNull(ScalarKind.DateTime);
                await nulls.ExecuteAsync(Ct);

                await Run(
                    c,
                    "INSERT INTO qa_a8 (id, ui, yr, bit1, js, en) VALUES (3, 4000000000, 2026, b'1', '{\"k\": [1, 2]}', 'y')"
                );

                async Task Check(DatabaseCommand select)
                {
                    await using RowReader r = await select.ExecuteReaderAsync(Ct);
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.True(r.GetBoolean(1));
                    Assert.Equal((short)-1234, r.GetInt16(2));
                    Assert.Equal(-123456789, r.GetInt32(3));
                    Assert.Equal(-1234567890123L, r.GetInt64(4));
                    Assert.Equal(1.5f, r.GetSingle(5));
                    Assert.Equal(2.718281828459045, r.GetDouble(6));
                    Assert.Equal(12345.678901m, r.GetDecimal(7));
                    Assert.Equal("héllo wörld \U0001F600", r.GetString(8));
                    Assert.Equal(new byte[] { 1, 2, 3, 0, 255 }, r.GetBytes(9));
                    Assert.Equal(new DateOnly(2026, 12, 9), r.GetDateOnly(10));
                    Assert.Equal(TimeSpan.FromHours(100) + TimeSpan.FromTicks(123456 * 10), r.GetTimeSpan(11));
                    Assert.Equal(new DateTime(2026, 12, 9, 10, 11, 12).AddTicks(1234560), r.GetDateTime(12));
                    Assert.False(await r.ReadAsync(Ct));
                }

                await Check(c.CreateCommand("SELECT * FROM qa_a8 WHERE id = 1"));
                DatabaseCommand parameterized = c.CreateCommand("SELECT * FROM qa_a8 WHERE id = ?");
                parameterized.Parameters.Add(1);
                await Check(parameterized);

                await using (RowReader r = await c.CreateCommand("SELECT * FROM qa_a8 WHERE id = 2").ExecuteReaderAsync(Ct))
                {
                    Assert.True(await r.ReadAsync(Ct));
                    for (int ordinal = 1; ordinal <= 12; ordinal++)
                        Assert.True(r.IsNull(ordinal), $"column {ordinal}");
                }

                await using (
                    RowReader r = await c.CreateCommand("SELECT ui, yr, bit1, js, en FROM qa_a8 WHERE id = 3")
                        .ExecuteReaderAsync(Ct)
                )
                {
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(4000000000L, r.GetInt64(0));
                    Assert.Equal(2026, r.GetInt32(1));
                    Assert.True(r.GetBoolean(2));
                    Assert.Contains("\"k\"", r.GetString(3));
                    Assert.Equal("y", r.GetString(4));
                }

                await using (
                    RowReader r = await c.CreateCommand("SELECT CAST('1.500000000000000000000000000000' AS DECIMAL(65,30))")
                        .ExecuteReaderAsync(Ct)
                )
                {
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(1.5m, r.GetDecimal(0));
                }

                await using (
                    RowReader r = await c.CreateCommand("SELECT CAST('0.123456789012345678901234567890' AS DECIMAL(65,30))")
                        .ExecuteReaderAsync(Ct)
                )
                {
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Throws<InvalidCastException>(() => r.GetDecimal(0));
                }
            }
            finally
            {
                await Run(c, "DROP TABLE IF EXISTS qa_a8");
            }
        }
    }

    [Fact]
    public async Task a9_wrong_reads_and_refused_parameters()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await using (
                RowReader r = await c.CreateCommand("SELECT 'text' AS word, NULL AS nothing, 18446744073709551615 AS big")
                    .ExecuteReaderAsync(Ct)
            )
            {
                Assert.True(await r.ReadAsync(Ct));
                var kind = Assert.Throws<InvalidCastException>(() => r.GetInt32(0));
                Assert.Contains("word", kind.Message);
                var nul = Assert.Throws<InvalidCastException>(() => r.GetInt32(1));
                Assert.Contains("nothing", nul.Message);
                var big = Assert.Throws<InvalidCastException>(() => r.GetInt64(2));
                Assert.Contains("big", big.Message);
            }

            await Run(c, "SET SESSION sql_mode = ''");
            await using (RowReader r = await c.CreateCommand("SELECT CAST('0000-00-00' AS DATE) AS zero").ExecuteReaderAsync(Ct))
            {
                Assert.True(await r.ReadAsync(Ct));
                if (!r.IsNull(0))
                {
                    var zero = Assert.Throws<InvalidCastException>(() => r.GetDateOnly(0));
                    Assert.Contains("zero", zero.Message);
                }
            }

            Assert.Throws<ArgumentException>(() =>
                c.CreateCommand("SELECT ?").Parameters.Add(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local))
            );
            Assert.Throws<ArgumentException>(() => c.CreateCommand("SELECT ?").Parameters.Add(TimeSpan.FromHours(839)));
            Assert.Throws<ArgumentException>(() => c.CreateCommand("SELECT ?").Parameters.Add("lone \uD800 surrogate"));
            Assert.Throws<NotSupportedException>(() => c.CreateCommand("SELECT ?").Parameters.AddArray<int>([1, 2]));
            Assert.Equal(1L, await Scalar(c, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a10_guid_formats()
    {
        foreach (DatabaseServer server in Servers())
        {
            var guid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
            await using (DatabaseConnection c = await Open(Options(server)))
            {
                await Run(c, "DROP TABLE IF EXISTS qa_a10");
                await Run(c, "CREATE TABLE qa_a10 (id INT PRIMARY KEY, g CHAR(36))");
                try
                {
                    DatabaseCommand insert = c.CreateCommand("INSERT INTO qa_a10 VALUES (1, ?)");
                    insert.Parameters.Add(guid);
                    await insert.ExecuteAsync(Ct);
                    Assert.Equal("00112233-4455-6677-8899-aabbccddeeff", await Text(c, "SELECT g FROM qa_a10"));
                    await using RowReader r = await c.CreateCommand("SELECT g FROM qa_a10").ExecuteReaderAsync(Ct);
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(guid, r.GetGuid(0));
                }
                finally
                {
                    await Run(c, "DROP TABLE IF EXISTS qa_a10");
                }
            }

            MySqlSourceOptions binary = Options(server);
            binary.GuidFormat = MySqlGuidFormat.Binary16;
            await using (DatabaseConnection c = await Open(binary))
            {
                await Run(c, "DROP TABLE IF EXISTS qa_a10b");
                await Run(c, "CREATE TABLE qa_a10b (id INT PRIMARY KEY, g BINARY(16), t CHAR(36))");
                try
                {
                    DatabaseCommand insert = c.CreateCommand("INSERT INTO qa_a10b VALUES (1, ?, ?)");
                    insert.Parameters.Add(guid);
                    insert.Parameters.Add("00112233-4455-6677-8899-aabbccddeeff");
                    await insert.ExecuteAsync(Ct);
                    Assert.Equal(1L, await Scalar(c, "SELECT g = UUID_TO_BIN(t) FROM qa_a10b"));
                    await using RowReader r = await c.CreateCommand("SELECT g, t FROM qa_a10b").ExecuteReaderAsync(Ct);
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(guid, r.GetGuid(0));
                    Assert.Equal(guid, r.GetGuid(1));
                }
                finally
                {
                    await Run(c, "DROP TABLE IF EXISTS qa_a10b");
                }
            }
        }
    }

    [Fact]
    public async Task a14_isolation_levels_and_session_restoration()
    {
        foreach (DatabaseServer server in Servers())
        {
            MySqlSourceOptions options = Options(server);
            options.Pooling = true;
            options.MaximumPoolSize = 1;
            await using var source = new MySqlSource(options);
            var levels = new Dictionary<IsolationLevel, string>
            {
                [IsolationLevel.ReadUncommitted] = "READ UNCOMMITTED",
                [IsolationLevel.ReadCommitted] = "READ COMMITTED",
                [IsolationLevel.RepeatableRead] = "REPEATABLE READ",
                [IsolationLevel.Serializable] = "SERIALIZABLE",
            };
            string serverDefault;
            await using (DatabaseConnection probe = await source.OpenConnectionAsync(Ct))
                serverDefault = await Text(probe, "SELECT @@session.transaction_isolation");

            foreach ((IsolationLevel level, string expected) in levels)
            {
                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                {
                    await using DatabaseTransaction transaction = await c.BeginTransactionAsync(level, Ct);
                    string actual = await Text(
                        c,
                        "SELECT ISOLATION_LEVEL FROM performance_schema.events_transactions_current WHERE THREAD_ID = PS_CURRENT_THREAD_ID()"
                    );
                    Assert.Equal(expected, actual);
                    await transaction.CommitAsync(Ct);
                    Assert.Equal(1L, await Scalar(c, "SELECT @@autocommit"));
                }

                await using DatabaseConnection next = await source.OpenConnectionAsync(Ct);
                Assert.Equal(serverDefault, await Text(next, "SELECT @@session.transaction_isolation"));
            }

            await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                await Assert.ThrowsAsync<NotSupportedException>(async () =>
                    await c.BeginTransactionAsync(IsolationLevel.Snapshot, Ct)
                );

            await using DatabaseConnection viewer = await Open(Options(server));
            await Run(viewer, "DROP TABLE IF EXISTS qa_a14");
            await Run(viewer, "CREATE TABLE qa_a14 (id INT PRIMARY KEY)");
            try
            {
                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                {
                    await using (DatabaseTransaction transaction = await c.BeginTransactionAsync(IsolationLevel.Unspecified, Ct))
                    {
                        await Run(c, "INSERT INTO qa_a14 VALUES (1)");
                    }

                    Assert.Equal(0L, await Scalar(viewer, "SELECT COUNT(*) FROM qa_a14"));

                    await using DatabaseTransaction rolledBack = await c.BeginTransactionAsync(IsolationLevel.Unspecified, Ct);
                    await Run(c, "INSERT INTO qa_a14 VALUES (2)");
                    await rolledBack.RollbackAsync(Ct);
                    Assert.Equal(1L, await Scalar(c, "SELECT @@autocommit"));
                    await Run(c, "INSERT INTO qa_a14 VALUES (3)");
                    Assert.Equal(1L, await Scalar(viewer, "SELECT COUNT(*) FROM qa_a14 WHERE id = 3"));
                    Assert.Equal(0L, await Scalar(viewer, "SELECT COUNT(*) FROM qa_a14 WHERE id IN (1, 2)"));
                }
            }
            finally
            {
                await Run(viewer, "DROP TABLE IF EXISTS qa_a14");
            }
        }
    }

    [Fact]
    public async Task a15_command_timeout_and_cancellation_kill_the_query()
    {
        foreach (DatabaseServer server in Servers())
        {
            MySqlSourceOptions options = Options(server);
            options.Pooling = true;
            options.MaximumPoolSize = 2;
            await using var source = new MySqlSource(options);
            await using (DatabaseConnection setup = await source.OpenConnectionAsync(Ct))
            {
                await Run(setup, "DROP TABLE IF EXISTS qa_a15");
                await Run(setup, "CREATE TABLE qa_a15 (id INT PRIMARY KEY)");
                await Run(setup, "INSERT INTO qa_a15 VALUES (1)");
            }

            try
            {
                var watch = Stopwatch.StartNew();
                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                {
                    DatabaseCommand slow = c.CreateCommand("SELECT id FROM qa_a15 WHERE SLEEP(10) = 0");
                    slow.Timeout = TimeSpan.FromSeconds(1);
                    await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
                        await ReadAll(await slow.ExecuteReaderAsync(Ct))
                    );
                }

                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"took {watch.Elapsed}");

                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                    Assert.Equal(7L, await Scalar(c, "SELECT 7"));

                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                {
                    DatabaseCommand slow = c.CreateCommand("SELECT id FROM qa_a15 WHERE SLEEP(10) = 0");
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                        await ReadAll(await slow.ExecuteReaderAsync(cancel.Token), cancel.Token)
                    );
                }

                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                    Assert.Equal(8L, await Scalar(c, "SELECT 8"));

                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                {
                    DatabaseCommand bare = c.CreateCommand("SELECT SLEEP(10)");
                    bare.Timeout = TimeSpan.FromSeconds(1);
                    await using RowReader r = await bare.ExecuteReaderAsync(Ct);
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(1L, r.GetInt64(0));
                }

                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                    Assert.Equal(9L, await Scalar(c, "SELECT 9"));
            }
            finally
            {
                await using DatabaseConnection cleanup = await Open(Options(server));
                await Run(cleanup, "DROP TABLE IF EXISTS qa_a15");
            }
        }
    }

    private static async Task<int> ReadAll(RowReader reader, CancellationToken token = default)
    {
        await using (reader)
        {
            int rows = 0;
            while (await reader.ReadAsync(token))
                rows++;
            return rows;
        }
    }

    [Fact]
    public async Task a27_connection_string_keywords()
    {
        string baseText = "Server=h;User ID=u";
        foreach (
            string keyword in new[]
            {
                "Bogus Keyword=1",
                "Compress=true",
                "Allow Load Local Infile=true",
                "GuidFormat=LittleEndianBinary16",
            }
        )
        {
            var thrown = Assert.Throws<ArgumentException>(() => MySqlSourceOptions.Parse($"{baseText};{keyword}"));
            string name = keyword.Split('=')[0];
            Assert.Contains(name, thrown.Message, StringComparison.OrdinalIgnoreCase);
        }

        var list = Assert.Throws<ArgumentException>(() => MySqlSourceOptions.Parse("Server=a,b;User ID=u;Password=PwQA27"));
        Assert.DoesNotContain("PwQA27", list.Message);
        Assert.Contains("Server", list.Message);

        var unknown = Assert.Throws<ArgumentException>(() => MySqlSourceOptions.Parse($"{baseText};Password=PwQA27;Nope=1"));
        Assert.DoesNotContain("PwQA27", unknown.Message);

        MySqlSourceOptions parsed = MySqlSourceOptions.Parse(baseText + ";Password=PwQA27");
        Assert.Contains("Password=***", parsed.ToString());
        Assert.DoesNotContain("PwQA27", parsed.ToString());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task a33_procedures_with_result_sets_and_out_parameters()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, "DROP PROCEDURE IF EXISTS qa_a33_two");
            await Run(c, "DROP PROCEDURE IF EXISTS qa_a33_param");
            await Run(c, "DROP PROCEDURE IF EXISTS qa_a33_out");
            try
            {
                await Run(c, "CREATE PROCEDURE qa_a33_two() BEGIN SELECT 1 AS a; SELECT 2 AS b; END");
                await Run(c, "CREATE PROCEDURE qa_a33_param(IN x INT) BEGIN SELECT x AS a; SELECT x + 1 AS b; END");
                await Run(c, "CREATE PROCEDURE qa_a33_out(OUT y INT) BEGIN SET y = 42; END");

                await using (RowReader r = await c.CreateCommand("CALL qa_a33_two()").ExecuteReaderAsync(Ct))
                {
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(1, r.GetInt32(0));
                    Assert.True(await r.NextResultAsync(Ct));
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(2, r.GetInt32(0));
                    Assert.False(await r.NextResultAsync(Ct));
                }

                DatabaseCommand withParameter = c.CreateCommand("CALL qa_a33_param(?)");
                withParameter.Parameters.Add(10);
                await using (RowReader r = await withParameter.ExecuteReaderAsync(Ct))
                {
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(10, r.GetInt32(0));
                    Assert.True(await r.NextResultAsync(Ct));
                    Assert.True(await r.ReadAsync(Ct));
                    Assert.Equal(11, r.GetInt32(0));
                    Assert.False(await r.NextResultAsync(Ct));
                }

                await Run(c, "SET @qa_out = 0");
                DatabaseCommand outCall = c.CreateCommand("CALL qa_a33_out(?)");
                outCall.Parameters.Add(0);
                await using (RowReader r = await outCall.ExecuteReaderAsync(Ct))
                {
                    bool more = true;
                    int last = int.MinValue;
                    while (more)
                    {
                        if (await r.ReadAsync(Ct))
                            last = r.GetInt32(0);
                        more = await r.NextResultAsync(Ct);
                    }

                    Assert.Equal(42, last);
                }

                var syntax = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await c.CreateCommand("SELECT 1; SELECT 2").ExecuteReaderAsync(Ct)
                );
                Assert.Equal(1064, syntax.ErrorNumber);

                await Run(c, "DROP TABLE IF EXISTS qa_a33_t");
                await Run(c, "CREATE TABLE qa_a33_t (id INT PRIMARY KEY)");
                long sum = await c.ExecuteScriptAsync(
                    "INSERT INTO qa_a33_t VALUES (1),(2); INSERT INTO qa_a33_t VALUES (3); DELETE FROM qa_a33_t WHERE id > 1",
                    Ct
                );
                Assert.Equal(2 + 1 + 2, sum);
                await Run(c, "DROP TABLE IF EXISTS qa_a33_t");
            }
            finally
            {
                await Run(c, "DROP PROCEDURE IF EXISTS qa_a33_two");
                await Run(c, "DROP PROCEDURE IF EXISTS qa_a33_param");
                await Run(c, "DROP PROCEDURE IF EXISTS qa_a33_out");
            }
        }
    }

    [Fact]
    public async Task a34_last_insert_id_for_commands_and_batch_statements()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, "DROP TABLE IF EXISTS qa_a34");
            await Run(c, "CREATE TABLE qa_a34 (id INT AUTO_INCREMENT PRIMARY KEY, v INT)");
            try
            {
                await Run(c, "INSERT INTO qa_a34 (v) VALUES (0), (0), (0)");
                DatabaseCommand insert = c.CreateCommand("INSERT INTO qa_a34 (v) VALUES (?)");
                insert.Parameters.Add(5);
                await using (RowReader r = await insert.ExecuteReaderAsync(Ct))
                {
                    Assert.False(await r.ReadAsync(Ct));
                    Assert.Equal(4L, r.LastInsertId);
                    Assert.Equal(1L, r.RecordsAffected);
                }

                DatabaseBatch batch = c.CreateBatch();
                batch.Add("INSERT INTO qa_a34 (v) VALUES (?)").Add(6);
                batch.Add("INSERT INTO qa_a34 (v) VALUES (?)").Add(7);
                await using (RowReader r = await batch.ExecuteReaderAsync(Ct))
                {
                    Assert.False(await r.ReadAsync(Ct));
                    Assert.Equal(5L, r.LastInsertId);
                    Assert.True(await r.NextResultAsync(Ct));
                    Assert.False(await r.ReadAsync(Ct));
                    Assert.Equal(6L, r.LastInsertId);
                }

                Assert.Equal(6L, await Scalar(c, "SELECT MAX(id) FROM qa_a34"));
            }
            finally
            {
                await Run(c, "DROP TABLE IF EXISTS qa_a34");
            }
        }
    }

    [Fact]
    public async Task a35_affected_rows_match_or_change()
    {
        foreach (DatabaseServer server in Servers())
        {
            foreach (bool changed in new[] { false, true })
            {
                MySqlSourceOptions options = Options(server);
                options.UseAffectedRows = changed;
                await using DatabaseConnection c = await Open(options);
                await Run(c, "DROP TABLE IF EXISTS qa_a35");
                await Run(c, "CREATE TABLE qa_a35 (id INT PRIMARY KEY, v INT)");
                try
                {
                    await Run(c, "INSERT INTO qa_a35 VALUES (1, 5)");
                    DatabaseCommand update = c.CreateCommand("UPDATE qa_a35 SET v = ? WHERE id = 1");
                    update.Parameters.Add(5);
                    Assert.Equal(changed ? 0L : 1L, await update.ExecuteAsync(Ct));
                }
                finally
                {
                    await Run(c, "DROP TABLE IF EXISTS qa_a35");
                }
            }
        }
    }

    [Fact]
    public async Task a38_date_time_offset_is_stored_as_utc()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, "DROP TABLE IF EXISTS qa_a38");
            await Run(c, "CREATE TABLE qa_a38 (id INT PRIMARY KEY, d DATETIME, t TIMESTAMP NULL)");
            try
            {
                DatabaseCommand insert = c.CreateCommand("INSERT INTO qa_a38 (id, d, t) VALUES (1, ?, '2026-12-09 03:00:00')");
                insert.Parameters.Add(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(7)));
                await insert.ExecuteAsync(Ct);
                Assert.Equal("2026-12-09 03:00:00", await Text(c, "SELECT DATE_FORMAT(d, '%Y-%m-%d %H:%i:%s') FROM qa_a38"));
                await using RowReader r = await c.CreateCommand("SELECT d, t FROM qa_a38").ExecuteReaderAsync(Ct);
                Assert.True(await r.ReadAsync(Ct));
                Assert.Equal(new DateTimeOffset(2026, 12, 9, 3, 0, 0, TimeSpan.Zero), r.GetDateTimeOffset(0));
                var refused = Assert.Throws<InvalidCastException>(() => r.GetDateTimeOffset(1));
                Assert.Contains("time_zone", refused.Message);
            }
            finally
            {
                await Run(c, "DROP TABLE IF EXISTS qa_a38");
            }
        }
    }

    [Fact]
    public async Task a40_old_and_mariadb_servers_are_refused_before_credentials()
    {
        foreach ((string version, string needle) in new[] { ("5.5.5-10.11.6-MariaDB", "MariaDB"), ("5.7.44", "5.7") })
        {
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var received = new List<byte>();
            Task serve = Task.Run(
                async () =>
                {
                    using System.Net.Sockets.TcpClient client = await listener.AcceptTcpClientAsync(Ct);
                    System.Net.Sockets.NetworkStream stream = client.GetStream();
                    var payload = new List<byte> { 10 };
                    payload.AddRange(System.Text.Encoding.ASCII.GetBytes(version));
                    payload.Add(0);
                    payload.AddRange([1, 0, 0, 0]);
                    payload.AddRange("abcdefgh"u8.ToArray());
                    payload.Add(0);
                    payload.AddRange([0xFF, 0xFF, 33, 2, 0, 0xFF, 0xFF, 21]);
                    payload.AddRange(new byte[10]);
                    payload.AddRange("ijklmnopqrst"u8.ToArray());
                    payload.Add(0);
                    payload.AddRange(System.Text.Encoding.ASCII.GetBytes("caching_sha2_password"));
                    payload.Add(0);
                    var packet = new byte[4 + payload.Count];
                    packet[0] = (byte)payload.Count;
                    packet[1] = (byte)(payload.Count >> 8);
                    payload.CopyTo(packet, 4);
                    await stream.WriteAsync(packet, Ct);
                    var buffer = new byte[4096];
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                    wait.CancelAfter(TimeSpan.FromSeconds(2));
                    try
                    {
                        int n;
                        while ((n = await stream.ReadAsync(buffer, wait.Token)) > 0)
                            received.AddRange(buffer.AsSpan(0, n).ToArray());
                    }
                    catch (OperationCanceledException) { }
                    catch (IOException) { }
                },
                Ct
            );
            var options = new MySqlSourceOptions
            {
                Server = "127.0.0.1",
                Port = port,
                UserId = "u",
                Password = "PwQA40",
                SslMode = MySqlSslMode.None,
                Pooling = false,
            };
            var thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(options));
            Assert.Contains(needle, thrown.Message);
            await serve;
            Assert.Empty(received);
            listener.Stop();
        }
    }

    [Fact]
    public async Task a42_failed_batch_leaves_nothing_and_ddl_marks_the_outcome_unknown()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, "DROP TABLE IF EXISTS qa_a42");
            await Run(c, "DROP TABLE IF EXISTS qa_a42_ddl");
            await Run(c, "CREATE TABLE qa_a42 (id INT PRIMARY KEY)");
            try
            {
                await Run(c, "INSERT INTO qa_a42 VALUES (1)");
                DatabaseBatch plain = c.CreateBatch();
                plain.Add("INSERT INTO qa_a42 VALUES (?)").Add(2);
                plain.Add("INSERT INTO qa_a42 VALUES (?)").Add(1);
                var failure = await Assert.ThrowsAsync<DatabaseServerException>(async () => await plain.ExecuteAsync(Ct));
                Assert.Equal(1, failure.StatementIndex);
                Assert.Equal(0L, await Scalar(c, "SELECT COUNT(*) FROM qa_a42 WHERE id = 2"));

                DatabaseBatch ddl = c.CreateBatch();
                ddl.Add("CREATE TABLE qa_a42_ddl (id INT)");
                ddl.Add("INSERT INTO qa_a42 VALUES (?)").Add(1);
                var mixed = await Assert.ThrowsAnyAsync<DatabaseException>(async () => await ddl.ExecuteAsync(Ct));
                Assert.True(mixed.OutcomeUnknown);
                Assert.False(mixed.IsTransient);
            }
            finally
            {
                await Run(c, "DROP TABLE IF EXISTS qa_a42");
                await Run(c, "DROP TABLE IF EXISTS qa_a42_ddl");
            }
        }
    }

    [Fact]
    public async Task a46_wrapped_batch_reader_disposed_early_commits_or_rolls_back()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, "DROP TABLE IF EXISTS qa_a46");
            await Run(c, "CREATE TABLE qa_a46 (id INT PRIMARY KEY)");
            try
            {
                DatabaseBatch good = c.CreateBatch();
                good.Add("INSERT INTO qa_a46 VALUES (?)").Add(1);
                good.Add("INSERT INTO qa_a46 VALUES (?)").Add(2);
                RowReader goodReader = await good.ExecuteReaderAsync(Ct);
                await goodReader.DisposeAsync();
                Assert.Equal(2L, await Scalar(c, "SELECT COUNT(*) FROM qa_a46"));

                DatabaseBatch bad = c.CreateBatch();
                bad.Add("INSERT INTO qa_a46 VALUES (?)").Add(10);
                bad.Add("INSERT INTO qa_a46 VALUES (?)").Add(1);
                RowReader? badReader = null;
                try
                {
                    badReader = await bad.ExecuteReaderAsync(Ct);
                }
                catch (DatabaseServerException) { }

                if (badReader is not null)
                    await badReader.DisposeAsync();
                Assert.Equal(0L, await Scalar(c, "SELECT COUNT(*) FROM qa_a46 WHERE id = 10"));
                Assert.Equal(2L, await Scalar(c, "SELECT COUNT(*) FROM qa_a46"));
            }
            finally
            {
                await Run(c, "DROP TABLE IF EXISTS qa_a46");
            }
        }
    }

    [Fact]
    public async Task a47_parameter_above_max_allowed_packet_is_refused_before_io()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            long limit = await Scalar(c, "SELECT @@max_allowed_packet");
            DatabaseCommand big = c.CreateCommand("SELECT LENGTH(?)");
            string huge = new('x', checked((int)limit + 1024));
            var thrown = await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                big.Parameters.Add(huge);
                await big.ExecuteReaderAsync(Ct);
            });
            Assert.Contains("max_allowed_packet", thrown.Message);
            Assert.Contains(limit.ToString(CultureInfo.InvariantCulture), thrown.Message);
            Assert.Equal(1L, await Scalar(c, "SELECT 1"));
        }
    }
}
