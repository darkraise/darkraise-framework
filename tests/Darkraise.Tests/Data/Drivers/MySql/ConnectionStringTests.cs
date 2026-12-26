using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class ConnectionStringTests
{
    private const string Secret = "s3cr3t";

    public static TheoryData<string, string, string, object?> Keywords =>
        new()
        {
            { "Server", "db.example", nameof(MySqlSourceOptions.Server), "db.example" },
            { "Host", "db.example", nameof(MySqlSourceOptions.Server), "db.example" },
            { "Data Source", "db.example", nameof(MySqlSourceOptions.Server), "db.example" },
            { "DataSource", "db.example", nameof(MySqlSourceOptions.Server), "db.example" },
            { "Address", "db.example", nameof(MySqlSourceOptions.Server), "db.example" },
            { "Addr", "db.example", nameof(MySqlSourceOptions.Server), "db.example" },
            { "Network Address", "db.example", nameof(MySqlSourceOptions.Server), "db.example" },
            { "Port", "3307", nameof(MySqlSourceOptions.Port), 3307 },
            { "User ID", "alice", nameof(MySqlSourceOptions.UserId), "alice" },
            { "UserID", "alice", nameof(MySqlSourceOptions.UserId), "alice" },
            { "Uid", "alice", nameof(MySqlSourceOptions.UserId), "alice" },
            { "Username", "alice", nameof(MySqlSourceOptions.UserId), "alice" },
            { "User name", "alice", nameof(MySqlSourceOptions.UserId), "alice" },
            { "User", "alice", nameof(MySqlSourceOptions.UserId), "alice" },
            { "Password", "pw", nameof(MySqlSourceOptions.Password), "pw" },
            { "Pwd", "pw", nameof(MySqlSourceOptions.Password), "pw" },
            { "Database", "app", nameof(MySqlSourceOptions.Database), "app" },
            { "Initial Catalog", "app", nameof(MySqlSourceOptions.Database), "app" },
            { "SslMode", "VerifyCA", nameof(MySqlSourceOptions.SslMode), MySqlSslMode.VerifyCA },
            { "SSL Mode", "verifyfull", nameof(MySqlSourceOptions.SslMode), MySqlSslMode.VerifyFull },
            { "sslmode", "NONE", nameof(MySqlSourceOptions.SslMode), MySqlSslMode.None },
            { "ssl mode", "Preferred", nameof(MySqlSourceOptions.SslMode), MySqlSslMode.Preferred },
            { "SslCa", "/certs/ca.pem", nameof(MySqlSourceOptions.SslCa), "/certs/ca.pem" },
            { "SSL CA", "/certs/ca.pem", nameof(MySqlSourceOptions.SslCa), "/certs/ca.pem" },
            { "Ssl-Ca", "/certs/ca.pem", nameof(MySqlSourceOptions.SslCa), "/certs/ca.pem" },
            { "CA Certificate File", "/certs/ca.pem", nameof(MySqlSourceOptions.SslCa), "/certs/ca.pem" },
            { "Connect Timeout", "7", nameof(MySqlSourceOptions.ConnectTimeout), TimeSpan.FromSeconds(7) },
            { "Connection Timeout", "7", nameof(MySqlSourceOptions.ConnectTimeout), TimeSpan.FromSeconds(7) },
            { "Default Command Timeout", "45", nameof(MySqlSourceOptions.DefaultCommandTimeout), TimeSpan.FromSeconds(45) },
            { "Command Timeout", "45", nameof(MySqlSourceOptions.DefaultCommandTimeout), TimeSpan.FromSeconds(45) },
            { "Cancellation Timeout", "3", nameof(MySqlSourceOptions.CancellationTimeout), TimeSpan.FromSeconds(3) },
            { "Application Name", "app one", nameof(MySqlSourceOptions.ApplicationName), "app one" },
            { "Pooling", "false", nameof(MySqlSourceOptions.Pooling), false },
            { "Minimum Pool Size", "3", nameof(MySqlSourceOptions.MinimumPoolSize), 3 },
            { "Min Pool Size", "3", nameof(MySqlSourceOptions.MinimumPoolSize), 3 },
            { "Maximum Pool Size", "7", nameof(MySqlSourceOptions.MaximumPoolSize), 7 },
            { "Max Pool Size", "7", nameof(MySqlSourceOptions.MaximumPoolSize), 7 },
            { "Connection Idle Timeout", "60", nameof(MySqlSourceOptions.ConnectionIdleTimeout), TimeSpan.FromSeconds(60) },
            { "Connection Reset", "false", nameof(MySqlSourceOptions.ConnectionReset), false },
            { "Allow Public Key Retrieval", "true", nameof(MySqlSourceOptions.AllowPublicKeyRetrieval), true },
            { "Server RSA Public Key File", "/k.pem", nameof(MySqlSourceOptions.ServerRsaPublicKeyFile), "/k.pem" },
            { "GuidFormat", "Binary16", nameof(MySqlSourceOptions.GuidFormat), MySqlGuidFormat.Binary16 },
            { "GUID Format", "char36", nameof(MySqlSourceOptions.GuidFormat), MySqlGuidFormat.Char36 },
            { "Use Affected Rows", "true", nameof(MySqlSourceOptions.UseAffectedRows), true },
            { "Trust Server Certificate", "true", nameof(MySqlSourceOptions.TrustServerCertificate), true },
            { "Max Auto Prepare", "8", nameof(MySqlSourceOptions.MaxAutoPrepare), 8 },
            { "Include Error Detail", "true", nameof(MySqlSourceOptions.IncludeErrorDetail), true },
            { "Log Parameters", "true", nameof(MySqlSourceOptions.LogParameters), true },
            {
                "Connection Pruning Interval",
                "20",
                nameof(MySqlSourceOptions.ConnectionPruningInterval),
                TimeSpan.FromSeconds(20)
            },
        };

    [Theory]
    [MemberData(nameof(Keywords))]
    public void Parses_every_keyword_and_alias(string keyword, string value, string property, object? expected)
    {
        MySqlSourceOptions options = MySqlSourceOptions.Parse($"Server=h;User ID=u;{keyword}={value}");
        Assert.Equal(expected, Get(options, property));

        string spaced = $"  {keyword.ToUpperInvariant().Replace(" ", "  ", StringComparison.Ordinal)} = {value} ";
        Assert.Equal(expected, Get(MySqlSourceOptions.Parse($"Server=h;User ID=u;{spaced}"), property));
    }

    [Fact]
    public void Defaults_match_the_contract()
    {
        foreach (MySqlSourceOptions options in new[] { MySqlSourceOptions.Parse("Server=h;User ID=u"), new MySqlSourceOptions() })
        {
            Assert.Equal(3306, options.Port);
            Assert.Equal(MySqlSslMode.Required, options.SslMode);
            Assert.Null(options.SslCa);
            Assert.False(options.TrustServerCertificate);
            Assert.Equal(TimeSpan.FromSeconds(15), options.ConnectTimeout);
            Assert.Equal(TimeSpan.FromSeconds(30), options.DefaultCommandTimeout);
            Assert.Equal(TimeSpan.FromSeconds(2), options.CancellationTimeout);
            Assert.Null(options.ApplicationName);
            Assert.True(options.Pooling);
            Assert.Equal(0, options.MinimumPoolSize);
            Assert.Equal(100, options.MaximumPoolSize);
            Assert.Equal(TimeSpan.FromSeconds(180), options.ConnectionIdleTimeout);
            Assert.Equal(TimeSpan.FromSeconds(10), options.ConnectionPruningInterval);
            Assert.True(options.ConnectionReset);
            Assert.False(options.AllowPublicKeyRetrieval);
            Assert.Null(options.ServerRsaPublicKeyFile);
            Assert.Equal(MySqlGuidFormat.Char36, options.GuidFormat);
            Assert.False(options.UseAffectedRows);
            Assert.Equal(64, options.MaxAutoPrepare);
            Assert.False(options.IncludeErrorDetail);
            Assert.False(options.LogParameters);
            Assert.Equal(4096, options.Limits.MaxColumns);
        }
    }

    [Theory]
    [InlineData("Server=h;User ID=u;Foo=1", "Foo")]
    [InlineData("Server=h;User ID=u;Compress=true", "Compress")]
    [InlineData("Server=h;User ID=u;Allow Load Local Infile=true", "Allow Load Local Infile")]
    [InlineData("Server=a,b;User ID=u", "Server")]
    [InlineData("Server=/var/run/mysqld.sock;User ID=u", "Server")]
    [InlineData("Server=h;User ID=u;GuidFormat=LittleEndianBinary16", "GuidFormat")]
    public void Refuses_unknown_and_unsupported_keywords(string connectionString, string keyword)
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => MySqlSourceOptions.Parse(connectionString));
        Assert.Contains(keyword, refused.Message, StringComparison.Ordinal);

        ArgumentException secret = Assert.Throws<ArgumentException>(() =>
            MySqlSourceOptions.Parse($"Password={Secret};{connectionString}")
        );
        Assert.DoesNotContain(Secret, secret.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refusal_after_a_password_never_quotes_it()
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() =>
            MySqlSourceOptions.Parse($"Server=h;User ID=u;Password={Secret};Foo=1")
        );
        Assert.DoesNotContain(Secret, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, refused.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Requires_server_and_user_and_masks_password()
    {
        Assert.Contains(
            "Server",
            Assert.Throws<ArgumentException>(() => MySqlSourceOptions.Parse("User ID=u")).Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "User ID",
            Assert.Throws<ArgumentException>(() => MySqlSourceOptions.Parse("Server=h")).Message,
            StringComparison.Ordinal
        );

        MySqlSourceOptions options = MySqlSourceOptions.Parse($"Server=h;User ID=u;Password={Secret}");
        Assert.Equal(Secret, options.Password);
        Assert.Contains("Password=***", options.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, options.ToString(), StringComparison.Ordinal);

        ArgumentException trusted = Assert.Throws<ArgumentException>(() =>
            MySqlSourceOptions.Parse("Server=h;User ID=u;SslMode=VerifyFull;Trust Server Certificate=true")
        );
        Assert.Contains("Trust Server Certificate", trusted.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ToString_round_trips_every_other_option()
    {
        var options = new MySqlSourceOptions
        {
            Server = "db.example",
            Port = 3310,
            Database = "app;one",
            UserId = "alice",
            SslMode = MySqlSslMode.VerifyCA,
            SslCa = "/certs/ca.pem",
            ConnectTimeout = TimeSpan.FromSeconds(5),
            DefaultCommandTimeout = TimeSpan.FromSeconds(6),
            CancellationTimeout = TimeSpan.FromSeconds(7),
            ApplicationName = " spaced ",
            Pooling = false,
            MinimumPoolSize = 2,
            MaximumPoolSize = 9,
            ConnectionIdleTimeout = TimeSpan.FromSeconds(11),
            ConnectionPruningInterval = TimeSpan.FromSeconds(12),
            ConnectionReset = false,
            AllowPublicKeyRetrieval = true,
            ServerRsaPublicKeyFile = "/k.pem",
            GuidFormat = MySqlGuidFormat.Binary16,
            UseAffectedRows = true,
            MaxAutoPrepare = 3,
            IncludeErrorDetail = true,
            LogParameters = true,
        };

        MySqlSourceOptions back = MySqlSourceOptions.Parse(options.ToString());
        foreach (
            string property in typeof(MySqlSourceOptions)
                .GetProperties()
                .Where(p => p.Name is not (nameof(MySqlSourceOptions.Password) or "Logger" or "Limits"))
                .Select(p => p.Name)
        )
        {
            Assert.Equal(Get(options, property), Get(back, property));
        }
    }

    [Fact]
    public void ToString_prints_a_command_timeout_past_the_grammar_as_none()
    {
        var options = new MySqlSourceOptions
        {
            Server = "h",
            UserId = "u",
            DefaultCommandTimeout = TimeSpan.MaxValue,
        };

        Assert.Equal(TimeSpan.Zero, MySqlSourceOptions.Parse(options.ToString()).DefaultCommandTimeout);
    }

    // A quote inside a quoted value is doubled; a quoted value may hold the separator.
    [Theory]
    [InlineData("Password=\"a\"\"b\"", "a\"b")]
    [InlineData("Password='a''b'", "a'b")]
    [InlineData("Password=\"a;b\"", "a;b")]
    [InlineData("Password='a\"b'", "a\"b")]
    public void Parses_quoted_values(string password, string expected)
    {
        Assert.Equal(expected, MySqlSourceOptions.Parse($"Server=h;User ID=u;{password}").Password);
    }

    [Theory]
    [InlineData("Server=h;User ID=u;Password=\"s3cr3t")]
    [InlineData("Server=h;User ID=u;Password=\"s3cr3t\"x")]
    [InlineData("Server=h;User ID=u;Pooling")]
    [InlineData("Server=h;User ID=u;Port=abc")]
    [InlineData("Server=h;User ID=u;Pooling=maybe")]
    [InlineData("Server=h;User ID=u;SslMode=Bogus")]
    [InlineData("Server=h;User ID=u;Port=0")]
    [InlineData("Server=h;User ID=u;Port=70000")]
    [InlineData("Server=h;User ID=u;Min Pool Size=5;Max Pool Size=2")]
    [InlineData("Server=h;User ID=u;Max Auto Prepare=-1")]
    [InlineData("Server=h;User ID=u;Connection Idle Timeout=-1")]
    public void Refuses_malformed_and_out_of_range_strings(string connectionString)
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => MySqlSourceOptions.Parse(connectionString));
        Assert.DoesNotContain(Secret, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pooled_source_needs_a_maximum_size()
    {
        Assert.Throws<ArgumentException>(() =>
            new MySqlSource(
                new MySqlSourceOptions
                {
                    Server = "h",
                    UserId = "u",
                    Pooling = true,
                    MaximumPoolSize = 0,
                }
            )
        );
    }

    // The source keeps a copy of its options: a setting the copy leaves out reverts to its default without a word.
    [Fact]
    public void Snapshot_copies_every_setting()
    {
        var options = new MySqlSourceOptions();
        var defaults = new MySqlSourceOptions();
        PropertyInfo[] properties = typeof(MySqlSourceOptions).GetProperties(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        );
        foreach (PropertyInfo property in properties)
        {
            property.SetValue(options, Changed(property, property.GetValue(defaults)));
        }

        MySqlSourceOptions copy = options.Snapshot();
        foreach (PropertyInfo property in properties)
        {
            Assert.True(Equals(property.GetValue(options), property.GetValue(copy)), $"Snapshot leaves out {property.Name}");
        }
    }

    private static object Changed(PropertyInfo property, object? value) =>
        property.PropertyType switch
        {
            Type t when t == typeof(string) => $"changed {property.Name}",
            Type t when t == typeof(int) => (int)value! + 7,
            Type t when t == typeof(int?) => 4096,
            Type t when t == typeof(bool) => !(bool)value!,
            Type t when t == typeof(TimeSpan) => (TimeSpan)value! + TimeSpan.FromSeconds(3),
            Type t when t.IsEnum => Enum.GetValues(t).Cast<object>().First(v => !v.Equals(value)),
            Type t when t == typeof(DatabaseLimits) => new DatabaseLimits { MaxColumns = 7 },
            Type t when t == typeof(ISimpleLogger) => new SilentLogger(),
            Type t when t == typeof(Action<ReadOnlyMemory<byte>>) => (Action<ReadOnlyMemory<byte>>)(_ => { }),
            Type t when t == typeof(Func<ValueTask>) => (Func<ValueTask>)(() => ValueTask.CompletedTask),
            _ => throw new NotSupportedException($"No changed value for {property.Name} of {property.PropertyType}."),
        };

    private sealed class SilentLogger : ISimpleLogger
    {
        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => false;

        public void Log(LogLevel level, string message, Exception? exception = null) { }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) { }

        public void Log(LogEvent logEvent) { }
    }

    private static object? Get(MySqlSourceOptions options, string property) =>
        property switch
        {
            nameof(MySqlSourceOptions.Server) => options.Server,
            nameof(MySqlSourceOptions.Port) => options.Port,
            nameof(MySqlSourceOptions.Database) => options.Database,
            nameof(MySqlSourceOptions.UserId) => options.UserId,
            nameof(MySqlSourceOptions.Password) => options.Password,
            nameof(MySqlSourceOptions.SslMode) => options.SslMode,
            nameof(MySqlSourceOptions.SslCa) => options.SslCa,
            nameof(MySqlSourceOptions.TrustServerCertificate) => options.TrustServerCertificate,
            nameof(MySqlSourceOptions.ConnectTimeout) => options.ConnectTimeout,
            nameof(MySqlSourceOptions.DefaultCommandTimeout) => options.DefaultCommandTimeout,
            nameof(MySqlSourceOptions.CancellationTimeout) => options.CancellationTimeout,
            nameof(MySqlSourceOptions.ApplicationName) => options.ApplicationName,
            nameof(MySqlSourceOptions.Pooling) => options.Pooling,
            nameof(MySqlSourceOptions.MinimumPoolSize) => options.MinimumPoolSize,
            nameof(MySqlSourceOptions.MaximumPoolSize) => options.MaximumPoolSize,
            nameof(MySqlSourceOptions.ConnectionIdleTimeout) => options.ConnectionIdleTimeout,
            nameof(MySqlSourceOptions.ConnectionPruningInterval) => options.ConnectionPruningInterval,
            nameof(MySqlSourceOptions.ConnectionReset) => options.ConnectionReset,
            nameof(MySqlSourceOptions.AllowPublicKeyRetrieval) => options.AllowPublicKeyRetrieval,
            nameof(MySqlSourceOptions.ServerRsaPublicKeyFile) => options.ServerRsaPublicKeyFile,
            nameof(MySqlSourceOptions.GuidFormat) => options.GuidFormat,
            nameof(MySqlSourceOptions.UseAffectedRows) => options.UseAffectedRows,
            nameof(MySqlSourceOptions.MaxAutoPrepare) => options.MaxAutoPrepare,
            nameof(MySqlSourceOptions.IncludeErrorDetail) => options.IncludeErrorDetail,
            nameof(MySqlSourceOptions.LogParameters) => options.LogParameters,
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };
}
