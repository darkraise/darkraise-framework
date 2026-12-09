using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.MySql.ConnectionStrings;
using Darkraise.Logging;

namespace Darkraise.Data.Drivers.MySql;

/// <summary>
/// The settings of a <c>MySqlSource</c>: where the server is, how to authenticate and secure the connection, the
/// timeouts and the pool. Build it directly or with <see cref="Parse(string)"/>.
/// </summary>
[Experimental("DRDATA001")]
public sealed class MySqlSourceOptions
{
    /// <summary>The server's host name or IP address. Required.</summary>
    public string? Server { get; set; }

    /// <summary>The server's TCP port. Default 3306.</summary>
    public int Port { get; set; } = 3306;

    /// <summary>The default database of the session; none when null.</summary>
    public string? Database { get; set; }

    /// <summary>The user to authenticate as. Required.</summary>
    public string? UserId { get; set; }

    /// <summary>The user's password. It never appears in a log line, an exception message or <see cref="ToString"/>.</summary>
    public string? Password { get; set; }

    /// <summary>Whether TLS is used and how the certificate is validated. Default <see cref="MySqlSslMode.Required"/>.</summary>
    public MySqlSslMode SslMode { get; set; } = MySqlSslMode.Required;

    /// <summary>The path of a PEM file of CA certificates that replaces the system trust store when given.</summary>
    public string? SslCa { get; set; }

    /// <summary>
    /// Accepts any server certificate without validation. It cannot be combined with
    /// <see cref="MySqlSslMode.VerifyCA"/> or <see cref="MySqlSslMode.VerifyFull"/>.
    /// </summary>
    public bool TrustServerCertificate { get; set; }

    /// <summary>How long opening a connection may take. Default 15 seconds.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>How long each wait for the server during a command may take; zero means none. Default 30 seconds.</summary>
    public TimeSpan DefaultCommandTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a cancellation, or the disposal of a reader that has not reached its end, waits for the server to answer;
    /// zero means no bound. Default 2 seconds.
    /// </summary>
    public TimeSpan CancellationTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The program name the server reports for the session.</summary>
    public string? ApplicationName { get; set; }

    /// <summary>Whether connections are pooled. Default true.</summary>
    public bool Pooling { get; set; } = true;

    /// <summary>The idle connections the pool keeps open. Default 0.</summary>
    public int MinimumPoolSize { get; set; }

    /// <summary>The most connections the pool opens. Default 100.</summary>
    public int MaximumPoolSize { get; set; } = 100;

    /// <summary>How long an idle connection above the minimum stays open. Default 180 seconds.</summary>
    public TimeSpan ConnectionIdleTimeout { get; set; } = TimeSpan.FromSeconds(180);

    /// <summary>How often the pool closes idle connections past their timeout. Default 10 seconds.</summary>
    public TimeSpan ConnectionPruningInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Whether a pooled connection's session state is reset before it is rented again. Default true.</summary>
    public bool ConnectionReset { get; set; } = true;

    /// <summary>
    /// Whether the client may ask the server for its RSA public key to send the password over a plaintext connection.
    /// Default false: a key fetched over plaintext can be replaced on the way.
    /// </summary>
    public bool AllowPublicKeyRetrieval { get; set; }

    /// <summary>The path of the server's RSA public key in PEM, used to send the password over a plaintext connection.</summary>
    public string? ServerRsaPublicKeyFile { get; set; }

    /// <summary>How a <see cref="Guid"/> is stored. Default <see cref="MySqlGuidFormat.Char36"/>.</summary>
    public MySqlGuidFormat GuidFormat { get; set; } = MySqlGuidFormat.Char36;

    /// <summary>
    /// Whether an <c>UPDATE</c> reports the rows it changed rather than the rows it matched. Default false, as in
    /// MySqlConnector.
    /// </summary>
    public bool UseAffectedRows { get; set; }

    /// <summary>The most statements each connection keeps prepared. Default 64.</summary>
    public int MaxAutoPrepare { get; set; } = 64;

    /// <summary>Whether a server error carries the server's text, which can quote values. Default false.</summary>
    public bool IncludeErrorDetail { get; set; }

    /// <summary>Whether parameter values appear in log lines. Default false.</summary>
    public bool LogParameters { get; set; }

    /// <summary>The logger the source writes to, or null for none.</summary>
    public ISimpleLogger? Logger { get; set; }

    /// <summary>The caps on what the server may declare. The default allows 4,096 columns, MySQL's per-table limit.</summary>
    public DatabaseLimits Limits { get; set; } = new() { MaxColumns = 4096 };

