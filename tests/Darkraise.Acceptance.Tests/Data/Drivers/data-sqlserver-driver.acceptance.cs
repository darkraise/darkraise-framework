using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Testing;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Drivers;

// Acceptance tests of the SQL Server driver spec (docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md), written
// from its Acceptance section by a seat that had not read the plan. A test is named a<n>_...; the server tests read the
// servers file named by DARKRAISE_DATA_SERVERS and run against every SQL Server in it, and skip without one.
[Collection("DataServers")]
public sealed partial class DataSqlserverDriverAcceptance
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static List<DatabaseServer> Servers()
    {
        DatabaseAnnouncement announcement = DatabaseServers.FromEnvironment();
        List<DatabaseServer> servers = [.. announcement.Servers.Where(server => server.Provider == "sqlserver")];
        Assert.SkipUnless(servers.Count > 0, "no SQL Server announced in DARKRAISE_DATA_SERVERS");
        return servers;
    }

    private static SqlServerSourceOptions Options(DatabaseServer server, string? role = null)
    {
        DatabaseRole? login = null;
        if (role is not null)
            login = server.Roles[role];
        return new SqlServerSourceOptions
        {
            DataSource = $"{server.Host},{server.Port}",
            InitialCatalog = role == "admin" ? "master" : server.Database,
            UserId = login?.User ?? server.User,
            Password = login?.Password ?? server.Password,
            RootCertificate = server.Ca,
            Pooling = false,
        };
    }

    private static string ConnectionString(DatabaseServer server, string extra = "") =>
        $"Data Source={server.Host},{server.Port};Initial Catalog={server.Database};User ID={server.User};"
        + $"Password={server.Password};Pooling=false;{extra}";

    private static async Task<DatabaseConnection> Open(SqlServerSourceOptions options)
    {
        await using var source = new SqlServerSource(options);
        return await source.OpenConnectionAsync(Ct);
    }

    private static async Task<DatabaseConnection> OpenString(string text)
    {
        await using var source = new SqlServerSource(text);
        return await source.OpenConnectionAsync(Ct);
    }

    private static async Task<DatabaseConnection> Admin(DatabaseServer server) => await Open(Options(server, "admin"));

    private static async Task Run(DatabaseConnection connection, string sql)
    {
        await connection.CreateCommand(sql).ExecuteAsync(Ct);
    }

    private static async Task<long> Scalar(DatabaseConnection connection, string sql)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct), sql);
        return reader.GetInt64(0);
    }

    private static async Task<string> Text(DatabaseConnection connection, string sql)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct), sql);
        return reader.GetString(0);
    }

    private static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..28];

    private sealed class Capture : ISimpleLogger
    {
        public List<string> Entries { get; } = [];

        public string CategoryName => "acceptance";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (Entries)
                Entries.Add(exception is null ? message : $"{message} {exception}");
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message + " " + string.Join(" ", properties.Select(p => $"{p.Name}={p.Value}")), exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);

        public string All
        {
            get
            {
                lock (Entries)
                    return string.Join("\n", Entries);
            }
        }
    }

    [Fact]
    public async Task a1_options_and_string_connect_and_select_one()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using (DatabaseConnection connection = await Open(Options(server)))
                Assert.Equal(1L, await Scalar(connection, "SELECT 1"));

            await using DatabaseConnection viaString = await OpenString(
                ConnectionString(server, $"Root Certificate={server.Ca}")
            );
            Assert.Equal(1L, await Scalar(viaString, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a2_default_encryption_validates_chain_and_name()
    {
        foreach (DatabaseServer server in Servers())
        {
            string untrusted = ConnectionString(server);
            var chain = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenString(untrusted));
            Assert.Contains("RemoteCertificateChainErrors", chain.Message);

            await using (DatabaseConnection ok = await OpenString(untrusted + $"Root Certificate={server.Ca}"))
                Assert.Equal(1L, await Scalar(ok, "SELECT 1"));

            string byName =
                $"Data Source=localhost,{server.Port};Initial Catalog={server.Database};User ID={server.User};"
                + $"Password={server.Password};Pooling=false;Root Certificate={server.Ca}";
            var mismatch = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenString(byName));
            Assert.Contains("RemoteCertificateNameMismatch", mismatch.Message);
            await using (DatabaseConnection named = await OpenString(byName + ";HostNameInCertificate=127.0.0.1"))
                Assert.Equal(1L, await Scalar(named, "SELECT 1"));

            await using DatabaseConnection trusted = await OpenString(untrusted + "TrustServerCertificate=true");
            Assert.Equal(1L, await Scalar(trusted, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a3_strict_encryption()
    {
        foreach (DatabaseServer server in Servers())
        {
            SqlServerSourceOptions strict = Options(server);
            strict.Encrypt = SqlServerEncrypt.Strict;
            strict.ConnectTimeout = TimeSpan.FromSeconds(8);
            if (server.Version == "2025")
            {
                await using DatabaseConnection connection = await Open(strict);
                Assert.Equal(1L, await Scalar(connection, "SELECT 1"));
            }
            else
            {
                var watch = Stopwatch.StartNew();
                await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(strict));
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8) + TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
            }

            SqlServerSourceOptions both = Options(server);
            both.Encrypt = SqlServerEncrypt.Strict;
            both.TrustServerCertificate = true;
            await Assert.ThrowsAsync<ArgumentException>(async () => await Open(both));
        }
    }

    [Fact]
    public async Task a5_server_certificate_pins_the_server()
    {
        foreach (DatabaseServer server in Servers())
        {
            SqlServerSourceOptions pinned = Options(server);
            pinned.RootCertificate = null;
            pinned.ServerCertificate = server.Certificate;
            await using (DatabaseConnection connection = await Open(pinned))
                Assert.Equal(1L, await Scalar(connection, "SELECT 1"));

            using RSA key = RSA.Create(2048);
            var request = new CertificateRequest("CN=other", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using X509Certificate2 other = request.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddDays(30)
            );
            string path = Path.Combine(Path.GetTempPath(), $"acc-other-{Guid.NewGuid():N}.crt");
            await File.WriteAllTextAsync(path, other.ExportCertificatePem(), Ct);
            try
            {
                pinned.ServerCertificate = path;
                var thrown = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(pinned));
                Assert.Contains("ServerCertificate", thrown.Message);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task a6_no_password_or_parameter_value_reaches_logs_or_messages()
    {
        const string Wrong = "Wr0ng-Secret_9Z";
        const string Value = "param-value-QX7731";
        foreach (DatabaseServer server in Servers())
        {
            var log = new Capture();
            var texts = new List<string>();
            SqlServerSourceOptions options = Options(server);
            options.Logger = log;
            texts.Add(options.ToString());
            texts.Add(SqlServerSourceOptions.Parse(ConnectionString(server, $"Root Certificate={server.Ca}")).ToString());
            await using (DatabaseConnection connection = await Open(options))
            {
                await Run(connection, "CREATE TABLE #t (id int PRIMARY KEY, v nvarchar(50))");
                DatabaseCommand insert = connection.CreateCommand("INSERT INTO #t VALUES (@p0, @p1)");
                insert.Parameters.Add(1);
                insert.Parameters.Add(Value);
                await insert.ExecuteAsync(Ct);
                DatabaseCommand again = connection.CreateCommand("INSERT INTO #t VALUES (@p0, @p1)");
                again.Parameters.Add(1);
                again.Parameters.Add(Value);
                var dup = await Assert.ThrowsAsync<DatabaseServerException>(async () => await again.ExecuteAsync(Ct));
                texts.Add(dup.ToString());
                DatabaseCommand bad = connection.CreateCommand("SELECT CAST(@p0 AS int)");
                bad.Parameters.Add(Value);
                var conv = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                {
                    await using RowReader rows = await bad.ExecuteReaderAsync(Ct);
                    await rows.ReadAsync(Ct);
                });
                texts.Add(conv.ToString());
            }

            SqlServerSourceOptions wrong = Options(server);
            wrong.Password = Wrong;
            wrong.Logger = log;
            var failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(wrong));
            texts.Add(failed.ToString());
            texts.Add(wrong.ToString());
            var parse = Record.Exception(() => SqlServerSourceOptions.Parse($"Data Source=x;Password={Wrong};Bogus Keyword=1"));
            Assert.NotNull(parse);
            texts.Add(parse.ToString());

            string everything = log.All + "\n" + string.Join("\n", texts);
            Assert.DoesNotContain(server.Password, everything);
            Assert.DoesNotContain(Wrong, everything);
            Assert.DoesNotContain(Value, everything);
        }
    }

    [Fact]
    public async Task a7_login_failures_carry_the_server_error()
    {
        foreach (DatabaseServer server in Servers())
        {
            SqlServerSourceOptions wrong = Options(server);
            wrong.Password = "definitely-wrong-1";
            var badPassword = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(wrong));
            var inner = Assert.IsType<DatabaseServerException>(badPassword.InnerException);
            Assert.Equal(18456, inner.ErrorNumber);
            Assert.False(inner.IsTransient);
            Assert.False(badPassword.IsTransient);

            SqlServerSourceOptions catalog = Options(server);
            catalog.InitialCatalog = "no_such_db_" + Guid.NewGuid().ToString("N")[..8];
            var unknown = await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await Open(catalog));
            Assert.Equal(4060, Assert.IsType<DatabaseServerException>(unknown.InnerException).ErrorNumber);
        }
    }
}

