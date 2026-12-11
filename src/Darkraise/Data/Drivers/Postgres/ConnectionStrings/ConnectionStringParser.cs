using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.Postgres.ConnectionStrings;

// Reads Npgsql keyword strings (the DbConnectionStringBuilder grammar Npgsql uses: ';'-separated pairs, empty pairs
// skipped, '==' in a keyword for '=', values quoted with '"' or '\'' and the quote doubled inside) and libpq URIs. A
// message names a keyword, never the string or a value: a value is reported by the keyword it belongs to, and text
// that follows an unquoted password is never quoted back, since it may be the rest of a password that held a ';'.
[Experimental("DRDATA001")]
internal static class ConnectionStringParser
{
    // libpq's connection parameters (PostgreSQL 18). A refused query key is named only when it is one of these, so a
    // message never quotes text from the URI that could be part of a misplaced password.
    private static readonly HashSet<string> LibpqParameters = new(
        [
            "host",
            "hostaddr",
            "port",
            "dbname",
            "user",
            "password",
            "passfile",
            "require_auth",
            "channel_binding",
            "connect_timeout",
            "client_encoding",
            "options",
            "application_name",
            "fallback_application_name",
            "keepalives",
            "keepalives_idle",
            "keepalives_interval",
            "keepalives_count",
            "tcp_user_timeout",
            "replication",
            "gssencmode",
            "sslmode",
            "sslnegotiation",
            "sslcompression",
            "sslcert",
            "sslkey",
            "sslkeylogfile",
            "sslpassword",
            "sslcertmode",
            "sslrootcert",
            "sslcrl",
            "sslcrldir",
            "sslsni",
            "requirepeer",
            "ssl_min_protocol_version",
            "ssl_max_protocol_version",
            "min_protocol_version",
            "max_protocol_version",
            "krbsrvname",
            "gsslib",
            "gssdelegation",
            "scram_client_key",
            "scram_server_key",
            "service",
            "target_session_attrs",
            "load_balance_hosts",
            "oauth_issuer",
            "oauth_client_id",
            "oauth_client_secret",
            "oauth_scope",
        ],
        StringComparer.Ordinal
    );

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static PostgresSourceOptions Parse(string connectionString)
    {
        var options = new PostgresSourceOptions();
        ReadOnlySpan<char> text = connectionString.AsSpan().Trim();
        if (
            text.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
        )
        {
            ParseUri(text[(text.IndexOf("://", StringComparison.Ordinal) + 3)..], options);
        }
        else
        {
            ParseKeywords(text, options);
        }

        return options;
    }

