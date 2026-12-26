using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Security.Authentication;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Authentication;
using Darkraise.Data.Drivers.SqlServer.ConnectionStrings;
using Darkraise.Logging;

namespace Darkraise.Data.Drivers.SqlServer;

/// <summary>
/// The settings of a <c>SqlServerSource</c>: where the server is, how to authenticate and encrypt the connection, the
/// timeouts and the pool. Build it directly or with <see cref="Parse(string)"/>, which reads Microsoft.Data.SqlClient's
/// keywords.
/// </summary>
[Experimental("DRDATA001")]
public sealed class SqlServerSourceOptions
{
    private static readonly DatabaseLimits DefaultLimits = new() { MaxColumns = 4096 };

    /// <summary>
    /// The server: <c>host</c>, <c>host,port</c> (default port 1433), either with an optional <c>tcp:</c> prefix, or
    /// <c>host\instance,port</c>. An IPv6 address may stand bare or in brackets before <c>,port</c>; <c>.</c> and
    /// <c>(local)</c> mean the local host. Named pipes, shared memory, LocalDB and an instance without a port are not
    /// supported. Required.
    /// </summary>
    public string? DataSource { get; set; }

    /// <summary>The database the session starts in; the login's default database when null.</summary>
    public string? InitialCatalog { get; set; }

    /// <summary>The SQL login to authenticate as. Required unless <see cref="IntegratedSecurity"/> is true.</summary>
    public string? UserId { get; set; }

    /// <summary>The login's password. It never appears in a log line, an exception message or <see cref="ToString"/>.</summary>
    public string? Password { get; set; }

    /// <summary>
    /// Authenticates as the current Windows or Kerberos identity instead of a SQL login. It cannot be combined with
    /// <see cref="UserId"/> or <see cref="Password"/>. Default false.
    /// </summary>
    public bool IntegratedSecurity { get; set; }

    /// <summary>How the connection is encrypted. Default <see cref="SqlServerEncrypt.Mandatory"/>.</summary>
    public SqlServerEncrypt Encrypt { get; set; } = SqlServerEncrypt.Mandatory;

    /// <summary>
    /// Accepts any server certificate without validation. It cannot be combined with
    /// <see cref="SqlServerEncrypt.Strict"/>. Default false.
    /// </summary>
    public bool TrustServerCertificate { get; set; }

    /// <summary>The host name the server's certificate must carry, when it differs from the host of <see cref="DataSource"/>.</summary>
    public string? HostNameInCertificate { get; set; }

    /// <summary>
    /// The path of a certificate file the server's certificate must equal byte for byte, in place of chain and host name
    /// validation.
    /// </summary>
    public string? ServerCertificate { get; set; }

    /// <summary>The path of a PEM file of CA certificates that replaces the system trust store when given.</summary>
    public string? RootCertificate { get; set; }

    /// <summary>
    /// The service principal name integrated authentication asks for; by default <c>MSSQLSvc/&lt;fully qualified
    /// host&gt;:&lt;port&gt;</c>.
    /// </summary>
    public string? ServerSpn { get; set; }

    /// <summary>How long opening a connection may take; zero means no limit. Default 15 seconds.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>How long a command may wait for the server; zero means no limit. Default 30 seconds.</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The program name the server reports for the session. Default <c>Darkraise.Data</c>.</summary>
    public string? ApplicationName { get; set; } = "Darkraise.Data";

    /// <summary>The client host name the server reports for the session. Default the machine's name.</summary>
    public string? WorkstationId { get; set; } = Environment.MachineName;

    /// <summary>The session's language; the login's default language when null.</summary>
    public string? CurrentLanguage { get; set; }

    /// <summary>The TDS packet size asked of the server, 512 to 32,768 bytes. Default 8,000.</summary>
    public int PacketSize { get; set; } = 8000;

    /// <summary>Whether connections are pooled. Default true.</summary>
    public bool Pooling { get; set; } = true;

    /// <summary>The idle connections the pool keeps open. Default 0.</summary>
    public int MinPoolSize { get; set; }

