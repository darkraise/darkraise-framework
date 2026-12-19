using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.Postgres.ConnectionStrings;
using Darkraise.Logging;

namespace Darkraise.Data.Drivers.Postgres;

/// <summary>
/// The settings of a <c>PostgresSource</c>: where the server is, how to authenticate and secure the connection, the
/// timeouts and the pool. Build it directly or with <see cref="Parse(string)"/>.
/// </summary>
[Experimental("DRDATA001")]
public sealed class PostgresSourceOptions
{
    /// <summary>The server's host name or IP address. Required.</summary>
    public string? Host { get; set; }

    /// <summary>The server's TCP port. Default 5432.</summary>
    public int Port { get; set; } = 5432;

    /// <summary>The database to connect to; the server's default (the user's name) when null.</summary>
    public string? Database { get; set; }

    /// <summary>The role to authenticate as. Required.</summary>
    public string? Username { get; set; }

    /// <summary>The role's password. It never appears in a log line, an exception message or <see cref="ToString"/>.</summary>
    public string? Password { get; set; }

    /// <summary>Whether TLS is used and how the certificate is validated. Default <see cref="PostgresSslMode.Require"/>.</summary>
    public PostgresSslMode SslMode { get; set; } = PostgresSslMode.Require;

    /// <summary>
    /// Accepts any server certificate without validation. It cannot be combined with
    /// <see cref="PostgresSslMode.VerifyCA"/> or <see cref="PostgresSslMode.VerifyFull"/>.
    /// </summary>
    public bool TrustServerCertificate { get; set; }

    /// <summary>The path of a PEM file of CA certificates that replaces the system trust store when given.</summary>
    public string? RootCertificate { get; set; }

    /// <summary>How long opening a connection may take. Default 15 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>How long each wait for the server during a command may take; zero means none. Default 30 seconds.</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a cancellation, or the disposal of a reader that has not reached its end, waits for the server to answer;
    /// zero means no bound. Default 2 seconds.
    /// </summary>
    public TimeSpan CancellationTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The <c>application_name</c> the server reports for the session.</summary>
    public string? ApplicationName { get; set; }

    /// <summary>The session's <c>search_path</c>.</summary>
    public string? SearchPath { get; set; }

    /// <summary>Whether connections are pooled. Default true.</summary>
    public bool Pooling { get; set; } = true;

    /// <summary>The fewest connections the pool keeps open. Default 0.</summary>
    public int MinimumPoolSize { get; set; }

    /// <summary>The most connections the pool opens. Default 100.</summary>
    public int MaximumPoolSize { get; set; } = 100;

    /// <summary>How long a connection above the minimum may sit idle before it is closed. Default 300 seconds.</summary>
    public TimeSpan ConnectionIdleLifetime { get; set; } = TimeSpan.FromSeconds(300);

    /// <summary>How often the pool looks for idle connections to close. Default 10 seconds.</summary>
    public TimeSpan ConnectionPruningInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The most statements a connection prepares automatically; zero turns automatic preparation off. Default 64.</summary>
    public int MaxAutoPrepare { get; set; } = 64;

    /// <summary>How many times a statement runs before it is prepared automatically. Default 2.</summary>
    public int AutoPrepareMinUsages { get; set; } = 2;

    /// <summary>Skips resetting the session when a connection returns to the pool. Default false.</summary>
    public bool NoResetOnClose { get; set; }

    /// <summary>Puts the server's message text, detail and hint into exceptions. Default false.</summary>
    public bool IncludeErrorDetail { get; set; }

    /// <summary>Puts parameter values into log lines. Default false.</summary>
    public bool LogParameters { get; set; }

    /// <summary>The logger the source writes to, or null for none.</summary>
    public ISimpleLogger? Logger { get; set; }

    /// <summary>The caps on what the server may declare.</summary>
    public DatabaseLimits Limits { get; set; } = new();

    // Called once per socket write with the bytes written.
    internal Action<ReadOnlyMemory<byte>>? WriteObserver { get; set; }

    // Awaited before a CancelRequest is sent.
    internal Func<CancellationToken, Task>? BeforeCancelSend { get; set; }