public sealed partial class DataSqlserverDriverAcceptance
{
    private static async Task<bool> TryAllowSnapshot(DatabaseConnection admin, DatabaseServer server)
    {
        try
        {
            await Run(admin, $"ALTER DATABASE [{server.Database}] SET ALLOW_SNAPSHOT_ISOLATION ON");
            return true;
        }
        catch (DatabaseServerException thrown) when (thrown.ErrorNumber == 5011)
        {
            return await Scalar(admin, $"SELECT snapshot_isolation_state FROM sys.databases WHERE name = '{server.Database}'")
                == 1;
        }
    }

    private static async Task<long> Count(DatabaseConnection connection, string table) =>
        await Scalar(connection, $"SELECT COUNT(*) FROM dbo.{table}");

    [Fact]
    public async Task a11_server_errors_carry_number_and_sqlstate()
    {
        foreach (DatabaseServer server in Servers())
        {
            string a = Unique("acc11a"),
                b = Unique("acc11b");
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, $"CREATE TABLE dbo.{a} (id int PRIMARY KEY, v int); INSERT dbo.{a} VALUES (1, 0)");
            await Run(c, $"CREATE TABLE dbo.{b} (id int PRIMARY KEY, v int); INSERT dbo.{b} VALUES (1, 0)");
            try
            {
                var dup = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await Run(c, $"INSERT dbo.{a} VALUES (1, 5)")
                );
                Assert.Equal(2627, dup.ErrorNumber);
                Assert.Equal("23000", dup.SqlState);

                await using DatabaseConnection other = await Open(Options(server));
                await using DatabaseTransaction otherTx = await other.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
                await Run(other, "SET DEADLOCK_PRIORITY HIGH");
                await Run(other, $"UPDATE dbo.{b} SET v = v + 1 WHERE id = 1");
                await using DatabaseConnection victim = await Open(Options(server));
                await Run(victim, "SET DEADLOCK_PRIORITY LOW");
                await using DatabaseTransaction victimTx = await victim.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
                Task<long> victimWork = victim
                    .CreateCommand(
                        $"UPDATE dbo.{a} SET v = v + 1 WHERE id = 1; WAITFOR DELAY '00:00:02'; UPDATE dbo.{b} SET v = v + 1 WHERE id = 1"
                    )
                    .ExecuteAsync(Ct)
                    .AsTask();
                await Task.Delay(1000, Ct);
                Task<long> otherWork = other
                    .CreateCommand($"UPDATE dbo.{a} SET v = v + 1 WHERE id = 1")
                    .ExecuteAsync(Ct)
                    .AsTask();
                var deadlock = await Assert.ThrowsAsync<DatabaseServerException>(async () => await victimWork);
                Assert.Equal(1205, deadlock.ErrorNumber);
                Assert.Equal("40001", deadlock.SqlState);
                Assert.True(deadlock.IsTransient);
                await otherWork;
                await otherTx.RollbackAsync(Ct);
            }
            finally
            {
                await Run(c, $"DROP TABLE dbo.{a}; DROP TABLE dbo.{b}");
            }
        }
    }

    [Fact]
    public async Task a11_snapshot_update_conflict_is_3960()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection admin = await Admin(server);
            long wasOn = await Scalar(
                admin,
                $"SELECT snapshot_isolation_state FROM sys.databases WHERE name = '{server.Database}'"
            );
            bool allowed = await TryAllowSnapshot(admin, server);
            Assert.SkipUnless(allowed, "the admin login of the servers file cannot ALTER DATABASE (5011)");
            string t = Unique("acc11s");
            await using DatabaseConnection one = await Open(Options(server));
            await using DatabaseConnection two = await Open(Options(server));
            await Run(one, $"CREATE TABLE dbo.{t} (id int PRIMARY KEY, v int); INSERT dbo.{t} VALUES (1, 0)");
            try
            {
                await using DatabaseTransaction tx = await one.BeginTransactionAsync(IsolationLevel.Snapshot, Ct);
                Assert.Equal(0L, await Scalar(one, $"SELECT v FROM dbo.{t} WHERE id = 1"));
                await Run(two, $"UPDATE dbo.{t} SET v = 7 WHERE id = 1");
                var conflict = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await Run(one, $"UPDATE dbo.{t} SET v = 9 WHERE id = 1")
                );
                Assert.Equal(3960, conflict.ErrorNumber);
                Assert.Equal("40001", conflict.SqlState);
                Assert.True(conflict.IsTransient);
                await Assert.ThrowsAsync<InvalidOperationException>(async () => await Run(one, "SELECT 1"));
                await Assert.ThrowsAsync<DatabaseException>(async () => await tx.CommitAsync(Ct));
            }
            finally
            {
                await Drop(one, t);
                if (wasOn == 0)
                    await Run(admin, $"ALTER DATABASE [{server.Database}] SET ALLOW_SNAPSHOT_ISOLATION OFF");
            }
        }
    }

    [Fact]
    public async Task a12_error_text_follows_include_error_detail()
    {
        foreach (DatabaseServer server in Servers())
        {
            const string Key = "key-value-7731-xq";
            string t = Unique("acc12");
            SqlServerSourceOptions quiet = Options(server);
            await using DatabaseConnection c = await Open(quiet);
            await Run(c, $"CREATE TABLE dbo.{t} (k nvarchar(50) PRIMARY KEY)");
            try
            {
                async Task Insert(DatabaseConnection connection)
                {
                    DatabaseCommand command = connection.CreateCommand($"INSERT dbo.{t} VALUES (@p0)");
                    command.Parameters.Add(Key);
                    await command.ExecuteAsync(Ct);
                }

                await Insert(c);
                var dup = await Assert.ThrowsAsync<DatabaseServerException>(async () => await Insert(c));
                Assert.Equal(2627, dup.ErrorNumber);
                Assert.Null(dup.MessageText);
                Assert.DoesNotContain(Key, dup.Message);
                Assert.Contains("2627", dup.Message);
                Assert.Contains("23000", dup.Message);

                string missing = Unique("acc12missing");
                var invalid = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await Run(c, $"SELECT * FROM dbo.{missing}")
                );
                Assert.Equal(208, invalid.ErrorNumber);
                Assert.NotNull(invalid.MessageText);
                Assert.Contains(missing, invalid.MessageText);

                SqlServerSourceOptions loud = Options(server);
                loud.IncludeErrorDetail = true;
                await using DatabaseConnection d = await Open(loud);
                var detailed = await Assert.ThrowsAsync<DatabaseServerException>(async () => await Insert(d));
                Assert.Equal(2627, detailed.ErrorNumber);
                Assert.NotNull(detailed.MessageText);
                Assert.Contains("duplicate key", detailed.MessageText, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                await Run(c, $"DROP TABLE dbo.{t}");
            }
        }
    }

    [Fact]
    public async Task a13_every_kind_round_trips_and_getters_widen()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc13");
            await using DatabaseConnection c = await Open(Options(server));
            await Run(
                c,
                $"CREATE TABLE dbo.{t} (id int PRIMARY KEY, b bit NULL, i16 smallint NULL, i32 int NULL, i64 bigint NULL, r real NULL, f float NULL, "
                    + "d decimal(29,6) NULL, s nvarchar(100) NULL, bin varbinary(100) NULL, g uniqueidentifier NULL, dt date NULL, tm time(7) NULL, "
                    + "dt2 datetime2(7) NULL, dto datetimeoffset(7) NULL, ts time(7) NULL)"
            );
            try
            {
                var guid = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
                var when = new DateTime(2026, 12, 13, 14, 15, 16, DateTimeKind.Unspecified).AddTicks(1234567);
                var offset = new DateTimeOffset(2026, 12, 13, 14, 15, 16, TimeSpan.FromHours(-5)).AddTicks(7654321);
                DatabaseCommand insert = c.CreateCommand(
                    $"INSERT dbo.{t} VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15)"
                );
                ParameterWriter p = insert.Parameters;
                p.Add(1);
                p.Add(true);
                p.Add((short)-1234);
                p.Add(-123456789);
                p.Add(-1234567890123L);
                p.Add(1.5f);
                p.Add(-2.25e100);
                p.Add(12345.678901m);
                p.Add("héllo ✓ 日本");
                p.Add(new byte[] { 0, 1, 2, 255 });
                p.Add(guid);
                p.Add(new DateOnly(2026, 12, 13));
                p.Add(new TimeOnly(13, 14, 15).Add(TimeSpan.FromTicks(1234567)));
                p.Add(when);
                p.Add(offset);
                p.Add(new TimeSpan(5, 4, 3).Add(TimeSpan.FromTicks(7654321)));
                await insert.ExecuteAsync(Ct);

                DatabaseCommand nulls = c.CreateCommand(
                    $"INSERT dbo.{t} VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15)"
                );
                nulls.Parameters.Add(2);
                foreach (
                    ScalarKind kind in new[]
                    {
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
                        ScalarKind.DateTime,
                        ScalarKind.DateTimeOffset,
                        ScalarKind.TimeSpan,
                    }
                )
                    nulls.Parameters.AddNull(kind);
                await nulls.ExecuteAsync(Ct);

                async Task Check(RowReader reader)
                {
                    Assert.True(await reader.ReadAsync(Ct));
                    Assert.True(reader.GetBoolean(1));
                    Assert.Equal((short)-1234, reader.GetInt16(2));
                    Assert.Equal(-123456789, reader.GetInt32(3));
                    Assert.Equal(-1234567890123L, reader.GetInt64(4));
                    Assert.Equal(1.5f, reader.GetSingle(5));
                    Assert.Equal(-2.25e100, reader.GetDouble(6));
                    Assert.Equal(12345.678901m, reader.GetDecimal(7));
                    Assert.Equal("héllo ✓ 日本", reader.GetString(8));
                    Assert.Equal(new byte[] { 0, 1, 2, 255 }, reader.GetBytes(9));
                    Assert.Equal(guid, reader.GetGuid(10));
                    Assert.Equal(new DateOnly(2026, 12, 13), reader.GetDateOnly(11));
                    Assert.Equal(new TimeOnly(13, 14, 15).Add(TimeSpan.FromTicks(1234567)), reader.GetTimeOnly(12));
                    Assert.Equal(when, reader.GetDateTime(13));
                    Assert.Equal(DateTimeKind.Unspecified, reader.GetDateTime(13).Kind);
                    Assert.Equal(offset, reader.GetDateTimeOffset(14));
                    Assert.Equal(offset.Offset, reader.GetDateTimeOffset(14).Offset);
                    Assert.Equal(new TimeSpan(5, 4, 3).Add(TimeSpan.FromTicks(7654321)), reader.GetTimeSpan(15));
                    Assert.Equal(1L, reader.GetInt64(2) == -1234 ? 1L : 0L);
                    Assert.True(await reader.ReadAsync(Ct));
                    for (int ordinal = 1; ordinal < 16; ordinal++)
                        Assert.True(reader.IsNull(ordinal), $"column {ordinal}");
                    Assert.False(await reader.ReadAsync(Ct));
                }

                await using (RowReader plain = await c.CreateCommand($"SELECT * FROM dbo.{t} ORDER BY id").ExecuteReaderAsync(Ct))
                    await Check(plain);
                DatabaseCommand parameterized = c.CreateCommand($"SELECT * FROM dbo.{t} WHERE id < @p0 ORDER BY id");
                parameterized.Parameters.Add(100);
                await using (RowReader withParameter = await parameterized.ExecuteReaderAsync(Ct))
                    await Check(withParameter);

                await using RowReader widen = await c.CreateCommand(
                        "SELECT CAST(7 AS tinyint) AS t8, CAST(-7 AS smallint) AS s16, CAST(12 AS int) AS i, CAST(1.5 AS real) AS r, "
                            + "CAST(12.34 AS money) AS m, CAST(5.67 AS smallmoney) AS sm, CAST(9.5 AS numeric(10,2)) AS n, CAST('x' AS nchar(2)) AS nc, "
                            + "CAST('y' AS varchar(5)) AS vc, CAST('z' AS char(3)) AS ch, CAST(0x0102 AS binary(4)) AS bn, "
                            + "CAST('2026-12-13 10:20:30' AS datetime) AS d1, CAST('2026-12-13 10:20:00' AS smalldatetime) AS d2, CAST('2026-12-13' AS date) AS d3"
                    )
                    .ExecuteReaderAsync(Ct);
                Assert.True(await widen.ReadAsync(Ct));
                Assert.Equal((short)7, widen.GetInt16(0));
                Assert.Equal(7, widen.GetInt32(0));
                Assert.Equal(7L, widen.GetInt64(0));
                Assert.Equal(-7, widen.GetInt32(1));
                Assert.Equal(12L, widen.GetInt64(2));
                Assert.Equal(1.5, widen.GetDouble(3));
                Assert.Equal(12.34m, widen.GetDecimal(4));
                Assert.Equal(5.67m, widen.GetDecimal(5));
                Assert.Equal(9.5m, widen.GetDecimal(6));
                Assert.StartsWith("x", widen.GetString(7));
                Assert.Equal("y", widen.GetString(8));
                Assert.StartsWith("z", widen.GetString(9));
                Assert.Equal(new byte[] { 1, 2, 0, 0 }, widen.GetBytes(10));
                Assert.Equal(new DateTime(2026, 12, 13, 10, 20, 30), widen.GetDateTime(11));
                Assert.Equal(new DateTime(2026, 12, 13, 10, 20, 0), widen.GetDateTime(12));
                Assert.Equal(new DateTime(2026, 12, 13), widen.GetDateTime(13));
                await widen.DisposeAsync();

                await using RowReader version = await c.CreateCommand("SELECT CAST(@@DBTS AS timestamp) AS ts")
                    .ExecuteReaderAsync(Ct);
                Assert.True(await version.ReadAsync(Ct));
                Assert.Equal(8, version.GetBytes(0).Length);
                await version.DisposeAsync();

                string n = Unique("acc13n");
                await Run(
                    c,
                    $"CREATE TABLE dbo.{n} (a int NULL, b datetime2 NULL, c uniqueidentifier NULL, d nvarchar(10) NULL)"
                );
                DatabaseCommand untyped = c.CreateCommand($"INSERT dbo.{n} VALUES (@p0, @p1, @p2, @p3)");
                for (int i = 0; i < 4; i++)
                    untyped.Parameters.AddNull();
                await untyped.ExecuteAsync(Ct);
                Assert.Equal(
                    1L,
                    await Scalar(c, $"SELECT COUNT(*) FROM dbo.{n} WHERE a IS NULL AND b IS NULL AND c IS NULL AND d IS NULL")
                );
                await Run(c, $"DROP TABLE dbo.{n}");
            }
            finally
            {
                await Run(c, $"DROP TABLE dbo.{t}");
            }
        }
    }

    [Fact]
    public async Task a14_wrong_getters_and_bad_parameters_are_refused()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await using (
                RowReader reader = await c.CreateCommand(
                        "SELECT CAST(1 AS int) AS colint, CAST(NULL AS int) AS colnull, CAST('99999999999999999999999999999999999999' AS decimal(38,0)) AS colbig"
                    )
                    .ExecuteReaderAsync(Ct)
            )
            {
                Assert.True(await reader.ReadAsync(Ct));
                var kind = Assert.Throws<InvalidCastException>(() => reader.GetString(0));
                Assert.Contains("colint", kind.Message);
                Assert.Contains("server type int", kind.Message, StringComparison.Ordinal);
                var nullGetter = Assert.Throws<InvalidCastException>(() => reader.GetInt32(1));
                Assert.Contains("colnull", nullGetter.Message);
                Assert.Contains("(int)", nullGetter.Message, StringComparison.Ordinal);
                var big = Assert.Throws<InvalidCastException>(() => reader.GetDecimal(2));
                Assert.Contains("colbig", big.Message);
                Assert.Contains("decimal", big.Message, StringComparison.Ordinal);
            }

            string t = Unique("acc14");
            await Run(c, $"CREATE TABLE dbo.{t} (b varbinary(10) NULL)");
            try
            {
                DatabaseCommand insert = c.CreateCommand($"INSERT dbo.{t} VALUES (@p0)");
                insert.Parameters.AddNull();
                var typed = await Assert.ThrowsAsync<DatabaseServerException>(async () => await insert.ExecuteAsync(Ct));
                Assert.Equal(257, typed.ErrorNumber);
            }
            finally
            {
                await Run(c, $"DROP TABLE dbo.{t}");
            }

            await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                DatabaseCommand local = c.CreateCommand("SELECT @p0");
                local.Parameters.Add(DateTime.SpecifyKind(new DateTime(2026, 1, 1), DateTimeKind.Local));
                await local.ExecuteReaderAsync(Ct);
            });
            await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                DatabaseCommand span = c.CreateCommand("SELECT @p0");
                span.Parameters.Add(TimeSpan.FromDays(1));
                await span.ExecuteReaderAsync(Ct);
            });
            await Assert.ThrowsAsync<NotSupportedException>(async () =>
            {
                DatabaseCommand array = c.CreateCommand("SELECT @p0");
                array.Parameters.AddArray<int>([1, 2]);
                await array.ExecuteReaderAsync(Ct);
            });
            Assert.Equal(1L, await Scalar(c, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a15_large_values_and_collations_round_trip()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc15");
            await using DatabaseConnection c = await Open(Options(server));
            await Run(
                c,
                $"CREATE TABLE dbo.{t} (id int PRIMARY KEY, n nvarchar(max), b varbinary(max), u varchar(100) COLLATE Latin1_General_100_CI_AS_SC_UTF8, "
                    + "w varchar(100) COLLATE Latin1_General_CI_AS, s varchar(100) COLLATE SQL_Latin1_General_CP437_CI_AS, j varchar(100) COLLATE Japanese_CI_AS)"
            );
            try
            {
                string big = new string('x', 5 * 1024 * 1024 - 1) + "✓日";
                big = big[..(10 * 1024 * 1024 / 2)];
                string bigText = string.Concat(
                    Enumerable
                        .Range(0, 10 * 1024 * 1024 / 2 / 8)
                        .Select(i => "日abcéz" + (i % 100).ToString("00", CultureInfo.InvariantCulture))
                );
                bigText = bigText[..(10 * 1024 * 1024 / 2)];
                byte[] bytes = new byte[10 * 1024 * 1024];
                new Random(42).NextBytes(bytes);
                DatabaseCommand insert = c.CreateCommand($"INSERT dbo.{t} VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6)");
                insert.Parameters.Add(1);
                insert.Parameters.Add(bigText);
                insert.Parameters.Add(bytes);
                insert.Parameters.Add("utf8 日本 é ✓");
                insert.Parameters.Add("café €");
                insert.Parameters.Add("café ü");
                insert.Parameters.Add("日本語テスト");
                await insert.ExecuteAsync(Ct);
                await using RowReader reader = await c.CreateCommand($"SELECT n, b, u, w, s, j FROM dbo.{t}")
                    .ExecuteReaderAsync(Ct);
                Assert.True(await reader.ReadAsync(Ct));
                Assert.Equal(bigText, reader.GetString(0));
                Assert.Equal(bytes, reader.GetBytes(1));
                Assert.Equal("utf8 日本 é ✓", reader.GetString(2));
                Assert.Equal("café €", reader.GetString(3));
                Assert.Equal("café ü", reader.GetString(4));
                Assert.Equal("日本語テスト", reader.GetString(5));
                await reader.DisposeAsync();

                if (server.Version == "2025")
                {
                    Assert.Equal("{\"a\":1}", (await Text(c, "SELECT CAST(N'{\"a\":1}' AS json)")).Replace(" ", ""));
                }
            }
            finally
            {
                await Run(c, $"DROP TABLE dbo.{t}");
            }
        }
    }
}

