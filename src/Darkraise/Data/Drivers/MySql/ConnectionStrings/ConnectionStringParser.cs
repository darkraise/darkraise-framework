using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.MySql.ConnectionStrings;

// Parses a MySqlConnector-style keyword string: elements separated by ';', each keyword '=' value, a value optionally
// quoted with '"' or '\'' (the quote doubled inside), '==' in a keyword standing for '='. A failure names the keyword
// from the table, never the caller's text or a value: an element that follows an unquoted Password may be part of it.
[Experimental("DRDATA001")]
internal static class ConnectionStringParser
{
    public static MySqlSourceOptions Parse(string connectionString)
    {
        var options = new MySqlSourceOptions();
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

            if (!KeywordTable.TryFind(keyword, out MySqlKeyword found))
            {
                string? unsupported = KeywordTable.FindUnsupported(keyword);
                throw new ArgumentException(
                    unsupported is not null ? $"{unsupported} is a MySqlConnector keyword this driver does not support."
                    : afterUnquotedPassword
                        ? "An unknown keyword follows an unquoted Password; quote a password that contains ';'."
                    : keyword.Length == 0 ? "An element of the connection string has an empty keyword."
                    : keyword.Contains('=', StringComparison.Ordinal)
                        ? "An unknown keyword holds '=' (written '=='); quote a value that starts with '=', as in Password=\"=…\"."
                    : IsIdentifier(keyword) ? $"{keyword} is not a MySQL connection-string keyword."
                    : "An element of the connection string has an unknown keyword, not quoted here."
                );
            }

            Set(options, found, value);
            afterUnquotedPassword |= found == MySqlKeyword.Password && !quoted;
        }
    }

    // Only text shaped like a keyword is quoted back: stray text reads as one long keyword that can hold a password.
    private static bool IsIdentifier(string keyword) =>
        keyword.Length <= 64 && keyword.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-');

    private static string ReadQuoted(ReadOnlySpan<char> text, ref int i, string keyword, bool afterUnquotedPassword)
    {
        // The keyword is named only once it is known not to be the tail of a password.
        string owner =
            afterUnquotedPassword || !KeywordTable.TryFind(keyword, out MySqlKeyword found)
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

    private static void Set(MySqlSourceOptions options, MySqlKeyword keyword, string value)
    {
        switch (keyword)
        {
            case MySqlKeyword.Server:
                options.Server = NullIfEmpty(value);
                break;
            case MySqlKeyword.Port:
                options.Port = ParseInt(value, keyword);
                break;
            case MySqlKeyword.UserId:
                options.UserId = NullIfEmpty(value);
                break;
            case MySqlKeyword.Password:
                options.Password = value;
                break;
            case MySqlKeyword.Database:
                options.Database = NullIfEmpty(value);
                break;
            case MySqlKeyword.SslMode:
                options.SslMode = ParseSslMode(value);
                break;
            case MySqlKeyword.SslCa:
                options.SslCa = NullIfEmpty(value);
                break;
            case MySqlKeyword.ConnectTimeout:
                options.ConnectTimeout = ParseSeconds(value, keyword);
                break;
            case MySqlKeyword.DefaultCommandTimeout:
                options.DefaultCommandTimeout = ParseSeconds(value, keyword);
                break;
            case MySqlKeyword.CancellationTimeout:
                options.CancellationTimeout = ParseSeconds(value, keyword);
                break;
            case MySqlKeyword.ApplicationName:
                options.ApplicationName = NullIfEmpty(value);
                break;
            case MySqlKeyword.Pooling:
                options.Pooling = ParseBool(value, keyword);
                break;
            case MySqlKeyword.MinimumPoolSize:
                options.MinimumPoolSize = ParseInt(value, keyword);
                break;
            case MySqlKeyword.MaximumPoolSize:
                options.MaximumPoolSize = ParseInt(value, keyword);
                break;
            case MySqlKeyword.ConnectionIdleTimeout:
                options.ConnectionIdleTimeout = ParseSeconds(value, keyword);
                break;
            case MySqlKeyword.ConnectionReset:
                options.ConnectionReset = ParseBool(value, keyword);
                break;
            case MySqlKeyword.AllowPublicKeyRetrieval:
                options.AllowPublicKeyRetrieval = ParseBool(value, keyword);
                break;
            case MySqlKeyword.ServerRsaPublicKeyFile:
                options.ServerRsaPublicKeyFile = NullIfEmpty(value);
                break;
            case MySqlKeyword.GuidFormat:
                options.GuidFormat = ParseGuidFormat(value);
                break;
            case MySqlKeyword.UseAffectedRows:
                options.UseAffectedRows = ParseBool(value, keyword);
                break;
            case MySqlKeyword.TrustServerCertificate:
                options.TrustServerCertificate = ParseBool(value, keyword);
                break;
            case MySqlKeyword.MaxAutoPrepare:
                options.MaxAutoPrepare = ParseInt(value, keyword);
                break;
            case MySqlKeyword.IncludeErrorDetail:
                options.IncludeErrorDetail = ParseBool(value, keyword);
                break;
            case MySqlKeyword.LogParameters:
                options.LogParameters = ParseBool(value, keyword);
                break;
            case MySqlKeyword.ConnectionPruningInterval:
                options.ConnectionPruningInterval = ParseSeconds(value, keyword);
                break;
        }
    }

    private static MySqlSslMode ParseSslMode(string value) =>
        value.ToUpperInvariant() switch
        {
            "NONE" => MySqlSslMode.None,
            "PREFERRED" => MySqlSslMode.Preferred,
            "REQUIRED" => MySqlSslMode.Required,
            "VERIFYCA" => MySqlSslMode.VerifyCA,
            "VERIFYFULL" => MySqlSslMode.VerifyFull,
            _ => throw new ArgumentException("SslMode is not None, Preferred, Required, VerifyCA or VerifyFull."),
        };

    // MySqlConnector's other formats (Default, LittleEndianBinary16, TimeSwapBinary16, None) are refused by name only.
    private static MySqlGuidFormat ParseGuidFormat(string value) =>
        value.ToUpperInvariant() switch
        {
            "CHAR36" => MySqlGuidFormat.Char36,
            "BINARY16" => MySqlGuidFormat.Binary16,
            _ => throw new ArgumentException("GuidFormat is not Char36 or Binary16; this driver supports no other format."),
        };

    private static bool ParseBool(string value, MySqlKeyword keyword) =>
        bool.TryParse(value, out bool parsed)
            ? parsed
            : throw new ArgumentException($"{KeywordTable.Name(keyword)} is not true or false.");

    private static int ParseInt(string value, MySqlKeyword keyword) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : throw new ArgumentException($"{KeywordTable.Name(keyword)} is not a whole number.");

    private static TimeSpan ParseSeconds(string value, MySqlKeyword keyword) => TimeSpan.FromSeconds(ParseInt(value, keyword));

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
