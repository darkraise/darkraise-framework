// Origin: https://github.com/npgsql/npgsql/blob/v10.0.4/src/Npgsql/NpgsqlConnectionStringBuilder.cs
// Version: Npgsql 10.0.4, adapted for Darkraise.Data.
// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).

namespace Darkraise.Data.Drivers.Postgres.ConnectionStrings;

// The connection-string keywords the driver supports, one per option of PostgresSourceOptions.
internal enum Keyword
{
    Host,
    Port,
    Database,
    Username,
    Password,
    SslMode,
    TrustServerCertificate,
    RootCertificate,
    Timeout,
    CommandTimeout,
    CancellationTimeout,
    ApplicationName,
    SearchPath,
    Pooling,
    MinimumPoolSize,
    MaximumPoolSize,
    ConnectionIdleLifetime,
    ConnectionPruningInterval,
    MaxAutoPrepare,
    AutoPrepareMinUsages,
    NoResetOnClose,
    IncludeErrorDetail,
    LogParameters,
}

// Npgsql's keyword table: each option answers to its display name, its property name and its synonyms. Npgsql matches
// them case-insensitively; this table also ignores whitespace, so "sslmode", "SSL Mode" and "SslMode" are one keyword.
internal static class Keywords
{
    private static readonly string[] Names =
    [
        "Host",
        "Port",
        "Database",
        "Username",
        "Password",
        "SSL Mode",
        "Trust Server Certificate",
        "Root Certificate",
        "Timeout",
        "Command Timeout",
        "Cancellation Timeout",
        "Application Name",
        "Search Path",
        "Pooling",
        "Minimum Pool Size",
        "Maximum Pool Size",
        "Connection Idle Lifetime",
        "Connection Pruning Interval",
        "Max Auto Prepare",
        "Auto Prepare Min Usages",
        "No Reset On Close",
        "Include Error Detail",
        "Log Parameters",
    ];

    // Display names, property names and synonyms that differ from a display name only by whitespace or case need no
    // entry of their own.
    private static readonly (string Alias, Keyword Keyword)[] Synonyms =
    [
        ("Server", Keyword.Host),
        ("DB", Keyword.Database),
        ("UserId", Keyword.Username),
        ("UID", Keyword.Username),
        ("PSW", Keyword.Password),
        ("PWD", Keyword.Password),
        ("MinPoolSize", Keyword.MinimumPoolSize),
        ("MaxPoolSize", Keyword.MaximumPoolSize),
    ];

    // Npgsql 10.0's keywords this driver does not support, with their synonyms.
    private static readonly string[] Unsupported =
    [
        "Passfile",
        "Enlist",
        "Client Encoding",
        "Encoding",
        "Timezone",
        "SSL Negotiation",
        "GSS Encryption Mode",
        "SSL Certificate",
        "SSL Key",
        "SSL Password",
        "Check Certificate Revocation",
        "Kerberos Service Name",
        "Krbsrvname",
        "Include Realm",
        "Persist Security Info",
        "Include Failed Batched Command",
        "Channel Binding",
        "Require Auth",
        "Connection Lifetime",
        "Load Balance Timeout",
        "Target Session Attributes",
        "Load Balance Hosts",
        "Host Recheck Seconds",
        "Keepalive",
        "TCP Keepalive",
        "TCP Keepalive Time",
        "TCP Keepalive Interval",
        "Read Buffer Size",
        "Write Buffer Size",
        "Socket Receive Buffer Size",
        "Socket Send Buffer Size",
        "Replication Mode",
        "Options",
        "Array Nullability Mode",
        "Multiplexing",
        "Write Coalescing Buffer Threshold Bytes",
        "Load Table Composites",
        "Server Compatibility Mode",
        "Internal Command Timeout",
    ];

    private static readonly Dictionary<string, Keyword> Supported = BuildSupported();

    private static readonly Dictionary<string, string> Refused = Unsupported.ToDictionary(Normalize, StringComparer.Ordinal);

    public static string Name(Keyword keyword) => Names[(int)keyword];

    public static bool TryFind(string keyword, out Keyword found) => Supported.TryGetValue(Normalize(keyword), out found);

    // The table's own spelling of an unsupported keyword, so a message never quotes the caller's text.
    public static string? FindUnsupported(string keyword) => Refused.GetValueOrDefault(Normalize(keyword));

    private static string Normalize(string keyword)
    {
        var normalized = new System.Text.StringBuilder(keyword.Length);
        foreach (char c in keyword)
        {
            if (!char.IsWhiteSpace(c))
            {
                normalized.Append(char.ToUpperInvariant(c));
            }
        }

        return normalized.ToString();
    }

    private static Dictionary<string, Keyword> BuildSupported()
    {
        var supported = new Dictionary<string, Keyword>(StringComparer.Ordinal);
        for (int i = 0; i < Names.Length; i++)
        {
            supported.Add(Normalize(Names[i]), (Keyword)i);
        }

        foreach ((string alias, Keyword keyword) in Synonyms)
        {
            supported.Add(Normalize(alias), keyword);
        }

        return supported;
    }
}
