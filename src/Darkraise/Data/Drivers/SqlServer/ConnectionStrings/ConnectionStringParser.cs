using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.SqlServer.ConnectionStrings;

// Parses a SqlClient-style keyword string: elements separated by ';', each keyword '=' value, a value optionally quoted
// with '"' or '\'' (the quote doubled inside), '==' in a keyword standing for '=', surrounding whitespace trimmed, the
// last occurrence of a keyword winning. A failure names the keyword from the table, never the caller's text or a value:
// an element that follows an unquoted Password may be part of it.
[Experimental("DRDATA001")]
internal static class ConnectionStringParser
{
    public static SqlServerSourceOptions Parse(string connectionString)
    {
        var options = new SqlServerSourceOptions();
        ReadOnlySpan<char> text = connectionString.AsSpan().Trim();
        int i = 0;
        bool afterUnquotedPassword = false; // stays set: any later element may be a fragment of that password
        while (true)
        {
            while (i < text.Length && (text[i] == ';' || char.IsWhiteSpace(text[i])))
            {
                i++;
            }

            if (i == text.Length)
            {
                return options;
            }

            var key = new StringBuilder();
            while (true)
            {
                if (i == text.Length || text[i] == ';')
                {
                    throw new ArgumentException(
                        afterUnquotedPassword
                            ? "An element after an unquoted Password has no '='; quote a password that contains ';'."
                            : "An element of the connection string has no '='."
                    );
                }

                if (text[i] == '=')
                {
                    if (i + 1 < text.Length && text[i + 1] == '=')
                    {
                        key.Append('=');
                        i += 2;
                        continue;
                    }

                    i++;
                    break;
                }

                key.Append(text[i++]);
            }

            string keyword = key.ToString().Trim();
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            string value;
            bool quoted = i < text.Length && text[i] is '"' or '\'';
            if (quoted)
            {
                value = ReadQuoted(text, ref i, keyword, afterUnquotedPassword);
            }
            else
            {
                int start = i;
                while (i < text.Length && text[i] != ';')
                {
                    i++;
                }

                value = text[start..i].TrimEnd().ToString();
            }

            if (!KeywordTable.TryFind(keyword, out SqlServerKeyword found))
            {
                string? unsupported = KeywordTable.FindUnsupported(keyword);
                throw new ArgumentException(
                    unsupported is not null ? $"{unsupported} is a SqlClient keyword this driver does not support."
                    : afterUnquotedPassword
                        ? "An unknown keyword follows an unquoted Password; quote a password that contains ';'."
                    : keyword.Length == 0 ? "An element of the connection string has an empty keyword."
                    : keyword.Contains('=', StringComparison.Ordinal)
                        ? "An unknown keyword holds '=' (written '=='); quote a value that starts with '=', as in Password=\"=…\"."
                    : IsIdentifier(keyword) ? $"{keyword} is not a SQL Server connection-string keyword."
                    : "An element of the connection string has an unknown keyword, not quoted here."
                );
            }

            Set(options, found, value);
            afterUnquotedPassword |= found == SqlServerKeyword.Password && !quoted;
        }
    }

    // Only text shaped like a keyword is quoted back: stray text reads as one long keyword that can hold a password.
    private static bool IsIdentifier(string keyword) =>
        keyword.Length <= 64 && keyword.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-');

    private static string ReadQuoted(ReadOnlySpan<char> text, ref int i, string keyword, bool afterUnquotedPassword)
    {
        // The keyword is named only once it is known not to be the tail of a password.
        string owner =
            afterUnquotedPassword || !KeywordTable.TryFind(keyword, out SqlServerKeyword found)
                ? "a keyword"
                : KeywordTable.Name(found);
        char quote = text[i++];
        var value = new StringBuilder();
        while (true)
        {
            if (i == text.Length)
            {
                throw new ArgumentException($"The quoted value of {owner} has no closing quote.");
            }

            if (text[i] == quote)
            {
                if (i + 1 < text.Length && text[i + 1] == quote)
                {
                    value.Append(quote);
                    i += 2;
                    continue;
                }

                i++;
                break;
            }

            value.Append(text[i++]);
        }

        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        if (i < text.Length && text[i] != ';')
        {
            throw new ArgumentException($"Text follows the closing quote of {owner}.");
        }

        return value.ToString();
    }