public sealed partial class DataSqlserverDriverAcceptance
{
    private static async Task CreateKeyed(DatabaseConnection c, string table) =>
        await Run(c, $"CREATE TABLE dbo.{table} (id int PRIMARY KEY)");

    private static async Task Drop(DatabaseConnection c, string table) =>
        await Run(c, $"IF OBJECT_ID('dbo.{table}') IS NOT NULL DROP TABLE dbo.{table}");

    private static DatabaseBatch ThreeInserts(DatabaseConnection c, string table, int second)
    {
        DatabaseBatch batch = c.CreateBatch();
        foreach (int id in new[] { 1, second, 3 })
            batch.Add($"INSERT dbo.{table} VALUES (@p0)").Add(id);
        return batch;
    }

    [Fact]
    public async Task a17_failed_batch_statement_commits_nothing_outside_a_transaction()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc17");
            await using DatabaseConnection c = await Open(Options(server));
            await CreateKeyed(c, t);
            try
            {
                var failed = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await ThreeInserts(c, t, 1).ExecuteAsync(Ct)
                );
                Assert.Equal(2627, failed.ErrorNumber);
                Assert.Equal(1, failed.StatementIndex);
                Assert.Equal(0L, await Count(c, t));

                await using DatabaseTransaction tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
                var inside = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await ThreeInserts(c, t, 1).ExecuteAsync(Ct)
                );
                Assert.Equal(1, inside.StatementIndex);
                Assert.Equal(2L, await Count(c, t));
                Assert.Equal(1L, await Scalar(c, $"SELECT COUNT(*) FROM dbo.{t} WHERE id = 3"));
                await tx.RollbackAsync(Ct);
                Assert.Equal(0L, await Count(c, t));
            }
            finally
            {
                await Drop(c, t);
            }
        }
    }

    private static async Task<DatabaseServerException> VictimBatch(
        DatabaseServer server,
        DatabaseConnection victim,
        string a,
        string b,
        string r
    )
    {
        await using DatabaseConnection other = await Open(Options(server));
        await using DatabaseTransaction otherTx = await other.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
        await Run(other, "SET DEADLOCK_PRIORITY HIGH");
        await Run(other, $"UPDATE dbo.{b} SET v = v + 1 WHERE id = 1");
        DatabaseBatch batch = victim.CreateBatch();
        batch.Add($"INSERT dbo.{r} VALUES (@p0)").Add(1);
        batch.Add(
            $"UPDATE dbo.{a} SET v = v + 1 WHERE id = 1; WAITFOR DELAY '00:00:02'; UPDATE dbo.{b} SET v = v + 1 WHERE id = 1"
        );
        batch.Add($"INSERT dbo.{r} VALUES (@p0)").Add(3);
        Task<long> work = batch.ExecuteAsync(Ct).AsTask();
        await Task.Delay(1000, Ct);
        Task<long> blocked = other.CreateCommand($"UPDATE dbo.{a} SET v = v + 1 WHERE id = 1").ExecuteAsync(Ct).AsTask();
        var error = await Assert.ThrowsAsync<DatabaseServerException>(async () => await work);
        await blocked;
        await otherTx.RollbackAsync(Ct);
        return error;
    }

    [Fact]
    public async Task a18_deadlock_victim_batch_rolls_back_everything()
    {
        foreach (DatabaseServer server in Servers())
        {
            string a = Unique("acc18a"),
                b = Unique("acc18b"),
                r = Unique("acc18r");
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, $"CREATE TABLE dbo.{a} (id int PRIMARY KEY, v int); INSERT dbo.{a} VALUES (1, 0)");
            await Run(c, $"CREATE TABLE dbo.{b} (id int PRIMARY KEY, v int); INSERT dbo.{b} VALUES (1, 0)");
            await CreateKeyed(c, r);
            try
            {
                await using DatabaseConnection victim = await Open(Options(server));
                await Run(victim, "SET DEADLOCK_PRIORITY LOW");
                var outside = await VictimBatch(server, victim, a, b, r);
                Assert.Equal(1205, outside.ErrorNumber);
                Assert.Equal(0L, await Count(c, r));

                await using DatabaseTransaction tx = await victim.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
                var inside = await VictimBatch(server, victim, a, b, r);
                Assert.Equal(1205, inside.ErrorNumber);
                var next = await Assert.ThrowsAsync<InvalidOperationException>(async () => await Run(victim, "SELECT 1"));
                Assert.Contains("rolled back by the server", next.Message, StringComparison.Ordinal);
                var commit = await Assert.ThrowsAsync<DatabaseException>(async () => await tx.CommitAsync(Ct));
                Assert.False(commit.OutcomeUnknown);
                Assert.Equal(0L, await Count(c, r));
            }
            finally
            {
                await Drop(c, a);
                await Drop(c, b);
                await Drop(c, r);
            }
        }
    }

    [Fact]
    public async Task a19_raw_transaction_statements_are_detected()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc19");
            await using DatabaseConnection c = await Open(Options(server));
            await CreateKeyed(c, t);
            await using DatabaseConnection check = await Open(Options(server));
            try
            {
                DatabaseTransaction tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
                await Run(c, $"INSERT dbo.{t} VALUES (1)");
                await Run(c, "COMMIT");
                var next = await Assert.ThrowsAsync<InvalidOperationException>(async () => await Run(c, "SELECT 1"));
                Assert.Contains("committed by the caller", next.Message, StringComparison.Ordinal);
                Assert.Matches(@"statement \d+", next.Message);
                var commit = await Assert.ThrowsAsync<DatabaseException>(async () => await tx.CommitAsync(Ct));
                Assert.True(commit.OutcomeUnknown);
                Assert.False(commit.IsTransient);
                await tx.DisposeAsync();
                await Run(check, $"DELETE dbo.{t}");
            }
            finally
            {
                await Drop(check, t);
            }
        }
    }

    [Fact]
    public async Task a19_nested_begin_transaction_makes_commit_fail_and_nothing_commits()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc19b");
            await using DatabaseConnection c = await Open(Options(server));
            await CreateKeyed(c, t);
            await using DatabaseConnection check = await Open(Options(server));
            try
            {
                await using (DatabaseTransaction tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct))
                {
                    await Run(c, $"INSERT dbo.{t} VALUES (1)");
                    await Run(c, "BEGIN TRANSACTION");
                    var commit = await Assert.ThrowsAsync<DatabaseException>(async () => await tx.CommitAsync(Ct));
                    Assert.Contains("nothing", commit.Message, StringComparison.OrdinalIgnoreCase);
                }

                Assert.Equal(0L, await Count(check, t));

                await Run(c, "BEGIN TRANSACTION");
                await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct)
                );
                DatabaseBatch batch = c.CreateBatch();
                batch.Add($"INSERT dbo.{t} VALUES (@p0)").Add(5);
                batch.Add($"INSERT dbo.{t} VALUES (@p0)").Add(6);
                await batch.ExecuteAsync(Ct);
                await Run(c, "ROLLBACK");
            }
            finally
            {
                await Drop(check, t);
            }
        }
    }

    [Fact]
    public async Task a35_connection_string_parsing()
    {
        foreach (
            string text in new[]
            {
                "Data Source=h,1433;Bogus Keyword=1",
                "Data Source=h,1433;Failover Partner=x",
                "Data Source=h,1433;AttachDBFilename=x.mdf",
                "Data Source=h,1433;MultipleActiveResultSets=true",
                "Data Source=h,1433;Authentication=ActiveDirectoryIntegrated",
                "Data Source=h\\inst",
                "Data Source=np:h",
            }
        )
        {
            var thrown = Assert.Throws<ArgumentException>(() => SqlServerSourceOptions.Parse(text));
            Assert.NotEmpty(thrown.Message);
        }

        Assert.Contains(
            "BogusKeyword",
            Assert
                .Throws<ArgumentException>(() => SqlServerSourceOptions.Parse("Data Source=h,1;Bogus Keyword=1"))
                .Message.Replace(" ", ""),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(
            "FailoverPartner",
            Assert
                .Throws<ArgumentException>(() => SqlServerSourceOptions.Parse("Data Source=h,1;Failover Partner=x"))
                .Message.Replace(" ", ""),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(
            "AttachDBFilename",
            Assert
                .Throws<ArgumentException>(() => SqlServerSourceOptions.Parse("Data Source=h,1;AttachDBFilename=x"))
                .Message.Replace(" ", ""),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(
            "MultipleActiveResultSets",
            Assert
                .Throws<ArgumentException>(() => SqlServerSourceOptions.Parse("Data Source=h,1;MultipleActiveResultSets=true"))
                .Message.Replace(" ", ""),
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains(
            "np:",
            Assert.Throws<ArgumentException>(() => SqlServerSourceOptions.Parse("Data Source=np:h")).Message.Replace(" ", ""),
            StringComparison.OrdinalIgnoreCase
        );

        var secret = Assert.Throws<ArgumentException>(() =>
            SqlServerSourceOptions.Parse("Data Source=h,1;Password=Sup3rSecret!;Bogus=1")
        );
        Assert.DoesNotContain("Sup3rSecret", secret.ToString());

        SqlServerSourceOptions quoted = SqlServerSourceOptions.Parse("Data Source=h,1;User ID=u;Password='a;b''c'");
        Assert.Equal("a;b'c", quoted.Password);
        SqlServerSourceOptions doubleQuoted = SqlServerSourceOptions.Parse("Data Source=h,1;User ID=u;Password=\"a;b'c\"");
        Assert.Equal("a;b'c", doubleQuoted.Password);

        SqlServerSourceOptions canonical = SqlServerSourceOptions.Parse("Data Source=h,1;Initial Catalog=d;User ID=u;Password=p");
        SqlServerSourceOptions aliased = SqlServerSourceOptions.Parse("Server=h,1;Database=d;UID=u;PWD=p");
        SqlServerSourceOptions joined = SqlServerSourceOptions.Parse("DataSource=h,1;Initial Catalog=d;User ID=u;Password=p");
        foreach (SqlServerSourceOptions other in new[] { aliased, joined })
        {
            Assert.Equal(canonical.DataSource, other.DataSource);
            Assert.Equal(canonical.InitialCatalog, other.InitialCatalog);
            Assert.Equal(canonical.UserId, other.UserId);
            Assert.Equal(canonical.Password, other.Password);
        }

        SqlServerSourceOptions trusted = SqlServerSourceOptions.Parse("Data Source=h,1;Trusted_Connection=true");
        Assert.True(trusted.IntegratedSecurity);
        Assert.Throws<ArgumentException>(() =>
            SqlServerSourceOptions.Parse("Data Source=h,1;Integrated Security=true;User ID=u")
        );
    }

    [Fact]
    public async Task a39_parameter_count_limit()
    {
        foreach (DatabaseServer server in Servers())
        {
            int written = 0;
            SqlServerSourceOptions observed = Options(server);
            observed.WriteObserver = _ => Interlocked.Increment(ref written);
            await using DatabaseConnection c = await Open(observed);
            static DatabaseCommand Build(DatabaseConnection connection, int count)
            {
                string list = string.Join(",", Enumerable.Range(0, count).Select(i => $"@p{i}"));
                DatabaseCommand command = connection.CreateCommand($"SELECT COUNT(*) FROM (SELECT 1 AS x) a WHERE x IN ({list})");
                for (int i = 0; i < count; i++)
                    command.Parameters.Add(i);
                return command;
            }

            DatabaseCommand tooMany = Build(c, 2099);
            int before = Volatile.Read(ref written);
            var limit = await Assert.ThrowsAsync<ArgumentException>(async () => await tooMany.ExecuteReaderAsync(Ct));
            Assert.Contains("2,098", limit.Message, StringComparison.Ordinal);
            Assert.Equal(before, Volatile.Read(ref written));
            await using RowReader reader = await Build(c, 2098).ExecuteReaderAsync(Ct);
            Assert.True(await reader.ReadAsync(Ct));
            Assert.Equal(1L, reader.GetInt64(0) == 1 || reader.GetInt32(0) == 1 ? 1L : 0L);
        }
    }

    [Fact]
    public async Task a40_parameterized_scope_rules()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            DatabaseCommand create = c.CreateCommand("CREATE TABLE #acc40 (id int); SELECT @p0");
            create.Parameters.Add(1);
            await using (RowReader reader = await create.ExecuteReaderAsync(Ct))
                Assert.True(await reader.ReadAsync(Ct));
            var gone = await Assert.ThrowsAsync<DatabaseServerException>(async () => await Run(c, "SELECT * FROM #acc40"));
            Assert.Equal(208, gone.ErrorNumber);

            await using DatabaseConnection d = await Open(Options(server));
            DatabaseCommand begin = d.CreateCommand("BEGIN TRANSACTION; SELECT @p0");
            begin.Parameters.Add(1);
            var thrown = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
            {
                await using RowReader rows = await begin.ExecuteReaderAsync(Ct);
                while (await rows.ReadAsync(Ct)) { }
                while (await rows.NextResultAsync(Ct)) { }
            });
            Assert.Equal(266, thrown.ErrorNumber);
        }
    }

    [Fact]
    public async Task a42_results_of_a_batch()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc42");
            await using DatabaseConnection c = await Open(Options(server));
            await Run(c, $"CREATE TABLE dbo.{t} (id int IDENTITY PRIMARY KEY, v int); INSERT dbo.{t} (v) VALUES (1), (1)");
            try
            {
                await using (DatabaseTransaction tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct))
                {
                    DatabaseBatch batch = c.CreateBatch();
                    batch.Add("SAVE TRANSACTION s");
                    batch.Add($"UPDATE dbo.{t} SET v = 2 WHERE v = 1");
                    batch.Add($"SELECT id FROM dbo.{t} ORDER BY id");
                    await using RowReader reader = await batch.ExecuteReaderAsync(Ct);
                    Assert.Equal(0, reader.FieldCount);
                    Assert.Equal(-1L, reader.RecordsAffected);
                    Assert.True(await reader.NextResultAsync(Ct));
                    Assert.Equal(0, reader.FieldCount);
                    Assert.Equal(2L, reader.RecordsAffected);
                    Assert.True(await reader.NextResultAsync(Ct));
                    Assert.Equal(1, reader.FieldCount);
                    Assert.True(await reader.ReadAsync(Ct));
                    Assert.True(await reader.ReadAsync(Ct));
                    Assert.False(await reader.ReadAsync(Ct));
                    Assert.False(await reader.NextResultAsync(Ct));
                    await reader.DisposeAsync();
                    await tx.RollbackAsync(Ct);
                }

                await using (
                    RowReader single = await c.CreateCommand($"SET NOCOUNT OFF; UPDATE dbo.{t} SET v = 3").ExecuteReaderAsync(Ct)
                )
                {
                    Assert.Equal(0, single.FieldCount);
                    Assert.Equal(2L, single.RecordsAffected);
                    Assert.False(await single.NextResultAsync(Ct));
                }

                string sql =
                    $"DECLARE @t TABLE (id int); INSERT dbo.{t} (v) OUTPUT INSERTED.id INTO @t VALUES (9); SELECT id FROM @t";
                await using (RowReader alone = await c.CreateCommand(sql).ExecuteReaderAsync(Ct))
                {
                    Assert.Equal(1, alone.FieldCount);
                    Assert.True(await alone.ReadAsync(Ct));
                    Assert.Equal(1L, alone.RecordsAffected);
                    Assert.False(await alone.ReadAsync(Ct));
                    Assert.False(await alone.NextResultAsync(Ct));
                }

                DatabaseBatch one = c.CreateBatch();
                one.Add(sql);
                await using (RowReader inBatch = await one.ExecuteReaderAsync(Ct))
                {
                    Assert.Equal(1, inBatch.FieldCount);
                    Assert.True(await inBatch.ReadAsync(Ct));
                    Assert.Equal(1L, inBatch.RecordsAffected);
                    Assert.False(await inBatch.NextResultAsync(Ct));
                }

                await using RowReader two = await c.CreateCommand("SELECT 1; SELECT 2").ExecuteReaderAsync(Ct);
                Assert.True(await two.ReadAsync(Ct));
                Assert.True(await two.NextResultAsync(Ct));
                Assert.True(await two.ReadAsync(Ct));
                Assert.Equal(2, two.GetInt32(0));
                Assert.False(await two.NextResultAsync(Ct));
            }
            finally
            {
                await Drop(c, t);
            }
        }
    }

    [Fact]
    public async Task a45_unreadable_types_are_skipped_and_named()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            await using (
                RowReader reader = await c.CreateCommand(
                        "SELECT CAST(42 AS int) AS i, CAST('<a/>' AS xml) AS x, CAST(5 AS sql_variant) AS sv, geography::Point(1, 1, 4326) AS g, CAST('txt' AS text) AS tx"
                    )
                    .ExecuteReaderAsync(Ct)
            )
            {
                Assert.True(await reader.ReadAsync(Ct));
                Assert.Equal(42, reader.GetInt32(0));
                string[] names = ["x", "sv", "g", "tx"];
                for (int ordinal = 1; ordinal <= 4; ordinal++)
                {
                    int column = ordinal;
                    Action[] getters =
                    [
                        () => reader.GetBoolean(column),
                        () => reader.GetInt16(column),
                        () => reader.GetInt32(column),
                        () => reader.GetInt64(column),
                        () => reader.GetSingle(column),
                        () => reader.GetDouble(column),
                        () => reader.GetDecimal(column),
                        () => reader.GetString(column),
                        () => reader.GetBytes(column),
                        () => reader.GetGuid(column),
                        () => reader.GetDateOnly(column),
                        () => reader.GetTimeOnly(column),
                        () => reader.GetDateTime(column),
                        () => reader.GetDateTimeOffset(column),
                        () => reader.GetTimeSpan(column),
                    ];
                    foreach (Action getter in getters)
                    {
                        var thrown = Assert.Throws<InvalidCastException>(getter);
                        Assert.Contains(names[ordinal - 1], thrown.Message);
                    }
                }
            }

            Assert.Equal(1L, await Scalar(c, "SELECT 1"));
        }
    }

    [Fact]
    public async Task a47_wrapped_batch_read_partially_commits_or_rolls_back_whole()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc47");
            await using DatabaseConnection c = await Open(Options(server));
            await CreateKeyed(c, t);
            try
            {
                DatabaseBatch good = c.CreateBatch();
                good.Add($"INSERT dbo.{t} OUTPUT INSERTED.id VALUES (@p0)").Add(1);
                good.Add($"INSERT dbo.{t} VALUES (@p0)").Add(2);
                await using (RowReader reader = await good.ExecuteReaderAsync(Ct))
                {
                    Assert.True(await reader.ReadAsync(Ct));
                    await reader.DisposeAsync();
                }

                Assert.Equal(2L, await Count(c, t));

                DatabaseBatch bad = c.CreateBatch();
                bad.Add($"INSERT dbo.{t} OUTPUT INSERTED.id VALUES (@p0)").Add(10);
                bad.Add($"INSERT dbo.{t} VALUES (@p0)").Add(1);
                RowReader failing = await bad.ExecuteReaderAsync(Ct);
                Assert.True(await failing.ReadAsync(Ct));
                await failing.DisposeAsync();
                Assert.Equal(2L, await Count(c, t));
            }
            finally
            {
                await Drop(c, t);
            }
        }
    }

    [Fact]
    public async Task a49_script_outside_a_transaction_is_all_or_nothing()
    {
        foreach (DatabaseServer server in Servers())
        {
            string t = Unique("acc49");
            await using DatabaseConnection c = await Open(Options(server));
            await CreateKeyed(c, t);
            try
            {
                var failed = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await c.ExecuteScriptAsync(
                        $"INSERT dbo.{t} VALUES (1); INSERT dbo.{t} VALUES (1); INSERT dbo.{t} VALUES (3)",
                        Ct
                    )
                );
                Assert.Equal(2627, failed.ErrorNumber);
                Assert.Equal(0L, await Count(c, t));

                var create = await Assert.ThrowsAsync<DatabaseServerException>(async () =>
                    await c.ExecuteScriptAsync($"CREATE DATABASE [{Unique("acc49db")}]; SELECT 1", Ct)
                );
                Assert.Equal(226, create.ErrorNumber);

                await using DatabaseTransaction tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
                await c.ExecuteScriptAsync($"INSERT dbo.{t} VALUES (7); INSERT dbo.{t} VALUES (8)", Ct);
                Assert.Equal(2L, await Count(c, t));
                await tx.RollbackAsync(Ct);
            }
            finally
            {
                await Drop(c, t);
            }
        }
    }
}