    // Fixes the socket's send and receive buffer sizes, which turns off the kernel's autotuning of both.
    internal int? SocketBufferSize { get; set; }

    // Replaces the SCRAM password's NFKC normalisation; null keeps string.Normalize.
    internal Func<string, string?>? ScramNormaliserForTests { get; set; }

    /// <summary>
    /// Parses an Npgsql-style keyword string (<c>Host=h;Username=u;…</c>) or a <c>postgresql://</c> or
    /// <c>postgres://</c> URI. A failure throws <see cref="ArgumentException"/> naming the keyword, never the string
    /// or a value.
    /// </summary>
    /// <param name="connectionString">The connection string or URI.</param>
    /// <returns>The options it describes.</returns>
    public static PostgresSourceOptions Parse(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        PostgresSourceOptions options = ConnectionStringParser.Parse(connectionString);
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
        var defaults = new PostgresSourceOptions();
        var text = new StringBuilder();
        Append(text, Keyword.Host, Host);
        Append(text, Keyword.Port, Port);
        Append(text, Keyword.Database, Database);
        Append(text, Keyword.Username, Username);
        if (Password is not null)
        {
            Append(text, Keyword.Password, "***");
        }

        Append(text, Keyword.SslMode, SslMode.ToString());
        AppendChanged(text, Keyword.TrustServerCertificate, TrustServerCertificate, defaults.TrustServerCertificate);
        Append(text, Keyword.RootCertificate, RootCertificate);
        AppendChanged(text, Keyword.Timeout, Timeout, defaults.Timeout);
        // Parse reads whole seconds as an int; a longer timeout already means none, which 0 writes.
        TimeSpan commandTimeout = CommandTimeout.TotalSeconds > int.MaxValue ? TimeSpan.Zero : CommandTimeout;
        AppendChanged(text, Keyword.CommandTimeout, commandTimeout, defaults.CommandTimeout);
        AppendChanged(text, Keyword.CancellationTimeout, CancellationTimeout, defaults.CancellationTimeout);
        Append(text, Keyword.ApplicationName, ApplicationName);
        Append(text, Keyword.SearchPath, SearchPath);
        AppendChanged(text, Keyword.Pooling, Pooling, defaults.Pooling);
        AppendChanged(text, Keyword.MinimumPoolSize, MinimumPoolSize, defaults.MinimumPoolSize);
        AppendChanged(text, Keyword.MaximumPoolSize, MaximumPoolSize, defaults.MaximumPoolSize);
        AppendChanged(text, Keyword.ConnectionIdleLifetime, ConnectionIdleLifetime, defaults.ConnectionIdleLifetime);
        AppendChanged(text, Keyword.ConnectionPruningInterval, ConnectionPruningInterval, defaults.ConnectionPruningInterval);
        AppendChanged(text, Keyword.MaxAutoPrepare, MaxAutoPrepare, defaults.MaxAutoPrepare);
        AppendChanged(text, Keyword.AutoPrepareMinUsages, AutoPrepareMinUsages, defaults.AutoPrepareMinUsages);
        AppendChanged(text, Keyword.NoResetOnClose, NoResetOnClose, defaults.NoResetOnClose);
        AppendChanged(text, Keyword.IncludeErrorDetail, IncludeErrorDetail, defaults.IncludeErrorDetail);
        AppendChanged(text, Keyword.LogParameters, LogParameters, defaults.LogParameters);
        return text.ToString();
    }

