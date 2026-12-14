// Origin: https://github.com/dotnet/SqlClient/blob/v8.0.0/src/Microsoft.Data.SqlClient/src/Microsoft/Data/SqlClient/SqlConnectionOptions.cs
// Version: Microsoft.Data.SqlClient 8.0.0, adapted for Darkraise.Data.
// Licence: MIT (THIRD-PARTY-NOTICES.md).

using System.Text;

namespace Darkraise.Data.Drivers.SqlServer.ConnectionStrings;

// The connection-string keywords the driver accepts. The members from PersistSecurityInfo on set no option: the first is
// ignored, the rest are accepted only at the value that asks for nothing the driver lacks.
internal enum SqlServerKeyword
{
    DataSource,
    InitialCatalog,
    UserId,
    Password,
    IntegratedSecurity,
    Encrypt,
    TrustServerCertificate,
    HostNameInCertificate,
    ServerCertificate,
    ServerSpn,
    ConnectTimeout,
    CommandTimeout,
    ApplicationName,
    WorkstationId,
    CurrentLanguage,
    PacketSize,
    Pooling,
    MinPoolSize,
    MaxPoolSize,
    ConnectionLifetime,
    ConnectionIdleTimeout,
    RootCertificate,
    CancellationTimeout,
    ConnectionPruningInterval,
    IncludeErrorDetail,
    LogParameters,
    PersistSecurityInfo,
    MultipleActiveResultSets,
    MultiSubnetFailover,
    Enlist,
    ConnectRetryCount,
    ApplicationIntent,
    Authentication,
    ColumnEncryptionSetting,
}

// SqlClient's keyword map: each option answers to every key SqlClient lists for it. SqlClient matches keys ignoring case
// and accepts some keys with and without spaces; this table ignores whitespace for every key, so "DataSource" and
// "Data Source" are one keyword. Root Certificate, Cancellation Timeout, Connection Pruning Interval, Include Error Detail
// and Log Parameters are the driver's own keywords; every other name is SqlClient's.
internal static class KeywordTable
{
    private static readonly string[] Names =
    [
        "Data Source",
        "Initial Catalog",
        "User ID",
        "Password",
        "Integrated Security",
        "Encrypt",
        "Trust Server Certificate",
        "Host Name In Certificate",
        "Server Certificate",
        "Server SPN",
        "Connect Timeout",
        "Command Timeout",
        "Application Name",
        "Workstation ID",
        "Current Language",
        "Packet Size",
        "Pooling",
        "Min Pool Size",
        "Max Pool Size",
        "Connection Lifetime",
        "Connection Idle Timeout",
        "Root Certificate",
        "Cancellation Timeout",
        "Connection Pruning Interval",
        "Include Error Detail",
        "Log Parameters",
        "Persist Security Info",
        "Multiple Active Result Sets",
        "Multi Subnet Failover",
        "Enlist",
        "Connect Retry Count",
        "Application Intent",
        "Authentication",
        "Column Encryption Setting",
    ];

    // SqlClient's synonyms for the accepted keywords; a synonym that differs from a name only by whitespace or case
    // needs no entry.
    private static readonly (string Alias, SqlServerKeyword Keyword)[] Aliases =
    [
        ("Addr", SqlServerKeyword.DataSource),
        ("Address", SqlServerKeyword.DataSource),
        ("Network Address", SqlServerKeyword.DataSource),
        ("Server", SqlServerKeyword.DataSource),
        ("Database", SqlServerKeyword.InitialCatalog),
        ("UID", SqlServerKeyword.UserId),
        ("User", SqlServerKeyword.UserId),
        ("PWD", SqlServerKeyword.Password),
        ("Trusted_Connection", SqlServerKeyword.IntegratedSecurity),
        ("Connection Timeout", SqlServerKeyword.ConnectTimeout),
        ("Timeout", SqlServerKeyword.ConnectTimeout),
        ("App", SqlServerKeyword.ApplicationName),
        ("WSID", SqlServerKeyword.WorkstationId),
        ("Language", SqlServerKeyword.CurrentLanguage),
        ("Load Balance Timeout", SqlServerKeyword.ConnectionLifetime),
        ("columnEncryption", SqlServerKeyword.ColumnEncryptionSetting),
    ];

    // SqlClient 8.0.0's keys of the options this driver does not support, the .NET Framework-only ones included; as
    // above, a key that differs from an earlier one only by whitespace or case has no entry.
    private static readonly string[] Unsupported =
    [
        "AttachDbFilename",
        "Extended Properties",
        "Initial File Name",
        "Attestation Protocol",
        "Connect Retry Interval",
        "Context Connection",
        "Enclave Attestation Url",
        "Failover Partner",
        "Failover Partner SPN",
        "IP Address Preference",
        "Pool Blocking Period",
        "Replication",
        "Transaction Binding",
        "Type System Version",
        "User Instance",
        "Vector Type Support",
        "Connection Reset",
        "Network Library",
        "Net",
        "Network",
        "Transparent Network IP Resolution",
    ];

    private static readonly Dictionary<string, SqlServerKeyword> Supported = BuildSupported();

    private static readonly Dictionary<string, string> Refused = Unsupported.ToDictionary(Normalize, StringComparer.Ordinal);

    public static string Name(SqlServerKeyword keyword) => Names[(int)keyword];

    public static bool TryFind(string keyword, out SqlServerKeyword found) =>
        Supported.TryGetValue(Normalize(keyword), out found);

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

    private static Dictionary<string, SqlServerKeyword> BuildSupported()
    {
        var supported = new Dictionary<string, SqlServerKeyword>(StringComparer.Ordinal);
        for (int i = 0; i < Names.Length; i++)
        {
            supported.Add(Normalize(Names[i]), (SqlServerKeyword)i);
        }

        foreach ((string alias, SqlServerKeyword keyword) in Aliases)
        {
            supported.Add(Normalize(alias), keyword);
        }

        return supported;
    }
}