    /// <summary>The most connections the pool opens. Default 100.</summary>
    public int MaxPoolSize { get; set; } = 100;

    /// <summary>How long a connection may live before the pool closes it; zero means no limit. Default zero.</summary>
    public TimeSpan ConnectionLifetime { get; set; }

    /// <summary>
    /// How long a cancellation, or the disposal of a reader that has not reached its end, waits for the server to
    /// acknowledge it; zero means no bound. Default 2 seconds.
    /// </summary>
    public TimeSpan CancellationTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How long an idle connection above the minimum stays open. Default 300 seconds.</summary>
    public TimeSpan ConnectionIdleTimeout { get; set; } = TimeSpan.FromSeconds(300);

    /// <summary>How often the pool closes idle connections past their timeout. Default 10 seconds.</summary>
    public TimeSpan ConnectionPruningInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Whether a server error carries the server's text, which can quote values. Default false.</summary>
    public bool IncludeErrorDetail { get; set; }

    /// <summary>Whether parameter values appear in log lines. Default false.</summary>
    public bool LogParameters { get; set; }

    /// <summary>The logger the source writes to, or null for none.</summary>
    public ISimpleLogger? Logger { get; set; }

    /// <summary>
    /// The caps on what the server may declare. The default allows 4,096 columns, SQL Server's limit for a
    /// <c>SELECT</c> list.
    /// </summary>
    public DatabaseLimits Limits { get; set; } = DefaultLimits;

    // The parsed DataSource; throws ArgumentException for a form the driver does not support.
    internal ServerAddress Address => ServerAddress.Parse(DataSource ?? throw Invalid("Data Source is required."));

    // Called once per write with the TDS packets written, before TLS encrypts them.
    internal Action<ReadOnlyMemory<byte>>? WriteObserver { get; set; }

    // The socket's send and receive buffer sizes, set before it connects.
    internal int? SocketBufferSizeForTest { get; set; }

    // The clock of the pool and of the connection-age check.
    internal TimeProvider? TimeForTest { get; set; }

    // Replaces the TLS versions the driver offers.
    internal SslProtocols? TlsProtocolsForTest { get; set; }

    // Replaces the Negotiate authenticator an integrated login creates for the SPN it is given.
    internal Func<string, IIntegratedAuthenticator>? AuthenticatorFactory { get; set; }

    // Replaces DNS: resolves the host to the endpoints tried in order, each with its own port, so a test can put a closed
    // port beside a listening one.
    internal Func<string, CancellationToken, ValueTask<IPEndPoint[]>>? ResolverForTest { get; set; }

    /// <summary>
    /// Parses a Microsoft.Data.SqlClient keyword string (<c>Data Source=h,1433;User ID=u;…</c>), its aliases included. A
    /// failure, including a SqlClient keyword or value this driver does not support, throws
    /// <see cref="ArgumentException"/> naming the keyword, never the string or a value.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The options it describes.</returns>
    public static SqlServerSourceOptions Parse(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        SqlServerSourceOptions options = ConnectionStringParser.Parse(connectionString);
        options.Validate();
        return options;
    }