    // Checks what no single keyword can: required settings, combinations and ranges. Each message names keywords only.
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host))
        {
            throw Invalid("Host is required.");
        }

        if (Host.Contains(',', StringComparison.Ordinal))
        {
            throw Invalid("Host names several hosts; this driver connects to one.");
        }

        if (Host[0] is '/' or '@')
        {
            throw Invalid("Host names a Unix-domain socket, which this driver does not support.");
        }

        if (string.IsNullOrEmpty(Username))
        {
            throw Invalid("Username is required.");
        }

        if (Port is < 1 or > 65535)
        {
            throw Invalid("Port is outside 1 to 65535.");
        }

        if (!Enum.IsDefined(SslMode))
        {
            throw Invalid("SSL Mode is not a defined mode.");
        }

        if (TrustServerCertificate && SslMode is PostgresSslMode.VerifyCA or PostgresSslMode.VerifyFull)
        {
            throw Invalid(
                $"Trust Server Certificate=true cannot be combined with SSL Mode={SslMode.ToString()}, which validates the certificate."
            );
        }

        TimerBound(Timeout, Keyword.Timeout);
        NotNegative(CommandTimeout, Keyword.CommandTimeout);
        TimerBound(CancellationTimeout, Keyword.CancellationTimeout);
        NotNegative(ConnectionIdleLifetime, Keyword.ConnectionIdleLifetime);
        if (Math.Ceiling(ConnectionIdleLifetime.TotalSeconds) > int.MaxValue)
        {
            // ToString writes whole seconds, which Parse reads as an int.
            throw Invalid($"{Keywords.Name(Keyword.ConnectionIdleLifetime)} is longer than {int.MaxValue} seconds.");
        }
        TimerBound(ConnectionPruningInterval, Keyword.ConnectionPruningInterval);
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

        if (AutoPrepareMinUsages < 1)
        {
            throw Invalid("Auto Prepare Min Usages is below 1.");
        }
    }

    private static void NotNegative(TimeSpan value, Keyword keyword)
    {
        if (value < TimeSpan.Zero)
        {
            throw Invalid($"{Keywords.Name(keyword)} is negative.");
        }
    }

    // Timers and CancellationTokenSource.CancelAfter refuse a delay above uint.MaxValue - 1 milliseconds (about 49.7
    // days); Command Timeout is exempt because each command treats a longer bound as none, and Connection Idle Lifetime
    // because the pool compares it with an idle connection's age rather than arming a timer with it.
    private static void TimerBound(TimeSpan value, Keyword keyword)
    {
        NotNegative(value, keyword);
        if (value.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw Invalid($"{Keywords.Name(keyword)} is longer than 49 days.");
        }
    }

    private static ArgumentException Invalid(string message) => new(message);

    // The source keeps this copy, so a later change to the caller's options cannot bypass Validate. DatabaseLimits is
    // immutable and shared.
    internal PostgresSourceOptions Snapshot() =>
        new()
        {
            Host = Host,
            Port = Port,
            Database = Database,
            Username = Username,
            Password = Password,
            SslMode = SslMode,
            TrustServerCertificate = TrustServerCertificate,
            RootCertificate = RootCertificate,
            Timeout = Timeout,
            CommandTimeout = CommandTimeout,
            CancellationTimeout = CancellationTimeout,
            ApplicationName = ApplicationName,
            SearchPath = SearchPath,
            Pooling = Pooling,
            MinimumPoolSize = MinimumPoolSize,
            MaximumPoolSize = MaximumPoolSize,
            ConnectionIdleLifetime = ConnectionIdleLifetime,
            ConnectionPruningInterval = ConnectionPruningInterval,
            MaxAutoPrepare = MaxAutoPrepare,
            AutoPrepareMinUsages = AutoPrepareMinUsages,
            NoResetOnClose = NoResetOnClose,
            IncludeErrorDetail = IncludeErrorDetail,
            LogParameters = LogParameters,
            Logger = Logger,
            Limits = Limits,
            WriteObserver = WriteObserver,
            BeforeCancelSend = BeforeCancelSend,
            SocketBufferSize = SocketBufferSize,
            ScramNormaliserForTests = ScramNormaliserForTests,
        };

    private static void AppendChanged<T>(StringBuilder text, Keyword keyword, T value, T defaultValue)
        where T : IEquatable<T>
    {
        if (!value.Equals(defaultValue))
        {
            Append(text, keyword, Format(value));
        }
    }

    private static void Append(StringBuilder text, Keyword keyword, int value) =>
        Append(text, keyword, value.ToString(CultureInfo.InvariantCulture));

    private static void Append(StringBuilder text, Keyword keyword, string? value)
    {
        if (value is null)
        {
            return;
        }

        if (text.Length > 0)
        {
            text.Append(';');
        }

        text.Append(Keywords.Name(keyword)).Append('=');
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