    // Called once per socket write with the bytes written.
    internal Action<ReadOnlyMemory<byte>>? WriteObserver { get; set; }

    // Awaited before a KILL QUERY is sent.
    internal Func<ValueTask>? BeforeKillForTest { get; set; }

    // Runs every statement through COM_QUERY and the text protocol.
    internal bool ForceTextProtocolForTest { get; set; }

    // Benchmark measurement of spec §3.5's fallback: before every command the statement cache is cleared and the
    // command's first write is led by the per-rent reset, whose answers are read and ignored.
    internal bool PrependResetForTest { get; set; }

    // The socket's send and receive buffer sizes, set before it connects.
    internal int? SocketBufferSize { get; set; }

    /// <summary>
    /// Parses a MySqlConnector-style keyword string (<c>Server=h;User ID=u;…</c>). A failure, including a
    /// MySqlConnector keyword this driver does not support, throws <see cref="ArgumentException"/> naming the keyword,
    /// never the string or a value.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The options it describes.</returns>
    public static MySqlSourceOptions Parse(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        MySqlSourceOptions options = ConnectionStringParser.Parse(connectionString);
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
        var defaults = new MySqlSourceOptions();
        var text = new StringBuilder();
        Append(text, MySqlKeyword.Server, Server);
        Append(text, MySqlKeyword.Port, Port.ToString(CultureInfo.InvariantCulture));
        Append(text, MySqlKeyword.Database, Database);
        Append(text, MySqlKeyword.UserId, UserId);
        if (Password is not null)
        {
            Append(text, MySqlKeyword.Password, "***");
        }

        Append(text, MySqlKeyword.SslMode, SslMode.ToString());
        Append(text, MySqlKeyword.SslCa, SslCa);
        AppendChanged(text, MySqlKeyword.TrustServerCertificate, TrustServerCertificate, defaults.TrustServerCertificate);
        AppendChanged(text, MySqlKeyword.ConnectTimeout, ConnectTimeout, defaults.ConnectTimeout);
        AppendChanged(text, MySqlKeyword.DefaultCommandTimeout, DefaultCommandTimeout, defaults.DefaultCommandTimeout);
        AppendChanged(text, MySqlKeyword.CancellationTimeout, CancellationTimeout, defaults.CancellationTimeout);
        Append(text, MySqlKeyword.ApplicationName, ApplicationName);
        AppendChanged(text, MySqlKeyword.Pooling, Pooling, defaults.Pooling);
        AppendChanged(text, MySqlKeyword.MinimumPoolSize, MinimumPoolSize, defaults.MinimumPoolSize);
        AppendChanged(text, MySqlKeyword.MaximumPoolSize, MaximumPoolSize, defaults.MaximumPoolSize);
        AppendChanged(text, MySqlKeyword.ConnectionIdleTimeout, ConnectionIdleTimeout, defaults.ConnectionIdleTimeout);
        AppendChanged(
            text,
            MySqlKeyword.ConnectionPruningInterval,
            ConnectionPruningInterval,
            defaults.ConnectionPruningInterval
        );
        AppendChanged(text, MySqlKeyword.ConnectionReset, ConnectionReset, defaults.ConnectionReset);
        AppendChanged(text, MySqlKeyword.AllowPublicKeyRetrieval, AllowPublicKeyRetrieval, defaults.AllowPublicKeyRetrieval);
        Append(text, MySqlKeyword.ServerRsaPublicKeyFile, ServerRsaPublicKeyFile);
        if (GuidFormat != defaults.GuidFormat)
        {
            Append(text, MySqlKeyword.GuidFormat, GuidFormat.ToString());
        }

        AppendChanged(text, MySqlKeyword.UseAffectedRows, UseAffectedRows, defaults.UseAffectedRows);
        AppendChanged(text, MySqlKeyword.MaxAutoPrepare, MaxAutoPrepare, defaults.MaxAutoPrepare);
        AppendChanged(text, MySqlKeyword.IncludeErrorDetail, IncludeErrorDetail, defaults.IncludeErrorDetail);
        AppendChanged(text, MySqlKeyword.LogParameters, LogParameters, defaults.LogParameters);
        return text.ToString();
    }

