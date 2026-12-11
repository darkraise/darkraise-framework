// Origin: https://github.com/mysql-net/MySqlConnector/blob/3.0.0/src/MySqlConnector/MySqlConnectionStringBuilder.cs
// Version: MySqlConnector 3.0.0, adapted for Darkraise.Data.
// Licence: MIT (THIRD-PARTY-NOTICES.md).

using System.Text;

namespace Darkraise.Data.Drivers.MySql.ConnectionStrings;

// The connection-string keywords the driver supports, one per option of MySqlSourceOptions.
internal enum MySqlKeyword
{
    Server,
    Port,
    UserId,
    Password,
    Database,
    SslMode,
    SslCa,
    ConnectTimeout,
    DefaultCommandTimeout,
    CancellationTimeout,
    ApplicationName,
    Pooling,
    MinimumPoolSize,
    MaximumPoolSize,
    ConnectionIdleTimeout,
    ConnectionReset,
    AllowPublicKeyRetrieval,
    ServerRsaPublicKeyFile,
    GuidFormat,
    UseAffectedRows,
    TrustServerCertificate,
    MaxAutoPrepare,
    IncludeErrorDetail,
    LogParameters,
    ConnectionPruningInterval,
}

// MySqlConnector's keyword table: each option answers to every key MySqlConnector lists for it. MySqlConnector matches
// keys case-insensitively; this table also ignores whitespace, so "sslmode", "SSL Mode" and "SslMode" are one keyword.
// The last five keywords are the driver's own.
internal static class KeywordTable
{
    private static readonly string[] Names =
    [
        "Server",
        "Port",
        "User ID",
        "Password",
        "Database",
        "SslMode",
        "SslCa",
        "Connect Timeout",
        "Default Command Timeout",
        "Cancellation Timeout",
        "Application Name",
        "Pooling",
        "Minimum Pool Size",
        "Maximum Pool Size",
        "Connection Idle Timeout",
        "Connection Reset",
        "Allow Public Key Retrieval",
        "Server RSA Public Key File",
        "GuidFormat",
        "Use Affected Rows",
        "Trust Server Certificate",
        "Max Auto Prepare",
        "Include Error Detail",
        "Log Parameters",
        "Connection Pruning Interval",
    ];

    // MySqlConnector's other keys for the supported options; keys that differ from a name or an earlier key only by
    // whitespace or case need no entry of their own.
    private static readonly (string Alias, MySqlKeyword Keyword)[] Aliases =
    [
        ("Host", MySqlKeyword.Server),
        ("Data Source", MySqlKeyword.Server),
        ("Address", MySqlKeyword.Server),
        ("Addr", MySqlKeyword.Server),
        ("Network Address", MySqlKeyword.Server),
        ("Username", MySqlKeyword.UserId),
        ("Uid", MySqlKeyword.UserId),
        ("User", MySqlKeyword.UserId),
        ("pwd", MySqlKeyword.Password),
        ("Initial Catalog", MySqlKeyword.Database),
        ("CA Certificate File", MySqlKeyword.SslCa),
        ("Ssl-Ca", MySqlKeyword.SslCa),
        ("Connection Timeout", MySqlKeyword.ConnectTimeout),
        ("Command Timeout", MySqlKeyword.DefaultCommandTimeout),
        ("Min Pool Size", MySqlKeyword.MinimumPoolSize),
        ("Max Pool Size", MySqlKeyword.MaximumPoolSize),
    ];

    // MySqlConnector 3.0.0's keys of the options this driver does not support; as above, a key that differs from an
    // earlier one only by whitespace or case has no entry.
    private static readonly string[] Unsupported =
    [
        "Load Balance",
        "Connection Protocol",
        "Protocol",
        "Pipe Name",
        "Pipe",
        "Certificate File",
        "Certificate Password",
        "Certificate Store Location",
        "Certificate Thumbprint",
        "SSL Cert",
        "Ssl-Cert",
        "SSL Key",
        "Ssl-Key",
        "Skip Certificate Revocation Check",
        "TLS Version",
        "Tls-Version",
        "TLS Cipher Suites",
        "Connection Lifetime",
        "Defer Connection Reset",
        "Connection Idle Ping Time",
        "DNS Check Interval",
        "Allow Load Local Infile",
        "Allow User Variables",
        "Allow Zero DateTime",
        "Auto Enlist",
        "Character Set",
        "CharSet",
        "Convert Zero DateTime",
        "DateTime Kind",
        "Force Synchronous",
        "Ignore Command Transaction",
        "Ignore Prepare",
        "Interactive Session",
        "Interactive",
        "Keep Alive",
        "No Backslash Escapes",
        "Old Guids",
        "Persist Security Info",
        "Pipelining",
        "Server Redirection Mode",
        "Server SPN",
        "Treat Tiny As Boolean",
        "Use Compression",
        "Compress",
        "Use XA Transactions",
    ];

    private static readonly Dictionary<string, MySqlKeyword> Supported = BuildSupported();

    private static readonly Dictionary<string, string> Refused = Unsupported.ToDictionary(Normalize, StringComparer.Ordinal);

    public static string Name(MySqlKeyword keyword) => Names[(int)keyword];

    public static bool TryFind(string keyword, out MySqlKeyword found) => Supported.TryGetValue(Normalize(keyword), out found);

    // The table's own spelling of an unsupported key, so a message never quotes the caller's text.
    public static string? FindUnsupported(string keyword) => Refused.GetValueOrDefault(Normalize(keyword));

    private static string Normalize(string keyword)
    {
        var normalized = new StringBuilder(keyword.Length);
        foreach (char c in keyword)
        {
            if (!char.IsWhiteSpace(c))
            {
                normalized.Append(char.ToUpperInvariant(c));
            }
        }

        return normalized.ToString();
    }

    private static Dictionary<string, MySqlKeyword> BuildSupported()
    {
        var supported = new Dictionary<string, MySqlKeyword>(StringComparer.Ordinal);
        for (int i = 0; i < Names.Length; i++)
        {
            supported.Add(Normalize(Names[i]), (MySqlKeyword)i);
        }

        foreach ((string alias, MySqlKeyword keyword) in Aliases)
        {
            supported.Add(Normalize(alias), keyword);
        }

        return supported;
    }
}