    /// <summary>
    /// The options as a keyword string, the password shown as <c>***</c>. A timeout is written in whole seconds, a
    /// sub-second remainder rounded up, so a non-zero timeout never reads back as zero.
    /// </summary>
    /// <returns>The keyword string.</returns>
    public override string ToString()
    {
        var defaults = new SqlServerSourceOptions();
        var text = new StringBuilder();
        Append(text, SqlServerKeyword.DataSource, DataSource);
        Append(text, SqlServerKeyword.InitialCatalog, InitialCatalog);
        Append(text, SqlServerKeyword.UserId, UserId);
        if (Password is not null)
        {
            Append(text, SqlServerKeyword.Password, "***");
        }

        AppendChanged(text, SqlServerKeyword.IntegratedSecurity, IntegratedSecurity, defaults.IntegratedSecurity);
        Append(text, SqlServerKeyword.Encrypt, Encrypt.ToString());
        AppendChanged(text, SqlServerKeyword.TrustServerCertificate, TrustServerCertificate, defaults.TrustServerCertificate);
        Append(text, SqlServerKeyword.HostNameInCertificate, HostNameInCertificate);
        Append(text, SqlServerKeyword.ServerCertificate, ServerCertificate);
        Append(text, SqlServerKeyword.RootCertificate, RootCertificate);
        Append(text, SqlServerKeyword.ServerSpn, ServerSpn);
        AppendChanged(text, SqlServerKeyword.ConnectTimeout, ConnectTimeout, defaults.ConnectTimeout);
        // Parse reads whole seconds as an int; a longer timeout already means none, which 0 writes.
        TimeSpan commandTimeout = CommandTimeout.TotalSeconds > int.MaxValue ? TimeSpan.Zero : CommandTimeout;
        AppendChanged(text, SqlServerKeyword.CommandTimeout, commandTimeout, defaults.CommandTimeout);
        if (ApplicationName != defaults.ApplicationName)
        {
            Append(text, SqlServerKeyword.ApplicationName, ApplicationName);
        }

        if (WorkstationId != defaults.WorkstationId)
        {
            Append(text, SqlServerKeyword.WorkstationId, WorkstationId);
        }

        Append(text, SqlServerKeyword.CurrentLanguage, CurrentLanguage);
        AppendChanged(text, SqlServerKeyword.PacketSize, PacketSize, defaults.PacketSize);
        AppendChanged(text, SqlServerKeyword.Pooling, Pooling, defaults.Pooling);
        AppendChanged(text, SqlServerKeyword.MinPoolSize, MinPoolSize, defaults.MinPoolSize);
        AppendChanged(text, SqlServerKeyword.MaxPoolSize, MaxPoolSize, defaults.MaxPoolSize);
        AppendChanged(text, SqlServerKeyword.ConnectionLifetime, ConnectionLifetime, defaults.ConnectionLifetime);
        AppendChanged(text, SqlServerKeyword.CancellationTimeout, CancellationTimeout, defaults.CancellationTimeout);
        AppendChanged(text, SqlServerKeyword.ConnectionIdleTimeout, ConnectionIdleTimeout, defaults.ConnectionIdleTimeout);
        AppendChanged(
            text,
            SqlServerKeyword.ConnectionPruningInterval,
            ConnectionPruningInterval,
            defaults.ConnectionPruningInterval
        );
        AppendChanged(text, SqlServerKeyword.IncludeErrorDetail, IncludeErrorDetail, defaults.IncludeErrorDetail);
        AppendChanged(text, SqlServerKeyword.LogParameters, LogParameters, defaults.LogParameters);
        return text.ToString();
    }