    private static void Set(SqlServerSourceOptions options, SqlServerKeyword keyword, string value)
    {
        switch (keyword)
        {
            case SqlServerKeyword.DataSource:
                options.DataSource = NullIfEmpty(value);
                break;
            case SqlServerKeyword.InitialCatalog:
                options.InitialCatalog = NullIfEmpty(value);
                break;
            case SqlServerKeyword.UserId:
                options.UserId = NullIfEmpty(value);
                break;
            case SqlServerKeyword.Password:
                options.Password = value;
                break;
            case SqlServerKeyword.IntegratedSecurity:
                options.IntegratedSecurity =
                    value.Equals("SSPI", StringComparison.OrdinalIgnoreCase) || ParseBool(value, keyword);
                break;
            case SqlServerKeyword.Encrypt:
                options.Encrypt = ParseEncrypt(value);
                break;
            case SqlServerKeyword.TrustServerCertificate:
                options.TrustServerCertificate = ParseBool(value, keyword);
                break;
            case SqlServerKeyword.HostNameInCertificate:
                options.HostNameInCertificate = NullIfEmpty(value);
                break;
            case SqlServerKeyword.ServerCertificate:
                options.ServerCertificate = NullIfEmpty(value);
                break;
            case SqlServerKeyword.ServerSpn:
                options.ServerSpn = NullIfEmpty(value);
                break;
            case SqlServerKeyword.ConnectTimeout:
                options.ConnectTimeout = ParseSeconds(value, keyword);
                break;
            case SqlServerKeyword.CommandTimeout:
                options.CommandTimeout = ParseSeconds(value, keyword);
                break;
            case SqlServerKeyword.ApplicationName:
                options.ApplicationName = value;
                break;
            case SqlServerKeyword.WorkstationId:
                options.WorkstationId = value;
                break;
            case SqlServerKeyword.CurrentLanguage:
                options.CurrentLanguage = NullIfEmpty(value);
                break;
            case SqlServerKeyword.PacketSize:
                options.PacketSize = ParseInt(value, keyword);
                break;
            case SqlServerKeyword.Pooling:
                options.Pooling = ParseBool(value, keyword);
                break;
            case SqlServerKeyword.MinPoolSize:
                options.MinPoolSize = ParseInt(value, keyword);
                break;
            case SqlServerKeyword.MaxPoolSize:
                options.MaxPoolSize = ParseInt(value, keyword);
                break;
            case SqlServerKeyword.ConnectionLifetime:
                options.ConnectionLifetime = ParseSeconds(value, keyword);
                break;
            case SqlServerKeyword.ConnectionIdleTimeout:
                options.ConnectionIdleTimeout = ParseSeconds(value, keyword);
                break;
            case SqlServerKeyword.RootCertificate:
                options.RootCertificate = NullIfEmpty(value);
                break;
            case SqlServerKeyword.CancellationTimeout:
                options.CancellationTimeout = ParseSeconds(value, keyword);
                break;
            case SqlServerKeyword.ConnectionPruningInterval:
                options.ConnectionPruningInterval = ParseSeconds(value, keyword);
                break;
            case SqlServerKeyword.IncludeErrorDetail:
                options.IncludeErrorDetail = ParseBool(value, keyword);
                break;
            case SqlServerKeyword.LogParameters:
                options.LogParameters = ParseBool(value, keyword);
                break;
            case SqlServerKeyword.PersistSecurityInfo:
                // The options never return the password, so either value changes nothing.
                ParseBool(value, keyword);
                break;
            case SqlServerKeyword.MultipleActiveResultSets:
                RequireHarmless(IsBool(value, false), keyword, "false", "this driver has no MARS");
                break;
            case SqlServerKeyword.MultiSubnetFailover:
                RequireHarmless(IsBool(value, false), keyword, "false", "this driver connects to one server");
                break;
            case SqlServerKeyword.Enlist:
                RequireHarmless(IsBool(value, false), keyword, "false", "this driver has no System.Transactions enlistment");
                break;
            case SqlServerKeyword.ConnectRetryCount:
                RequireHarmless(value == "0", keyword, "0", "this driver has no idle connection resiliency");
                break;
            case SqlServerKeyword.ApplicationIntent:
                RequireHarmless(Is(value, "ReadWrite"), keyword, "ReadWrite", "this driver has no read-only routing");
                break;
            case SqlServerKeyword.Authentication:
                RequireHarmless(
                    Is(value, "SqlPassword"),
                    keyword,
                    "SqlPassword",
                    "use User ID and Password, or Integrated Security=true"
                );
                break;
            case SqlServerKeyword.ColumnEncryptionSetting:
                RequireHarmless(Is(value, "Disabled"), keyword, "Disabled", "this driver has no Always Encrypted");
                break;
        }
    }

    // The message names the keyword and the one value accepted, never the value given.
    private static void RequireHarmless(bool harmless, SqlServerKeyword keyword, string accepted, string reason)
    {
        if (!harmless)
        {
            throw new ArgumentException($"{KeywordTable.Name(keyword)} accepts only {accepted}: {reason}.");
        }
    }

    private static bool Is(string value, string expected) => value.Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsBool(string value, bool expected) => TryParseBool(value, out bool parsed) && parsed == expected;

    private static SqlServerEncrypt ParseEncrypt(string value) =>
        value.ToUpperInvariant() switch
        {
            "TRUE" or "YES" or "MANDATORY" => SqlServerEncrypt.Mandatory,
            "FALSE" or "NO" or "OPTIONAL" => SqlServerEncrypt.Optional,
            "STRICT" => SqlServerEncrypt.Strict,
            _ => throw new ArgumentException("Encrypt is not Mandatory, Optional or Strict (true, yes, false or no)."),
        };

    // SqlClient's booleans: true, false, yes and no, ignoring case.
    private static bool TryParseBool(string value, out bool parsed)
    {
        switch (value.ToUpperInvariant())
        {
            case "TRUE" or "YES":
                parsed = true;
                return true;
            case "FALSE" or "NO":
                parsed = false;
                return true;
            default:
                parsed = false;
                return false;
        }
    }

    private static bool ParseBool(string value, SqlServerKeyword keyword) =>
        TryParseBool(value, out bool parsed)
            ? parsed
            : throw new ArgumentException($"{KeywordTable.Name(keyword)} is not true, false, yes or no.");

    private static int ParseInt(string value, SqlServerKeyword keyword) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : throw new ArgumentException($"{KeywordTable.Name(keyword)} is not a whole number.");

    private static TimeSpan ParseSeconds(string value, SqlServerKeyword keyword) =>
        TimeSpan.FromSeconds(ParseInt(value, keyword));

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