    private static void ParseKeywords(ReadOnlySpan<char> text, PostgresSourceOptions options)
    {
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
                return;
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

            if (!Keywords.TryFind(keyword, out Keyword found))
            {
                string? unsupported = Keywords.FindUnsupported(keyword);
                throw new ArgumentException(
                    unsupported is not null ? $"{unsupported} is an Npgsql keyword this driver does not support."
                    : afterUnquotedPassword
                        ? "An unknown keyword follows an unquoted Password; quote a password that contains ';'."
                    : keyword.Length == 0 ? "An element of the connection string has an empty keyword."
                    : keyword.Contains('=', StringComparison.Ordinal)
                        ? "An unknown keyword holds '=' (written '=='); quote a value that starts with '=', as in Password=\"=…\"."
                    : IsIdentifier(keyword) ? $"{keyword} is not a PostgreSQL connection-string keyword."
                    : "An element of the connection string has an unknown keyword, not quoted here; a URI must start with postgresql:// or postgres://."
                );
            }

            Set(options, found, value);
            afterUnquotedPassword |= found == Keyword.Password && !quoted;
        }
    }

    // Only text shaped like a keyword is quoted back: a URI of another scheme (jdbc:postgresql://…) or other stray text
    // reads as one long keyword that can hold a password.
    private static bool IsIdentifier(string keyword) =>
        keyword.Length <= 64 && keyword.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_');

    private static string ReadQuoted(ReadOnlySpan<char> text, ref int i, string keyword, bool afterUnquotedPassword)
    {
        // The keyword is named only once it is known not to be the tail of a password.
        string owner =
            afterUnquotedPassword || !Keywords.TryFind(keyword, out Keyword found) ? "a keyword" : Keywords.Name(found);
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

    // postgresql://[user[:password]@][host][:port][/database][?key=value&...], every part percent-decoded. As in libpq,
    // the credentials run to the '@' before the first '/', so a password may hold an unencoded '?'. A second '@' there
    // is refused rather than guessed at: either split would put part of the password into the host or the database.
    private static void ParseUri(ReadOnlySpan<char> rest, PostgresSourceOptions options)
    {
        int slash = rest.IndexOf('/');
        ReadOnlySpan<char> head = slash < 0 ? rest : rest[..slash];
        int at = head.IndexOf('@');
        if (at >= 0 && head[(at + 1)..].Contains('@'))
        {
            throw new ArgumentException("The URI's Username or Password holds an unencoded '@'; write it as %40.");
        }

        if (at >= 0)
        {
            ReadOnlySpan<char> user = rest[..at];
            int colon = user.IndexOf(':');
            options.Username = NullIfEmpty(Decode(colon < 0 ? user : user[..colon], "Username"));
            if (colon >= 0)
            {
                options.Password = Decode(user[(colon + 1)..], "Password");
            }

            rest = rest[(at + 1)..];
        }

        int queryAt = rest.IndexOf('?');
        ReadOnlySpan<char> query = queryAt < 0 ? [] : rest[(queryAt + 1)..];
        ReadOnlySpan<char> beforeQuery = queryAt < 0 ? rest : rest[..queryAt];
        int pathAt = beforeQuery.IndexOf('/');
        ReadOnlySpan<char> authority = pathAt < 0 ? beforeQuery : beforeQuery[..pathAt];
        if (pathAt >= 0 && pathAt + 1 < beforeQuery.Length)
        {
            options.Database = Decode(beforeQuery[(pathAt + 1)..], "Database");
        }

        if (authority.Contains(','))
        {
            throw new ArgumentException("Host names several hosts; this driver connects to one.");
        }

        ReadOnlySpan<char> host = authority;
        ReadOnlySpan<char> port = [];
        if (authority.StartsWith('['))
        {
            int close = authority.IndexOf(']');
            if (close < 0 || (close + 1 < authority.Length && authority[close + 1] != ':'))
            {
                throw new ArgumentException("Host is a malformed IPv6 literal.");
            }

            host = authority[1..close];
            port = close + 1 < authority.Length ? authority[(close + 2)..] : [];
        }
        else
        {
            int colon = authority.LastIndexOf(':');
            if (colon >= 0)
            {
                host = authority[..colon];
                port = authority[(colon + 1)..];
            }
        }

        options.Host = NullIfEmpty(Decode(host, "Host"));
        if (!port.IsEmpty)
        {
            options.Port = ParseInt(Decode(port, "Port"), Keyword.Port);
        }

        while (!query.IsEmpty)
        {
            int amp = query.IndexOf('&');
            ReadOnlySpan<char> pair = amp < 0 ? query : query[..amp];
            query = amp < 0 ? [] : query[(amp + 1)..];
            if (pair.IsEmpty)
            {
                continue;
            }

            int eq = pair.IndexOf('=');
            string key = Decode(eq < 0 ? pair : pair[..eq], "a query key");
            Keyword keyword = key switch
            {
                "sslmode" => Keyword.SslMode,
                "sslrootcert" => Keyword.RootCertificate,
                "application_name" => Keyword.ApplicationName,
                "connect_timeout" => Keyword.Timeout,
                _ when LibpqParameters.Contains(key) => throw new ArgumentException(
                    $"The URI query parameter {key} is not supported."
                ),
                _ => throw new ArgumentException(
                    "The URI has a query parameter that is not a supported libpq parameter "
                        + "(sslmode, sslrootcert, application_name, connect_timeout)."
                ),
            };
            if (eq < 0)
            {
                throw new ArgumentException($"The URI query parameter {key} has no value.");
            }

            Set(options, keyword, Decode(pair[(eq + 1)..], key));
        }
    }

    private static void Set(PostgresSourceOptions options, Keyword keyword, string value)
    {
        switch (keyword)
        {
            case Keyword.Host:
                options.Host = NullIfEmpty(value);
                break;
            case Keyword.Port:
                options.Port = ParseInt(value, keyword);
                break;
            case Keyword.Database:
                options.Database = NullIfEmpty(value);
                break;
            case Keyword.Username:
                options.Username = NullIfEmpty(value);
                break;
            case Keyword.Password:
                options.Password = value;
                break;
            case Keyword.SslMode:
                options.SslMode = ParseSslMode(value);
                break;
            case Keyword.TrustServerCertificate:
                options.TrustServerCertificate = ParseBool(value, keyword);
                break;
            case Keyword.RootCertificate:
                options.RootCertificate = NullIfEmpty(value);
                break;
            case Keyword.Timeout:
                options.Timeout = ParseSeconds(value, keyword);
                break;
            case Keyword.CommandTimeout:
                options.CommandTimeout = ParseSeconds(value, keyword);
                break;
            case Keyword.CancellationTimeout:
                options.CancellationTimeout = ParseSeconds(value, keyword);
                break;
            case Keyword.ApplicationName:
                options.ApplicationName = NullIfEmpty(value);
                break;
            case Keyword.SearchPath:
                options.SearchPath = NullIfEmpty(value);
                break;
            case Keyword.Pooling:
                options.Pooling = ParseBool(value, keyword);
                break;
            case Keyword.MinimumPoolSize:
                options.MinimumPoolSize = ParseInt(value, keyword);
                break;
            case Keyword.MaximumPoolSize:
                options.MaximumPoolSize = ParseInt(value, keyword);
                break;
            case Keyword.ConnectionIdleLifetime:
                options.ConnectionIdleLifetime = ParseSeconds(value, keyword);
                break;
            case Keyword.ConnectionPruningInterval:
                options.ConnectionPruningInterval = ParseSeconds(value, keyword);
                break;
            case Keyword.MaxAutoPrepare:
                options.MaxAutoPrepare = ParseInt(value, keyword);
                break;
            case Keyword.AutoPrepareMinUsages:
                options.AutoPrepareMinUsages = ParseInt(value, keyword);
                break;
            case Keyword.NoResetOnClose:
                options.NoResetOnClose = ParseBool(value, keyword);
                break;
            case Keyword.IncludeErrorDetail:
                options.IncludeErrorDetail = ParseBool(value, keyword);
                break;
            case Keyword.LogParameters:
                options.LogParameters = ParseBool(value, keyword);
                break;
        }
    }

    // Npgsql's enum names, case-insensitive; libpq's spellings (verify-full) are read too. Numbers are refused.
    private static PostgresSslMode ParseSslMode(string value) =>
        value.Replace("-", "", StringComparison.Ordinal).ToUpperInvariant() switch
        {
            "DISABLE" => PostgresSslMode.Disable,
            "PREFER" => PostgresSslMode.Prefer,
            "REQUIRE" => PostgresSslMode.Require,
            "VERIFYCA" => PostgresSslMode.VerifyCA,
            "VERIFYFULL" => PostgresSslMode.VerifyFull,
            "ALLOW" => throw new ArgumentException("SSL Mode Allow is not supported; use Prefer."),
            _ => throw new ArgumentException("SSL Mode is not Disable, Prefer, Require, VerifyCA or VerifyFull."),
        };

    private static bool ParseBool(string value, Keyword keyword) =>
        bool.TryParse(value, out bool flag)
            ? flag
            : throw new ArgumentException($"{Keywords.Name(keyword)} is not true or false.");

    private static int ParseInt(string value, Keyword keyword) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number)
            ? number
            : throw new ArgumentException($"{Keywords.Name(keyword)} is not a whole number.");

    private static TimeSpan ParseSeconds(string value, Keyword keyword) => TimeSpan.FromSeconds(ParseInt(value, keyword));

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static string Decode(ReadOnlySpan<char> text, string part)
    {
        if (!text.Contains('%'))
        {
            return text.ToString();
        }

        var bytes = new List<byte>(text.Length);
        try
        {
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] != '%')
                {
                    int run = text[i..].IndexOf('%');
                    run = run < 0 ? text.Length - i : run;
                    bytes.AddRange(StrictUtf8.GetBytes(text.Slice(i, run).ToString()));
                    i += run;
                    continue;
                }

                if (
                    i + 2 >= text.Length
                    || !byte.TryParse(
                        text.Slice(i + 1, 2),
                        NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture,
                        out byte decoded
                    )
                )
                {
                    throw new ArgumentException($"The URI's {part} has a malformed percent-encoding.");
                }

                bytes.Add(decoded);
                i += 3;
            }

            return StrictUtf8.GetString([.. bytes]);
        }
        catch (Exception e) when (e is DecoderFallbackException or EncoderFallbackException)
        {
            throw new ArgumentException($"The URI's {part} is not valid UTF-8 once percent-decoded.");
        }
    }
}