    // Checks what no single keyword can: required settings, combinations and ranges. Each message names keywords only.
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Server))
        {
            throw Invalid("Server is required.");
        }

        if (Server.Contains(',', StringComparison.Ordinal))
        {
            throw Invalid("Server names several servers; this driver connects to one.");
        }

        if (Server[0] == '/')
        {
            throw Invalid("Server names a Unix-domain socket, which this driver does not support.");
        }

        if (string.IsNullOrEmpty(UserId))
        {
            throw Invalid("User ID is required.");
        }

        if (Port is < 1 or > 65535)
        {
            throw Invalid("Port is outside 1 to 65535.");
        }

        if (!Enum.IsDefined(SslMode))
        {
            throw Invalid("SslMode is not a defined mode.");
        }

        if (!Enum.IsDefined(GuidFormat))
        {
            throw Invalid("GuidFormat is not a defined format.");
        }

        if (TrustServerCertificate && SslMode is MySqlSslMode.VerifyCA or MySqlSslMode.VerifyFull)
        {
            throw Invalid(
                $"Trust Server Certificate=true cannot be combined with SslMode={SslMode.ToString()}, which validates the certificate."
            );
        }

        TimerBound(ConnectTimeout, MySqlKeyword.ConnectTimeout);
        NotNegative(DefaultCommandTimeout, MySqlKeyword.DefaultCommandTimeout);
        TimerBound(CancellationTimeout, MySqlKeyword.CancellationTimeout);
        NotNegative(ConnectionIdleTimeout, MySqlKeyword.ConnectionIdleTimeout);
        if (Math.Ceiling(ConnectionIdleTimeout.TotalSeconds) > int.MaxValue)
        {
            // ToString writes whole seconds, which Parse reads as an int.
            throw Invalid($"{KeywordTable.Name(MySqlKeyword.ConnectionIdleTimeout)} is longer than {int.MaxValue} seconds.");
        }

        TimerBound(ConnectionPruningInterval, MySqlKeyword.ConnectionPruningInterval);
        if (MinimumPoolSize < 0 || MaximumPoolSize < 0 || MinimumPoolSize > MaximumPoolSize)
        {
            throw Invalid(
                "Minimum Pool Size and Maximum Pool Size must not be negative, and the minimum must not exceed the maximum."
            );
        }

        if (MaxAutoPrepare < 0)
        {
            throw Invalid("Max Auto Prepare is negative.");
        }
    }

    private static void NotNegative(TimeSpan value, MySqlKeyword keyword)
    {
        if (value < TimeSpan.Zero)
        {
            throw Invalid($"{KeywordTable.Name(keyword)} is negative.");
        }
    }

    // Timers and CancellationTokenSource.CancelAfter refuse a delay above uint.MaxValue - 1 milliseconds (about 49.7
    // days); Default Command Timeout is exempt because each command treats a longer bound as none, and Connection Idle
    // Timeout because the pool compares it with an idle connection's age rather than arming a timer with it.
    private static void TimerBound(TimeSpan value, MySqlKeyword keyword)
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
    internal MySqlSourceOptions Snapshot() =>
        new()
        {
            Server = Server,
            Port = Port,
            Database = Database,
            UserId = UserId,
            Password = Password,
            SslMode = SslMode,
            SslCa = SslCa,
            TrustServerCertificate = TrustServerCertificate,
            ConnectTimeout = ConnectTimeout,
            DefaultCommandTimeout = DefaultCommandTimeout,
            CancellationTimeout = CancellationTimeout,
            ApplicationName = ApplicationName,
            Pooling = Pooling,
            MinimumPoolSize = MinimumPoolSize,
            MaximumPoolSize = MaximumPoolSize,
            ConnectionIdleTimeout = ConnectionIdleTimeout,
            ConnectionPruningInterval = ConnectionPruningInterval,
            ConnectionReset = ConnectionReset,
            AllowPublicKeyRetrieval = AllowPublicKeyRetrieval,
            ServerRsaPublicKeyFile = ServerRsaPublicKeyFile,
            GuidFormat = GuidFormat,
            UseAffectedRows = UseAffectedRows,
            MaxAutoPrepare = MaxAutoPrepare,
            IncludeErrorDetail = IncludeErrorDetail,
            LogParameters = LogParameters,
            Logger = Logger,
            Limits = Limits,
            WriteObserver = WriteObserver,
            BeforeKillForTest = BeforeKillForTest,
            ForceTextProtocolForTest = ForceTextProtocolForTest,
            PrependResetForTest = PrependResetForTest,
            SocketBufferSize = SocketBufferSize,
        };

    private static void AppendChanged<T>(StringBuilder text, MySqlKeyword keyword, T value, T defaultValue)
        where T : IEquatable<T>
    {
        if (!value.Equals(defaultValue))
        {
            Append(text, keyword, Format(value));
        }
    }

    private static void Append(StringBuilder text, MySqlKeyword keyword, string? value)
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
