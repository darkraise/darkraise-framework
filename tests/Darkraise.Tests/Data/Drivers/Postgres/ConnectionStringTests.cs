using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ConnectionStringTests
{
    private const string Secret = "S3cr3t!";

    public static TheoryData<string, string, string, object?> Keywords =>
        new()
        {
            { "Host", "db.example", nameof(PostgresSourceOptions.Host), "db.example" },
            { "Server", "db.example", nameof(PostgresSourceOptions.Host), "db.example" },
            { "Port", "6543", nameof(PostgresSourceOptions.Port), 6543 },
            { "Database", "app", nameof(PostgresSourceOptions.Database), "app" },
            { "DB", "app", nameof(PostgresSourceOptions.Database), "app" },
            { "Username", "alice", nameof(PostgresSourceOptions.Username), "alice" },
            { "User Name", "alice", nameof(PostgresSourceOptions.Username), "alice" },
            { "UserId", "alice", nameof(PostgresSourceOptions.Username), "alice" },
            { "User Id", "alice", nameof(PostgresSourceOptions.Username), "alice" },
            { "UID", "alice", nameof(PostgresSourceOptions.Username), "alice" },
            { "Password", "pw", nameof(PostgresSourceOptions.Password), "pw" },
            { "PSW", "pw", nameof(PostgresSourceOptions.Password), "pw" },
            { "PWD", "pw", nameof(PostgresSourceOptions.Password), "pw" },
            { "SSL Mode", "VerifyCA", nameof(PostgresSourceOptions.SslMode), PostgresSslMode.VerifyCA },
            { "sslmode", "verifyfull", nameof(PostgresSourceOptions.SslMode), PostgresSslMode.VerifyFull },
            { "SSLMODE", "Disable", nameof(PostgresSourceOptions.SslMode), PostgresSslMode.Disable },
            { "ssl mode", "prefer", nameof(PostgresSourceOptions.SslMode), PostgresSslMode.Prefer },
            { "Trust Server Certificate", "true", nameof(PostgresSourceOptions.TrustServerCertificate), true },
            { "Root Certificate", "/certs/ca.crt", nameof(PostgresSourceOptions.RootCertificate), "/certs/ca.crt" },
            { "Timeout", "7", nameof(PostgresSourceOptions.Timeout), TimeSpan.FromSeconds(7) },
            { "Command Timeout", "45", nameof(PostgresSourceOptions.CommandTimeout), TimeSpan.FromSeconds(45) },
            { "Cancellation Timeout", "3", nameof(PostgresSourceOptions.CancellationTimeout), TimeSpan.FromSeconds(3) },
            { "Application Name", "app one", nameof(PostgresSourceOptions.ApplicationName), "app one" },
            { "Search Path", "s1,s2", nameof(PostgresSourceOptions.SearchPath), "s1,s2" },
            { "Pooling", "false", nameof(PostgresSourceOptions.Pooling), false },
            { "Minimum Pool Size", "3", nameof(PostgresSourceOptions.MinimumPoolSize), 3 },
            { "MinPoolSize", "3", nameof(PostgresSourceOptions.MinimumPoolSize), 3 },
            { "Maximum Pool Size", "7", nameof(PostgresSourceOptions.MaximumPoolSize), 7 },
            { "MaxPoolSize", "7", nameof(PostgresSourceOptions.MaximumPoolSize), 7 },
            { "Connection Idle Lifetime", "60", nameof(PostgresSourceOptions.ConnectionIdleLifetime), TimeSpan.FromSeconds(60) },
            {
                "Connection Pruning Interval",
                "5",
                nameof(PostgresSourceOptions.ConnectionPruningInterval),
                TimeSpan.FromSeconds(5)
            },
            { "Max Auto Prepare", "10", nameof(PostgresSourceOptions.MaxAutoPrepare), 10 },
            { "Auto Prepare Min Usages", "4", nameof(PostgresSourceOptions.AutoPrepareMinUsages), 4 },
            { "No Reset On Close", "true", nameof(PostgresSourceOptions.NoResetOnClose), true },
            { "Include Error Detail", "True", nameof(PostgresSourceOptions.IncludeErrorDetail), true },
            { "Log Parameters", "true", nameof(PostgresSourceOptions.LogParameters), true },
        };

    [Theory]
    [MemberData(nameof(Keywords))]
    public void Every_keyword_and_alias_sets_its_option(string keyword, string value, string property, object? expected)
    {
        PostgresSourceOptions options = PostgresSourceOptions.Parse($"Host=h;Username=u;{keyword}={value}");

        Assert.Equal(expected, Get(options, property));
    }

    [Fact]
    public void Quoted_values_keep_separators_and_quotes()
    {
        Assert.Equal("a;b", PostgresSourceOptions.Parse("Host=h;Username=u;Password=\"a;b\"").Password);
        Assert.Equal("it's", PostgresSourceOptions.Parse("Host=h;Username=u;Password='it''s'").Password);
        Assert.Equal("x\"y", PostgresSourceOptions.Parse("Host=h;Username=u;Password=\"x\"\"y\" ;").Password);
        Assert.Equal("a=b", PostgresSourceOptions.Parse("Host=h;;Username=u; Application Name = a=b ;").ApplicationName);
    }

    [Fact]
    public void Uri_forms_map_to_the_same_options()
    {
        const string Query =
            "u%40x:p%3Aw@db.example:6543/app?sslmode=verify-full&sslrootcert=%2Fcerts%2Fca.crt&application_name=a%20b";
        foreach (string scheme in new[] { "postgresql://", "postgres://" })
        {
            PostgresSourceOptions options = PostgresSourceOptions.Parse(scheme + Query);

            Assert.Equal("u@x", options.Username);
            Assert.Equal("p:w", options.Password);
            Assert.Equal("db.example", options.Host);
            Assert.Equal(6543, options.Port);
            Assert.Equal("app", options.Database);
            Assert.Equal(PostgresSslMode.VerifyFull, options.SslMode);
            Assert.Equal("/certs/ca.crt", options.RootCertificate);
            Assert.Equal("a b", options.ApplicationName);
        }

        PostgresSourceOptions bare = PostgresSourceOptions.Parse("postgresql://u@[::1]?connect_timeout=9");
        Assert.Equal("::1", bare.Host);
        Assert.Equal(5432, bare.Port);
        Assert.Null(bare.Database);
        Assert.Equal(TimeSpan.FromSeconds(9), bare.Timeout);

        var refused = Assert.Throws<ArgumentException>(() =>
            PostgresSourceOptions.Parse("postgresql://u:p@h/app?options=-c%20x%3Dy")
        );
        Assert.Contains("options", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("x=y", refused.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> Refusals =>
        new()
        {
            { $"Host=h;Username=u;Colour=red;Password=\"{Secret}\"", "Colour" },
            { $"Host=h;Username=u;Multiplexing=true;Password=\"{Secret}\"", "Multiplexing" },
            { $"Host=h;Username=u;Load Balance Hosts=true;Password=\"{Secret}\"", "Load Balance Hosts" },
            { $"Host=h;Username=u;Password={Secret};multiplexing=true", "Multiplexing" },
            { $"Password={Secret};Host=a,b;Username=u", "Host" },
            { $"Password={Secret};Host=/tmp;Username=u", "Host" },
            { $"Password={Secret};Host=@abstract;Username=u", "Host" },
            { $"Password={Secret};Host=h;Username=u;sslmode=allow", "Prefer" },
            {
                $"Password={Secret};Host=h;Username=u;Trust Server Certificate=true;SSL Mode=VerifyFull",
                "Trust Server Certificate"
            },
            {
                $"Password={Secret};Host=h;Username=u;Trust Server Certificate=true;SSL Mode=VerifyCA",
                "Trust Server Certificate"
            },
            { $"Password={Secret};Username=u", "Host" },
            { $"Password={Secret};Host=h", "Username" },
            { $"Password={Secret};Host=h;Username=u;Port={Secret}", "Port" },
            { $"Password={Secret};Host=h;Username=u;Pooling={Secret}", "Pooling" },
            { $"Password={Secret};Host=h;Username=u;SSL Mode={Secret}", "SSL Mode" },
            { $"Host=h;Username=u;Password=\"{Secret}", "Password" },
            { $"Host=h;Username=u;Password=\"{Secret}\"x", "Password" },
            { $"postgresql://u:{Secret}@/app", "Host" },
            { $"postgresql://:{Secret}@h/app", "Username" },
            { $"postgresql://u:{Secret}@h:{Secret}/app", "Port" },
            { $"postgresql://u:{Secret}@a,b/app", "Host" },
            { $"postgresql://u:{Secret}%zz@h/app", "Password" },
            { $"postgresql://u:{Secret}@h/app?target_session_attrs=any", "target_session_attrs" },
            { $"postgresql://u:{Secret}@h/app?colour=red", "sslmode" },
            { $"Password={Secret};Host=h;Username=u;Connection Idle Lifetime=-1", "Connection Idle Lifetime" },
            // 4,294,968 seconds is past the 4,294,967,294 milliseconds a timer can wait.
            { $"Password={Secret};Host=h;Username=u;Timeout=4294968", "Timeout" },
            { $"Password={Secret};Host=h;Username=u;Cancellation Timeout=4294968", "Cancellation Timeout" },
            { $"Password={Secret};Host=h;Username=u;Connection Pruning Interval=4294968", "Connection Pruning Interval" },
        };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Refusals_name_the_keyword_and_never_echo_values(string connectionString, string keyword)
    {
        var refused = Assert.Throws<ArgumentException>(() => PostgresSourceOptions.Parse(connectionString));

        Assert.Contains(keyword, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(connectionString, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host=h;Username=u;Password=S3c;r3t!", true)]
    [InlineData("Host=h;Username=u;Password=S3c;r3t!=x", true)]
    [InlineData("Host=h;Username=u;Password=S3c;Database=d;r3t!=x", true)]
    [InlineData("Host=h;Username=u;Password==S3cr3t!", false)]
    [InlineData("Host=h;Username=u;Password==S3cr3t!=x", true)]
    [InlineData("jdbc:postgresql://u:S3cr3t!@h/db?ssl=true", false)]
    [InlineData("postgresql+asyncpg://u:S3cr3t!@h/db", false)]
    [InlineData("u:S3cr3t!@h/db=x", false)]
    public void A_password_split_by_a_separator_is_not_echoed(string connectionString, bool namesPassword)
    {
        var refused = Assert.Throws<ArgumentException>(() => PostgresSourceOptions.Parse(connectionString));

        Assert.Equal(namesPassword, refused.Message.Contains("Password", StringComparison.Ordinal));
        Assert.DoesNotContain("r3t!", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("postgresql://u:S3c?r3t=1@h/app", "S3c?r3t=1")]
    [InlineData("postgresql://u:123/abc?r3t=1@h/app", null)]
    [InlineData("postgresql://u:S3c@r3t=1@h/app", null)]
    [InlineData("postgresql://u:S3c@r3t=1@h?application_name=x", null)]
    public void A_uri_password_holding_a_delimiter_is_not_echoed(string uri, string? expectedPassword)
    {
        if (expectedPassword is null)
        {
            var refused = Assert.Throws<ArgumentException>(() => PostgresSourceOptions.Parse(uri));
            Assert.DoesNotContain("r3t", refused.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(expectedPassword, PostgresSourceOptions.Parse(uri).Password);
        }
    }

    [Fact]
    public void ToString_masks_the_password()
    {
        string text = PostgresSourceOptions.Parse($"Host=h;Username=u;Password={Secret}").ToString();

        Assert.Contains("Password=***", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.Contains("Host=h", text, StringComparison.Ordinal);
        Assert.Contains("Username=u", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ToString_round_trips_every_other_option()
    {
        PostgresSourceOptions options = PostgresSourceOptions.Parse(
            "Host=h;Port=6000;Database=d;Username=u;SSL Mode=VerifyFull;Root Certificate='/c a;b.crt';Timeout=4;"
                + "Application Name=\"x\"\"y\";Pooling=false;Maximum Pool Size=9;Max Auto Prepare=0;Log Parameters=true"
        );

        PostgresSourceOptions again = PostgresSourceOptions.Parse(options.ToString());

        Assert.Equal(options.ToString(), again.ToString());
        Assert.Equal("/c a;b.crt", again.RootCertificate);
        Assert.Equal("x\"y", again.ApplicationName);
        Assert.Equal(9, again.MaximumPoolSize);
        Assert.Equal(0, again.MaxAutoPrepare);
        Assert.Null(again.Password);
        Assert.DoesNotContain("Password", options.ToString(), StringComparison.Ordinal);

        PostgresSourceOptions leadingEquals = PostgresSourceOptions.Parse(
            new PostgresSourceOptions
            {
                Host = "h",
                Username = "u",
                SearchPath = "=s",
                ApplicationName = "=x",
            }.ToString()
        );
        Assert.Equal("=s", leadingEquals.SearchPath);
        Assert.Equal("=x", leadingEquals.ApplicationName);
    }

    [Fact]
    public void ToString_never_prints_a_sub_second_timeout_as_zero()
    {
        var options = new PostgresSourceOptions
        {
            Host = "h",
            Username = "u",
            CommandTimeout = TimeSpan.FromMilliseconds(500),
        };

        string text = options.ToString();

        Assert.Contains("Command Timeout=1", text, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromSeconds(1), PostgresSourceOptions.Parse(text).CommandTimeout);
    }

    [Fact]
    public void ToString_prints_a_command_timeout_past_the_grammar_as_none()
    {
        var options = new PostgresSourceOptions
        {
            Host = "h",
            Username = "u",
            CommandTimeout = TimeSpan.MaxValue,
        };

        Assert.Equal(TimeSpan.Zero, PostgresSourceOptions.Parse(options.ToString()).CommandTimeout);
    }

    [Fact]
    public void Connection_idle_lifetime_is_not_a_timer()
    {
        PostgresSourceOptions options = PostgresSourceOptions.Parse("Host=h;Username=u;Connection Idle Lifetime=5000000");

        Assert.Equal(TimeSpan.FromSeconds(5_000_000), options.ConnectionIdleLifetime);
        Assert.Throws<ArgumentException>(() =>
            PostgresSourceOptions.Parse("Host=h;Username=u;Connection Pruning Interval=5000000")
        );
    }

    [Theory]
    [InlineData(2_147_483_647L, true)]
    [InlineData(2_147_483_648L, false)]
    public void Connection_idle_lifetime_is_bounded_by_what_parse_reads(long seconds, bool valid)
    {
        var options = new PostgresSourceOptions
        {
            Host = "h",
            Username = "u",
            ConnectionIdleLifetime = TimeSpan.FromSeconds(seconds),
        };

        if (!valid)
        {
            Assert.Throws<ArgumentException>(options.Validate);
            return;
        }

        options.Validate();
        Assert.Equal(options.ConnectionIdleLifetime, PostgresSourceOptions.Parse(options.ToString()).ConnectionIdleLifetime);
    }

    [Theory]
    [InlineData(nameof(DatabaseLimits.MaxFieldBytes))]
    [InlineData(nameof(DatabaseLimits.MaxRowBytes))]
    [InlineData(nameof(DatabaseLimits.MaxMessageBytes))]
    [InlineData(nameof(DatabaseLimits.MaxArrayLength))]
    [InlineData(nameof(DatabaseLimits.MaxDrainBytes))]
    [InlineData(nameof(DatabaseLimits.MaxColumns))]
    [InlineData(nameof(DatabaseLimits.MaxScramIterations))]
    public void Limits_refuse_values_below_one(string property)
    {
        DatabaseLimits Create(int value) =>
            property switch
            {
                nameof(DatabaseLimits.MaxFieldBytes) => new() { MaxFieldBytes = value },
                nameof(DatabaseLimits.MaxRowBytes) => new() { MaxRowBytes = value },
                nameof(DatabaseLimits.MaxMessageBytes) => new() { MaxMessageBytes = value },
                nameof(DatabaseLimits.MaxArrayLength) => new() { MaxArrayLength = value },
                nameof(DatabaseLimits.MaxDrainBytes) => new() { MaxDrainBytes = value },
                nameof(DatabaseLimits.MaxColumns) => new() { MaxColumns = value },
                nameof(DatabaseLimits.MaxScramIterations) => new() { MaxScramIterations = value },
                _ => throw new ArgumentOutOfRangeException(nameof(property)),
            };

        foreach (int refused in new[] { 0, -1 })
        {
            var error = Assert.Throws<ArgumentOutOfRangeException>(() => Create(refused));
            Assert.Equal(property, error.ParamName);
        }

        Create(1);
        Create(int.MaxValue);
    }

    [Fact]
    public void Timeouts_a_timer_can_wait_are_accepted_and_a_long_command_timeout_is_too()
    {
        PostgresSourceOptions options = PostgresSourceOptions.Parse(
            "Host=h;Username=u;Timeout=4294967;Cancellation Timeout=4294967;Connection Idle Lifetime=4294967;"
                + "Connection Pruning Interval=4294967;Command Timeout=2147483647"
        );

        Assert.Equal(TimeSpan.FromSeconds(4294967), options.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(int.MaxValue), options.CommandTimeout);
    }

    [Fact]
    public async Task A_source_keeps_a_copy_of_its_options()
    {
        var defaults = new PostgresSourceOptions();
        var options = new PostgresSourceOptions
        {
            Host = "h",
            Port = 6000,
            Database = "d",
            Username = "u",
            Password = Secret,
            SslMode = PostgresSslMode.VerifyFull,
            TrustServerCertificate = false,
            RootCertificate = "/ca.crt",
            Timeout = TimeSpan.FromSeconds(4),
            CommandTimeout = TimeSpan.FromSeconds(5),
            CancellationTimeout = TimeSpan.FromSeconds(6),
            ApplicationName = "app",
            SearchPath = "s",
            Pooling = false,
            MinimumPoolSize = 1,
            MaximumPoolSize = 9,
            ConnectionIdleLifetime = TimeSpan.FromSeconds(7),
            ConnectionPruningInterval = TimeSpan.FromSeconds(8),
            MaxAutoPrepare = 3,
            AutoPrepareMinUsages = 4,
            NoResetOnClose = true,
            IncludeErrorDetail = true,
            LogParameters = true,
            Logger = new Darkraise.Logging.SimpleLogger("test"),
            Limits = new Darkraise.Data.Drivers.DatabaseLimits { MaxColumns = 10 },
            WriteObserver = _ => { },
            BeforeCancelSend = _ => Task.CompletedTask,
            SocketBufferSize = 4096,
            ScramNormaliserForTests = static p => p,
        };
        await using var source = new PostgresSource(options);

        PostgresSourceOptions kept = source.Options;
        Assert.NotSame(options, kept);
        foreach (
            System.Reflection.PropertyInfo property in typeof(PostgresSourceOptions).GetProperties(
                System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic
            )
        )
        {
            object? value = property.GetValue(options);
            Assert.Equal(value, property.GetValue(kept));
            // TrustServerCertificate=true contradicts VerifyFull; every other setting differs from its default, so a
            // setting the copy leaves out fails here.
            if (property.Name != nameof(PostgresSourceOptions.TrustServerCertificate))
            {
                Assert.NotEqual(property.GetValue(defaults), value);
            }
        }

        options.Host = null;
        options.SslMode = PostgresSslMode.Disable;
        Assert.Equal("h", kept.Host);
        Assert.Equal(PostgresSslMode.VerifyFull, kept.SslMode);
    }

    [Fact]
    public void Defaults_match_the_spec()
    {
        foreach (
            PostgresSourceOptions options in new[]
            {
                PostgresSourceOptions.Parse("Host=h;Username=u"),
                new PostgresSourceOptions(),
            }
        )
        {
            Assert.Equal(PostgresSslMode.Require, options.SslMode);
            Assert.Equal(5432, options.Port);
            Assert.Equal(TimeSpan.FromSeconds(15), options.Timeout);
            Assert.Equal(TimeSpan.FromSeconds(30), options.CommandTimeout);
            Assert.Equal(TimeSpan.FromSeconds(2), options.CancellationTimeout);
            Assert.True(options.Pooling);
            Assert.Equal(0, options.MinimumPoolSize);
            Assert.Equal(100, options.MaximumPoolSize);
            Assert.Equal(TimeSpan.FromSeconds(300), options.ConnectionIdleLifetime);
            Assert.Equal(TimeSpan.FromSeconds(10), options.ConnectionPruningInterval);
            Assert.Equal(64, options.MaxAutoPrepare);
            Assert.Equal(2, options.AutoPrepareMinUsages);
            Assert.False(options.NoResetOnClose);
            Assert.False(options.TrustServerCertificate);
            Assert.False(options.IncludeErrorDetail);
            Assert.False(options.LogParameters);
            Assert.Null(options.Logger);
            Assert.NotNull(options.Limits);
        }
    }

    private static object? Get(PostgresSourceOptions options, string property) =>
        property switch
        {
            nameof(PostgresSourceOptions.Host) => options.Host,
            nameof(PostgresSourceOptions.Port) => options.Port,
            nameof(PostgresSourceOptions.Database) => options.Database,
            nameof(PostgresSourceOptions.Username) => options.Username,
            nameof(PostgresSourceOptions.Password) => options.Password,
            nameof(PostgresSourceOptions.SslMode) => options.SslMode,
            nameof(PostgresSourceOptions.TrustServerCertificate) => options.TrustServerCertificate,
            nameof(PostgresSourceOptions.RootCertificate) => options.RootCertificate,
            nameof(PostgresSourceOptions.Timeout) => options.Timeout,
            nameof(PostgresSourceOptions.CommandTimeout) => options.CommandTimeout,
            nameof(PostgresSourceOptions.CancellationTimeout) => options.CancellationTimeout,
            nameof(PostgresSourceOptions.ApplicationName) => options.ApplicationName,
            nameof(PostgresSourceOptions.SearchPath) => options.SearchPath,
            nameof(PostgresSourceOptions.Pooling) => options.Pooling,
            nameof(PostgresSourceOptions.MinimumPoolSize) => options.MinimumPoolSize,
            nameof(PostgresSourceOptions.MaximumPoolSize) => options.MaximumPoolSize,
            nameof(PostgresSourceOptions.ConnectionIdleLifetime) => options.ConnectionIdleLifetime,
            nameof(PostgresSourceOptions.ConnectionPruningInterval) => options.ConnectionPruningInterval,
            nameof(PostgresSourceOptions.MaxAutoPrepare) => options.MaxAutoPrepare,
            nameof(PostgresSourceOptions.AutoPrepareMinUsages) => options.AutoPrepareMinUsages,
            nameof(PostgresSourceOptions.NoResetOnClose) => options.NoResetOnClose,
            nameof(PostgresSourceOptions.IncludeErrorDetail) => options.IncludeErrorDetail,
            nameof(PostgresSourceOptions.LogParameters) => options.LogParameters,
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };
}