public sealed partial class DataSqlserverDriverAcceptance
{
    private static SqlServerSourceOptions Pooled(DatabaseServer server, int max = 1)
    {
        SqlServerSourceOptions options = Options(server);
        options.Pooling = true;
        options.MaxPoolSize = max;
        options.ApplicationName = "acc-" + Guid.NewGuid().ToString("N")[..12];
        return options;
    }

    [Fact]
    public async Task a20_isolation_levels_begin_and_reset()
    {
        const string Level = "SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID";
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection admin = await Admin(server);
            long wasOn = await Scalar(
                admin,
                $"SELECT snapshot_isolation_state FROM sys.databases WHERE name = '{server.Database}'"
            );
            bool snapshot = await TryAllowSnapshot(admin, server);
            try
            {
                await using var source = new SqlServerSource(Pooled(server));
                (IsolationLevel, long)[] levels =
                [
                    (IsolationLevel.ReadUncommitted, 1),
                    (IsolationLevel.ReadCommitted, 2),
                    (IsolationLevel.RepeatableRead, 3),
                    (IsolationLevel.Serializable, 4),
                    (IsolationLevel.Snapshot, 5),
                ];
                foreach (
                    (IsolationLevel level, long expected) in levels.Where(l => snapshot || l.Item1 != IsolationLevel.Snapshot)
                )
                {
                    await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                    {
                        await using DatabaseTransaction tx = await c.BeginTransactionAsync(level, Ct);
                        Assert.Equal(expected, await Scalar(c, Level));
                        await tx.CommitAsync(Ct);
                        Assert.Equal(2L, await Scalar(c, Level));
                    }

                    await using DatabaseConnection next = await source.OpenConnectionAsync(Ct);
                    Assert.Equal(2L, await Scalar(next, Level));
                }

                var unspecifiedWrites = new List<byte[]>();
                SqlServerSourceOptions recorded = Pooled(server);
                recorded.WriteObserver = bytes =>
                {
                    lock (unspecifiedWrites)
                        unspecifiedWrites.Add(bytes.ToArray());
                };
                await using var recordedSource = new SqlServerSource(recorded);
                await using DatabaseConnection u = await recordedSource.OpenConnectionAsync(Ct);
                lock (unspecifiedWrites)
                    unspecifiedWrites.Clear();
                await using (DatabaseTransaction tx = await u.BeginTransactionAsync(IsolationLevel.Unspecified, Ct))
                {
                    Assert.Equal(2L, await Scalar(u, Level));
                    byte[][] begun;
                    lock (unspecifiedWrites)
                        begun = [.. unspecifiedWrites];
                    byte[] beginText = Encoding.Unicode.GetBytes("BEGIN TRANSACTION");
                    byte[] isolationText = Encoding.Unicode.GetBytes("ISOLATION");
                    Assert.Contains(begun, w => w.AsSpan().IndexOf(beginText) >= 0);
                    Assert.DoesNotContain(begun, w => w.AsSpan().IndexOf(isolationText) >= 0);
                    await tx.CommitAsync(Ct);
                }

                await Assert.ThrowsAsync<NotSupportedException>(async () =>
                    await u.BeginTransactionAsync(IsolationLevel.Chaos, Ct)
                );
            }
            finally
            {
                if (wasOn == 0)
                    await Run(admin, $"ALTER DATABASE [{server.Database}] SET ALLOW_SNAPSHOT_ISOLATION OFF");
            }
        }
    }

    [Fact]
    public async Task a21_a_returned_connection_is_reset_but_keeps_its_isolation_level()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var source = new SqlServerSource(Pooled(server));
            await using DatabaseConnection check = await Open(Options(server));
            string resource = "acc21-" + Guid.NewGuid().ToString("N");
            long spid;
            string options;
            await using (DatabaseConnection first = await source.OpenConnectionAsync(Ct))
            {
                spid = await Scalar(first, "SELECT @@SPID");
                options = (await Scalar(first, "SELECT @@OPTIONS")).ToString(CultureInfo.InvariantCulture);
                await Run(first, "CREATE TABLE #t (id int); SET LANGUAGE German");
                Assert.Equal(0L, await Scalar(first, "SELECT COUNT(*) FROM #t"));
                Assert.Equal("Deutsch", await Text(first, "SELECT @@LANGUAGE"));
                await Run(first, "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE");
                await Run(
                    first,
                    $"DECLARE @r int; EXEC @r = sp_getapplock @Resource = '{resource}', @LockMode = 'Exclusive', @LockOwner = 'Session'; IF @r < 0 THROW 50000, 'no lock', 1"
                );
            }

            await using DatabaseConnection second = await source.OpenConnectionAsync(Ct);
            Assert.Equal(spid, await Scalar(second, "SELECT @@SPID"));
            Assert.Null(await ScalarOrNull(second, "SELECT OBJECT_ID('tempdb..#t')"));
            Assert.Equal("us_english", await Text(second, "SELECT @@LANGUAGE"));
            Assert.Equal(server.Database, await Text(second, "SELECT DB_NAME()"));
            Assert.Equal(options, (await Scalar(second, "SELECT @@OPTIONS")).ToString(CultureInfo.InvariantCulture));
            Assert.Equal(
                4L,
                await Scalar(second, "SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID")
            );
            Assert.Equal(
                0L,
                await Scalar(
                    check,
                    $"DECLARE @r int; EXEC @r = sp_getapplock @Resource = '{resource}', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @r"
                )
            );
        }
    }

    private const string Identity =
        "SELECT DATEDIFF_BIG(ms, '2000-01-01', login_time) FROM sys.dm_exec_sessions WHERE session_id = @@SPID";

    private static async Task<long?> ScalarOrNull(DatabaseConnection connection, string sql)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.IsNull(0) ? null : reader.GetInt64(0);
    }

    [Fact]
    public async Task a24_timeout_and_cancellation_leave_the_connection_usable()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using DatabaseConnection c = await Open(Options(server));
            DatabaseCommand slow = c.CreateCommand("WAITFOR DELAY '00:00:10'");
            slow.Timeout = TimeSpan.FromSeconds(1);
            var watch = Stopwatch.StartNew();
            await Assert.ThrowsAsync<DatabaseTimeoutException>(async () => await slow.ExecuteAsync(Ct));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
            Assert.Equal(1L, await Scalar(c, "SELECT 1"));

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await c.CreateCommand("WAITFOR DELAY '00:00:10'").ExecuteAsync(cts.Token)
            );
            Assert.Equal(1L, await Scalar(c, "SELECT 1"));

            await using DatabaseTransaction tx = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, Ct);
            DatabaseCommand inside = c.CreateCommand("WAITFOR DELAY '00:00:10'");
            inside.Timeout = TimeSpan.FromSeconds(1);
            await Assert.ThrowsAsync<DatabaseTimeoutException>(async () => await inside.ExecuteAsync(Ct));
            var commit = await Assert.ThrowsAsync<DatabaseException>(async () => await tx.CommitAsync(Ct));
            Assert.Contains("interrupt", commit.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task a27_a_small_pool_serves_many_tasks()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var source = new SqlServerSource(Pooled(server, 4));
            int held = 0,
                peak = 0;
            var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, double>();
            var published = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
            using var listener = new System.Diagnostics.Metrics.MeterListener();
            listener.InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Name.StartsWith("db.client.connection.", StringComparison.Ordinal))
                {
                    published[instrument.Name] = true;
                    l.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<long>(
                (instrument, value, tags, _) =>
                {
                    string state = string.Join(",", tags.ToArray().Select(t => $"{t.Key}={t.Value}"));
                    seen[instrument.Name + "|" + state] = value;
                }
            );
            listener.SetMeasurementEventCallback<int>(
                (instrument, value, tags, _) =>
                {
                    string state = string.Join(",", tags.ToArray().Select(t => $"{t.Key}={t.Value}"));
                    seen[instrument.Name + "|" + state] = value;
                }
            );
            listener.Start();
            int errors = 0;
            await Task.WhenAll(
                Enumerable
                    .Range(0, 16)
                    .Select(async task =>
                    {
                        for (int i = 0; i < 125; i++)
                        {
                            await using DatabaseConnection c = await source.OpenConnectionAsync(Ct);
                            int now = Interlocked.Increment(ref held);
                            int old;
                            while (
                                (old = Volatile.Read(ref peak)) < now && Interlocked.CompareExchange(ref peak, now, old) != old
                            ) { }
                            DatabaseCommand command = c.CreateCommand("SELECT @p0 + 1");
                            command.Parameters.Add(task * 1000 + i);
                            await using RowReader reader = await command.ExecuteReaderAsync(Ct);
                            if (!await reader.ReadAsync(Ct) || reader.GetInt32(0) != task * 1000 + i + 1)
                                Interlocked.Increment(ref errors);
                            Interlocked.Decrement(ref held);
                        }
                    })
            );
            Assert.Equal(0, errors);
            Assert.True(peak <= 4, $"peak {peak}");
            listener.RecordObservableInstruments();
            Assert.NotEmpty(seen);
            foreach (
                string name in new[]
                {
                    "db.client.connection.count",
                    "db.client.connection.pending_requests",
                    "db.client.connection.timeouts",
                    "db.client.connection.wait_time",
                }
            )
                Assert.True(published.ContainsKey(name), name);
            Assert.Contains(
                seen.Keys,
                k =>
                    k.StartsWith("db.client.connection.count|", StringComparison.Ordinal)
                    && k.Contains("state=used", StringComparison.Ordinal)
            );
            Assert.Contains(
                seen.Keys,
                k =>
                    k.StartsWith("db.client.connection.count|", StringComparison.Ordinal)
                    && k.Contains("state=idle", StringComparison.Ordinal)
            );
            Assert.Contains(seen.Keys, k => k.StartsWith("db.client.connection.pending_requests|", StringComparison.Ordinal));
            foreach ((string key, double value) in seen)
            {
                if (key.Contains("pending", StringComparison.Ordinal) || key.Contains("state=used", StringComparison.Ordinal))
                    Assert.Equal(0d, value);
                else if (key.Contains("state=idle", StringComparison.Ordinal))
                    Assert.InRange(value, 0, 4);
            }
        }
    }

    [Fact]
    public async Task a28_pool_timeout_and_lifetimes()
    {
        foreach (DatabaseServer server in Servers())
        {
            SqlServerSourceOptions waiting = Pooled(server);
            waiting.ConnectTimeout = TimeSpan.FromSeconds(1);
            await using (var source = new SqlServerSource(waiting))
            {
                await using DatabaseConnection held = await source.OpenConnectionAsync(Ct);
                var timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
                    await source.OpenConnectionAsync(Ct)
                );
                Assert.Contains(server.Host, timeout.Message);
                Assert.Contains(server.Database, timeout.Message);
                Assert.Contains("maximum size 1", timeout.Message, StringComparison.Ordinal);
                Assert.Contains("1 in use", timeout.Message, StringComparison.Ordinal);
                Assert.Matches(@"\d+ waiting", timeout.Message);
            }

            SqlServerSourceOptions aging = Pooled(server);
            aging.ConnectionLifetime = TimeSpan.FromSeconds(2);
            await using (var source = new SqlServerSource(aging))
            {
                long first;
                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                {
                    first = await Scalar(c, Identity);
                    await Task.Delay(TimeSpan.FromSeconds(3), Ct);
                }

                await using DatabaseConnection again = await source.OpenConnectionAsync(Ct);
                Assert.NotEqual(first, await Scalar(again, Identity));
            }

            await using (var source = new SqlServerSource(aging))
            {
                long idle;
                await using (DatabaseConnection c = await source.OpenConnectionAsync(Ct))
                    idle = await Scalar(c, Identity);
                await Task.Delay(TimeSpan.FromSeconds(3), Ct);
                await using DatabaseConnection again = await source.OpenConnectionAsync(Ct);
                Assert.NotEqual(idle, await Scalar(again, Identity));
            }

            SqlServerSourceOptions shrinking = Pooled(server, 5);
            shrinking.MinPoolSize = 1;
            shrinking.ConnectionIdleTimeout = TimeSpan.FromSeconds(2);
            shrinking.ConnectionPruningInterval = TimeSpan.FromSeconds(1);
            await using (var source = new SqlServerSource(shrinking))
            {
                DatabaseConnection[] leases =
                [
                    await source.OpenConnectionAsync(Ct),
                    await source.OpenConnectionAsync(Ct),
                    await source.OpenConnectionAsync(Ct),
                ];
                foreach (DatabaseConnection lease in leases)
                    await Scalar(lease, "SELECT 1");
                foreach (DatabaseConnection lease in leases)
                    await lease.DisposeAsync();
                await using DatabaseConnection admin = await Admin(server);
                string sql = $"SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = '{shrinking.ApplicationName}'";
                Assert.Equal(3L, await Scalar(admin, sql));
                await Task.Delay(TimeSpan.FromSeconds(6), Ct);
                Assert.Equal(1L, await Scalar(admin, sql));
            }
        }
    }

    [Fact]
    public async Task a48_idle_connection_keeps_a_session_lock_until_its_next_use()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var source = new SqlServerSource(Pooled(server));
            await using DatabaseConnection other = await Open(Options(server));
            string resource = "acc48-" + Guid.NewGuid().ToString("N");
            string probe =
                $"DECLARE @r int; EXEC @r = sp_getapplock @Resource = '{resource}', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @r";
            await using (DatabaseConnection first = await source.OpenConnectionAsync(Ct))
                Assert.Equal(
                    0L,
                    await Scalar(
                        first,
                        $"DECLARE @r int; EXEC @r = sp_getapplock @Resource = '{resource}', @LockMode = 'Exclusive', @LockOwner = 'Session'; SELECT @r"
                    )
                );

            Assert.Equal(-1L, await Scalar(other, probe));
            await using (DatabaseConnection second = await source.OpenConnectionAsync(Ct))
                Assert.Equal(1L, await Scalar(second, "SELECT 1"));
            Assert.Equal(0L, await Scalar(other, probe));
        }
    }
}