    // Checks what no single keyword can: required settings, combinations and ranges. Each message names keywords only.
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(DataSource))
        {
            throw Invalid("Data Source is required.");
        }

        _ = ServerAddress.Parse(DataSource);
        if (IntegratedSecurity)
        {
            if (!string.IsNullOrEmpty(UserId) || Password is not null)
            {
                throw Invalid("Integrated Security=true cannot be combined with User ID or Password.");
            }
        }
        else if (string.IsNullOrEmpty(UserId))
        {
            throw Invalid("User ID is required unless Integrated Security=true.");
        }

        if (!Enum.IsDefined(Encrypt))
        {
            throw Invalid("Encrypt is not a defined mode.");
        }

        if (Encrypt == SqlServerEncrypt.Strict && TrustServerCertificate)
        {
            throw Invalid(
                "Encrypt=Strict always validates the server certificate and cannot be combined with Trust Server Certificate=true."
            );
        }

        if (ServerCertificate is not null && TrustServerCertificate)
        {
            throw Invalid(
                "Server Certificate pins the server's certificate and cannot be combined with Trust Server Certificate=true, which would accept any certificate."
            );
        }

        if (PacketSize is < 512 or > 32768)
        {
            throw Invalid($"{KeywordTable.Name(SqlServerKeyword.PacketSize)} is outside 512 to 32768.");
        }

        TimerBound(ConnectTimeout, SqlServerKeyword.ConnectTimeout);
        NotNegative(CommandTimeout, SqlServerKeyword.CommandTimeout);
        TimerBound(CancellationTimeout, SqlServerKeyword.CancellationTimeout);
        WholeSeconds(ConnectionIdleTimeout, SqlServerKeyword.ConnectionIdleTimeout);
        WholeSeconds(ConnectionLifetime, SqlServerKeyword.ConnectionLifetime);
        TimerBound(ConnectionPruningInterval, SqlServerKeyword.ConnectionPruningInterval);
        if (MinPoolSize < 0 || MaxPoolSize < 0 || MinPoolSize > MaxPoolSize)
        {
            throw Invalid("Min Pool Size and Max Pool Size must not be negative, and the minimum must not exceed the maximum.");
        }

        if (Limits is null)
        {
            throw Invalid("Limits is null.");
        }
    }

    private static void NotNegative(TimeSpan value, SqlServerKeyword keyword)
    {
        if (value < TimeSpan.Zero)
        {
            throw Invalid($"{KeywordTable.Name(keyword)} is negative.");
        }
    }

    // ToString writes whole seconds, which Parse reads as an int; the pool compares these with a connection's age
    // rather than arming a timer with them.
    private static void WholeSeconds(TimeSpan value, SqlServerKeyword keyword)
    {
        NotNegative(value, keyword);
        if (Math.Ceiling(value.TotalSeconds) > int.MaxValue)
        {
            throw Invalid($"{KeywordTable.Name(keyword)} is longer than {int.MaxValue} seconds.");
        }
    }

    // Timers and CancellationTokenSource.CancelAfter refuse a delay above uint.MaxValue - 1 milliseconds (about 49.7
    // days); Command Timeout is exempt because each command treats a longer bound as none.
    private static void TimerBound(TimeSpan value, SqlServerKeyword keyword)
    {
        NotNegative(value, keyword);
        if (value.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw Invalid($"{KeywordTable.Name(keyword)} is longer than 49 days.");
        }
    }

    private static ArgumentException Invalid(string message) => new(message);

    // The source keeps this copy, so a later change to the caller's options cannot bypass Validate. DatabaseLimits is
    // immutable and shared.
    internal SqlServerSourceOptions Snapshot() =>
        new()
        {
            DataSource = DataSource,
            InitialCatalog = InitialCatalog,
            UserId = UserId,
            Password = Password,
            IntegratedSecurity = IntegratedSecurity,
            Encrypt = Encrypt,
            TrustServerCertificate = TrustServerCertificate,
            HostNameInCertificate = HostNameInCertificate,
            ServerCertificate = ServerCertificate,
            RootCertificate = RootCertificate,
            ServerSpn = ServerSpn,
            ConnectTimeout = ConnectTimeout,
            CommandTimeout = CommandTimeout,
            ApplicationName = ApplicationName,
            WorkstationId = WorkstationId,
            CurrentLanguage = CurrentLanguage,
            PacketSize = PacketSize,
            Pooling = Pooling,
            MinPoolSize = MinPoolSize,
            MaxPoolSize = MaxPoolSize,
            ConnectionLifetime = ConnectionLifetime,
            CancellationTimeout = CancellationTimeout,
            ConnectionIdleTimeout = ConnectionIdleTimeout,
            ConnectionPruningInterval = ConnectionPruningInterval,
            IncludeErrorDetail = IncludeErrorDetail,
            LogParameters = LogParameters,
            Logger = Logger,
            Limits = Limits,
            WriteObserver = WriteObserver,
            SocketBufferSizeForTest = SocketBufferSizeForTest,
            TimeForTest = TimeForTest,
            TlsProtocolsForTest = TlsProtocolsForTest,
            ResolverForTest = ResolverForTest,
            AuthenticatorFactory = AuthenticatorFactory,
        };

    private static void AppendChanged<T>(StringBuilder text, SqlServerKeyword keyword, T value, T defaultValue)
        where T : IEquatable<T>
    {
        if (!value.Equals(defaultValue))
        {
            Append(text, keyword, Format(value));
        }
    }

    private static void Append(StringBuilder text, SqlServerKeyword keyword, string? value)
    {
        if (value is null)
        {
            return;
        }

        if (text.Length > 0)
        {
            text.Append(';');
        }

        text.Append(KeywordTable.Name(keyword)).Append('=');
        bool quote =
            value.Length == 0
            || char.IsWhiteSpace(value[0])
            || value[0] == '='
            || char.IsWhiteSpace(value[^1])
            || value.AsSpan().IndexOfAny(";\"'") >= 0;
        if (quote)
        {
            text.Append('"').Append(value.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }
        else
        {
            text.Append(value);
        }
    }

    private static string Format<T>(T value) =>
        value switch
        {
            bool flag => flag ? "true" : "false",
            int number => number.ToString(CultureInfo.InvariantCulture),
            TimeSpan span => ((long)Math.Ceiling(span.TotalSeconds)).ToString(CultureInfo.InvariantCulture),
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        };
}

