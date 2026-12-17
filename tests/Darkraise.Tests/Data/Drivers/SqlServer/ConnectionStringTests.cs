using System.Reflection;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class ConnectionStringTests
{
    private const string Secret = "s3cr3t-Pw";

    private static ArgumentException Fails(string connectionString) =>
        Assert.Throws<ArgumentException>(() => SqlServerSourceOptions.Parse(connectionString));

    private static void AssertSameOptions(SqlServerSourceOptions expected, SqlServerSourceOptions actual)
    {
        foreach (
            PropertyInfo property in typeof(SqlServerSourceOptions).GetProperties(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            )
        )
        {
            Assert.True(
                Equals(property.GetValue(expected), property.GetValue(actual)),
                $"{property.Name} differs: {property.GetValue(expected)} and {property.GetValue(actual)}"
            );
        }
    }

    [Fact]
    public void Canonical_and_aliases_agree()
    {
        SqlServerSourceOptions canonical = SqlServerSourceOptions.Parse(
            "Data Source=h,1500;Initial Catalog=d;User ID=u;Password=p;Integrated Security=false"
        );
        SqlServerSourceOptions aliases = SqlServerSourceOptions.Parse(
            "Server=h,1500;Database=d;UID=u;PWD=p;Trusted_Connection=false"
        );

        AssertSameOptions(canonical, aliases);
        Assert.Equal("h,1500", canonical.DataSource);
        Assert.Equal("d", canonical.InitialCatalog);
        Assert.Equal("u", canonical.UserId);
        Assert.Equal("p", canonical.Password);
        Assert.Equal("h", SqlServerSourceOptions.Parse("DataSource=h;User ID=u").DataSource);

        foreach (
            (string keyword, string value, Func<SqlServerSourceOptions, object?> read, object expected) in new (
                string,
                string,
                Func<SqlServerSourceOptions, object?>,
                object
            )[]
            {
                ("Address", "h", o => o.DataSource, "h"),
                ("Addr", "h", o => o.DataSource, "h"),
                ("Network Address", "h", o => o.DataSource, "h"),
                ("User", "u2", o => o.UserId, "u2"),
                ("Connection Timeout", "7", o => o.ConnectTimeout, TimeSpan.FromSeconds(7)),
                ("Timeout", "7", o => o.ConnectTimeout, TimeSpan.FromSeconds(7)),
                ("ConnectTimeout", "7", o => o.ConnectTimeout, TimeSpan.FromSeconds(7)),
                ("App", "a", o => o.ApplicationName, "a"),
                ("WSID", "w", o => o.WorkstationId, "w"),
                ("Language", "us_english", o => o.CurrentLanguage, "us_english"),
                ("ServerSPN", "MSSQLSvc/h:1433", o => o.ServerSpn, "MSSQLSvc/h:1433"),
                ("Load Balance Timeout", "60", o => o.ConnectionLifetime, TimeSpan.FromSeconds(60)),
                ("Connection Lifetime", "60", o => o.ConnectionLifetime, TimeSpan.FromSeconds(60)),
                ("Trust Server Certificate", "true", o => o.TrustServerCertificate, true),
                ("TrustServerCertificate", "yes", o => o.TrustServerCertificate, true),
                ("HostNameInCertificate", "db.example", o => o.HostNameInCertificate, "db.example"),
                ("Server Certificate", "/c/server.crt", o => o.ServerCertificate, "/c/server.crt"),
                ("Root Certificate", "/c/ca.crt", o => o.RootCertificate, "/c/ca.crt"),
                ("PacketSize", "4096", o => o.PacketSize, 4096),
                ("Min Pool Size", "2", o => o.MinPoolSize, 2),
                ("Max Pool Size", "20", o => o.MaxPoolSize, 20),
                ("Pooling", "false", o => o.Pooling, false),
                ("Cancellation Timeout", "5", o => o.CancellationTimeout, TimeSpan.FromSeconds(5)),
                ("Connection Idle Timeout", "60", o => o.ConnectionIdleTimeout, TimeSpan.FromSeconds(60)),
                ("Connection Pruning Interval", "3", o => o.ConnectionPruningInterval, TimeSpan.FromSeconds(3)),
                ("Include Error Detail", "true", o => o.IncludeErrorDetail, true),
                ("Log Parameters", "true", o => o.LogParameters, true),
            }
        )
        {
            string text = keyword is "Address" or "Addr" or "Network Address" ? "" : "Data Source=h;";
            SqlServerSourceOptions parsed = SqlServerSourceOptions.Parse($"{text}User ID=u;{keyword}={value}");
            Assert.Equal(expected, read(parsed));
        }
    }

    [Fact]
    public void Value_grammar()
    {
        Assert.Equal("a;b'c", SqlServerSourceOptions.Parse("Data Source=h;User ID=u;Password='a;b''c'").Password);
        Assert.Equal("x\"y", SqlServerSourceOptions.Parse("Data Source=h;User ID=u;Password=\"x\"\"y\"").Password);
        Assert.Equal("h", SqlServerSourceOptions.Parse("Data Source = h ;User ID=u").DataSource);
        Assert.Equal("second", SqlServerSourceOptions.Parse("Data Source=h;User ID=first;UID=second").UserId);
        Assert.Equal("h2", SqlServerSourceOptions.Parse("Data Source=h1;User ID=u;Server=h2").DataSource);
    }

    [Fact]
    public void Server_forms()
    {
        foreach (
            (string server, ServerAddress expected) in new[]
            {
                ("h", new ServerAddress("h", 1433, null)),
                ("tcp:h,1500", new ServerAddress("h", 1500, null)),
                ("h\\inst,1500", new ServerAddress("h", 1500, "inst")),
                (".", new ServerAddress("localhost", 1433, null)),
                ("(local)", new ServerAddress("localhost", 1433, null)),
                ("[::1],1500", new ServerAddress("::1", 1500, null)),
                ("::1", new ServerAddress("::1", 1433, null)),
                ("tcp:.,1500", new ServerAddress("localhost", 1500, null)),
            }
        )
        {
            Assert.Equal(expected, SqlServerSourceOptions.Parse($"Data Source={server};User ID=u").Address);
        }

        foreach (
            (string server, string form) in new[]
            {
                ("h\\inst", "instance"),
                ("np:h", "np:"),
                ("lpc:h", "lpc:"),
                ("admin:h", "admin:"),
                ("(localdb)\\x", "(localdb)"),
                ("h,0", "port"),
                ("h,65536", "port"),
                ("h,x", "port"),
            }
        )
        {
            ArgumentException exception = Fails($"Data Source={server};User ID=u");
            Assert.Contains(form, exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Unsupported_keywords_throw()
    {
        foreach (
            (string element, string named) in new[]
            {
                ("Failover Partner=x", "Failover Partner"),
                ("AttachDBFilename=x", "AttachDbFilename"),
                ("User Instance=true", "User Instance"),
                ("Network Library=dbmssocn", "Network Library"),
                ("Transparent Network IP Resolution=false", "Transparent Network IP Resolution"),
                ("Pool Blocking Period=Auto", "Pool Blocking Period"),
                ("IP Address Preference=IPv4First", "IP Address Preference"),
                ("Bogus=1", "Bogus"),
            }
        )
        {
            Assert.Contains(named, Fails($"Data Source=h;User ID=u;{element}").Message, StringComparison.Ordinal);
        }

        foreach (
            (string keyword, string refused, string harmless, string named) in new[]
            {
                ("MultipleActiveResultSets", "true", "false", "Multiple Active Result Sets"),
                ("Authentication", "ActiveDirectoryIntegrated", "SqlPassword", "Authentication"),
                ("Enlist", "true", "false", "Enlist"),
                ("ConnectRetryCount", "1", "0", "Connect Retry Count"),
                ("Application Intent", "ReadOnly", "ReadWrite", "Application Intent"),
                ("Column Encryption Setting", "Enabled", "Disabled", "Column Encryption Setting"),
                ("MultiSubnetFailover", "true", "false", "Multi Subnet Failover"),
            }
        )
        {
            string message = Fails($"Data Source=h;User ID=u;{keyword}={refused}").Message;
            Assert.Contains(named, message, StringComparison.Ordinal);
            Assert.Contains(harmless, message, StringComparison.OrdinalIgnoreCase);
            AssertSameOptions(
                SqlServerSourceOptions.Parse("Data Source=h;User ID=u"),
                SqlServerSourceOptions.Parse($"Data Source=h;User ID=u;{keyword}={harmless}")
            );
        }
    }

    [Fact]
    public void Values_checked()
    {
        Assert.Contains("Packet Size", Fails("Data Source=h;User ID=u;Packet Size=511").Message, StringComparison.Ordinal);
        Assert.Contains("Packet Size", Fails("Data Source=h;User ID=u;Packet Size=32769").Message, StringComparison.Ordinal);
        Assert.Equal(512, SqlServerSourceOptions.Parse("Data Source=h;User ID=u;Packet Size=512").PacketSize);
        Assert.Equal(32768, SqlServerSourceOptions.Parse("Data Source=h;User ID=u;Packet Size=32768").PacketSize);
        Assert.Equal(TimeSpan.Zero, SqlServerSourceOptions.Parse("Data Source=h;User ID=u;Connect Timeout=0").ConnectTimeout);
        Assert.Equal(TimeSpan.Zero, SqlServerSourceOptions.Parse("Data Source=h;User ID=u;Command Timeout=0").CommandTimeout);
        Assert.Contains("Command Timeout", Fails("Data Source=h;User ID=u;Command Timeout=-1").Message, StringComparison.Ordinal);
        Assert.Contains("Connect Timeout", Fails("Data Source=h;User ID=u;Connect Timeout=x").Message, StringComparison.Ordinal);

        foreach (
            (string value, SqlServerEncrypt expected) in new[]
            {
                ("true", SqlServerEncrypt.Mandatory),
                ("yes", SqlServerEncrypt.Mandatory),
                ("Mandatory", SqlServerEncrypt.Mandatory),
                ("false", SqlServerEncrypt.Optional),
                ("no", SqlServerEncrypt.Optional),
                ("optional", SqlServerEncrypt.Optional),
                ("strict", SqlServerEncrypt.Strict),
            }
        )
        {
            Assert.Equal(expected, SqlServerSourceOptions.Parse($"Data Source=h;User ID=u;Encrypt={value}").Encrypt);
        }
        Assert.Contains("Encrypt", Fails("Data Source=h;User ID=u;Encrypt=maybe").Message, StringComparison.Ordinal);

        string strictTrust = Fails("Data Source=h;User ID=u;Encrypt=Strict;TrustServerCertificate=true").Message;
        Assert.Contains("Encrypt", strictTrust, StringComparison.Ordinal);
        Assert.Contains("Trust Server Certificate", strictTrust, StringComparison.Ordinal);

        Assert.True(SqlServerSourceOptions.Parse("Data Source=h;Integrated Security=SSPI").IntegratedSecurity);
        Assert.True(SqlServerSourceOptions.Parse("Data Source=h;Integrated Security=true").IntegratedSecurity);
        string integratedUser = Fails("Data Source=h;Integrated Security=true;User ID=u").Message;
        Assert.Contains("Integrated Security", integratedUser, StringComparison.Ordinal);
        Assert.Contains("User ID", integratedUser, StringComparison.Ordinal);
        Assert.Contains(
            "Integrated Security",
            Fails("Data Source=h;Integrated Security=true;Password=p").Message,
            StringComparison.Ordinal
        );
        Assert.Contains("Data Source", Fails("User ID=u").Message, StringComparison.Ordinal);
        Assert.Contains("User ID", Fails("Data Source=h").Message, StringComparison.Ordinal);
        Assert.Contains(
            "Min Pool Size",
            Fails("Data Source=h;User ID=u;Min Pool Size=5;Max Pool Size=2").Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Options_validated_like_strings()
    {
        Assert.Throws<ArgumentException>(() =>
            new SqlServerSourceOptions
            {
                DataSource = "h",
                UserId = "u",
                PacketSize = 100,
            }.Validate()
        );
        Assert.Throws<ArgumentException>(() => new SqlServerSourceOptions { UserId = "u" }.Validate());
        Assert.Throws<ArgumentException>(() =>
            new SqlServerSourceOptions
            {
                DataSource = "h",
                UserId = "u",
                Encrypt = SqlServerEncrypt.Strict,
                TrustServerCertificate = true,
            }.Validate()
        );
        new SqlServerSourceOptions { DataSource = "h", UserId = "u" }.Validate();
    }

    [Fact]
    public void No_secret_in_messages()
    {
        foreach (
            string failing in new[]
            {
                "Data Source=h\\inst",
                "Data Source=np:h",
                "Failover Partner=x;Data Source=h",
                "Bogus=1;Data Source=h",
                "MultipleActiveResultSets=true;Data Source=h",
                "Authentication=ActiveDirectoryIntegrated;Data Source=h",
                "Packet Size=511;Data Source=h",
                "Encrypt=Strict;TrustServerCertificate=true;Data Source=h",
                "Integrated Security=true;Data Source=h",
                "Encrypt=maybe;Data Source=h",
                "Data Source=h;Connect Timeout=x",
                "User ID=u",
            }
        )
        {
            foreach (string password in new[] { $"Password={Secret}", $"Password='{Secret}'", $"PWD={Secret};x" })
            {
                ArgumentException exception = Assert.Throws<ArgumentException>(() =>
                    SqlServerSourceOptions.Parse($"User ID=u;{password};{failing}")
                );
                Assert.DoesNotContain(Secret, exception.Message, StringComparison.Ordinal);
            }
        }

        Assert.DoesNotContain(Secret, Fails($"Data Source=h;User ID=u;Password={Secret}x;y=z").Message, StringComparison.Ordinal);

        SqlServerSourceOptions options = SqlServerSourceOptions.Parse(
            $"Data Source=h;User ID=u;Password={Secret};Persist Security Info=true"
        );
        Assert.Equal(Secret, options.Password);
        string printed = options.ToString();
        Assert.Contains("Password=***", printed, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, printed, StringComparison.Ordinal);
        AssertSameOptions(options, SqlServerSourceOptions.Parse($"Data Source=h;User ID=u;Password={Secret}"));
    }

    [Fact]
    public void ToString_reads_back()
    {
        SqlServerSourceOptions options = SqlServerSourceOptions.Parse(
            "Data Source=tcp:h\\inst,1500;Initial Catalog='a;b';User ID=u;Encrypt=Strict;Packet Size=4096;"
                + "Connect Timeout=0;Command Timeout=45;Max Pool Size=7;Root Certificate=/c/ca.crt;Log Parameters=true"
        );

        SqlServerSourceOptions read = SqlServerSourceOptions.Parse(options.ToString());

        AssertSameOptions(options, read);
    }

    [Fact]
    public void ToString_prints_a_command_timeout_past_the_grammar_as_none()
    {
        var options = new SqlServerSourceOptions
        {
            DataSource = "h",
            UserId = "u",
            CommandTimeout = TimeSpan.MaxValue,
        };

        Assert.Equal(TimeSpan.Zero, SqlServerSourceOptions.Parse(options.ToString()).CommandTimeout);
    }

    [Fact]
    public void Defaults()
    {
        SqlServerSourceOptions options = SqlServerSourceOptions.Parse("Data Source=h;User ID=u");

        Assert.Equal(SqlServerEncrypt.Mandatory, options.Encrypt);
        Assert.Equal(8000, options.PacketSize);
        Assert.Equal(TimeSpan.FromSeconds(15), options.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), options.CommandTimeout);
        Assert.Equal(100, options.MaxPoolSize);
        Assert.Equal(0, options.MinPoolSize);
        Assert.True(options.Pooling);
        Assert.Equal(TimeSpan.Zero, options.ConnectionLifetime);
        Assert.Equal(TimeSpan.FromSeconds(300), options.ConnectionIdleTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), options.ConnectionPruningInterval);
        Assert.Equal(TimeSpan.FromSeconds(2), options.CancellationTimeout);
        Assert.Equal("Darkraise.Data", options.ApplicationName);
        Assert.Equal(Environment.MachineName, options.WorkstationId);
        Assert.Equal(4096, options.Limits.MaxColumns);
        Assert.False(options.IntegratedSecurity);
        Assert.False(options.TrustServerCertificate);
        Assert.False(options.IncludeErrorDetail);
        Assert.False(options.LogParameters);
        Assert.Null(options.InitialCatalog);
        Assert.Null(options.Password);
    }
}