// The server a DataSource names: the host without brackets, the TCP port and the instance name sent in pre-login.
internal readonly record struct ServerAddress(string Host, int Port, string? Instance)
{
    private const int DefaultPort = 1433;

    // Each failure names the unsupported form and never the value.
    public static ServerAddress Parse(string dataSource)
    {
        ReadOnlySpan<char> text = dataSource.AsSpan().Trim();
        foreach ((string prefix, string form) in RefusedPrefixes)
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"Data Source uses {form}, which this driver does not support; give host,port over TCP."
                );
            }
        }

        if (text.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[4..].TrimStart();
        }

        ReadOnlySpan<char> host;
        ReadOnlySpan<char> port = default;
        bool hasPort = false;
        if (text.StartsWith("["))
        {
            int close = text.IndexOf(']');
            if (close < 0)
            {
                throw new ArgumentException("Data Source has an IPv6 address with no closing ']'.");
            }

            host = text[1..close];
            ReadOnlySpan<char> rest = text[(close + 1)..].Trim();
            if (rest.Length > 0)
            {
                if (rest[0] != ',')
                {
                    throw new ArgumentException("Data Source has text after an IPv6 address other than ,port.");
                }

                port = rest[1..];
                hasPort = true;
            }
        }
        else
        {
            int comma = text.LastIndexOf(',');
            if (comma >= 0)
            {
                port = text[(comma + 1)..];
                hasPort = true;
                text = text[..comma];
            }

            host = text;
        }

        string? instance = null;
        int backslash = host.IndexOf('\\');
        if (backslash >= 0)
        {
            instance = host[(backslash + 1)..].Trim().ToString();
            host = host[..backslash];
            if (instance.Length == 0)
            {
                throw new ArgumentException("Data Source has an empty instance name.");
            }

            if (!hasPort)
            {
                throw new ArgumentException(
                    "Data Source names an instance without a port; this driver does not ask SQL Browser, so give host\\instance,port."
                );
            }
        }

        host = host.Trim();
        if (host.Length == 0)
        {
            throw new ArgumentException("Data Source has no host.");
        }

        int number = DefaultPort;
        if (
            hasPort
            && (
                !int.TryParse(port.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number)
                || number is < 1 or > 65535
            )
        )
        {
            throw new ArgumentException("Data Source has a port that is not a number from 1 to 65535.");
        }

        string name = host is "." || host.Equals("(local)", StringComparison.OrdinalIgnoreCase) ? "localhost" : host.ToString();
        return new ServerAddress(name, number, instance);
    }

    private static readonly (string Prefix, string Form)[] RefusedPrefixes =
    [
        ("np:", "the np: (named pipes) form"),
        ("lpc:", "the lpc: (shared memory) form"),
        ("admin:", "the admin: (dedicated administrator connection) form"),
        ("(localdb)", "the (localdb) form"),
    ];
}
