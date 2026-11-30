using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres.Authentication;

// Answers the server's authentication requests after the startup message, until AuthenticationOk. Every failure is a
// DatabaseConnectionException with IsTransient false, except a server error that PostgreSQL defines as passing (too
// many connections, shutting down, starting up). No message quotes the password, and the write buffer is wiped once a
// message that carried it has been sent.
[Experimental("DRDATA001")]
internal static class Authenticator
{
    private const int Ok = 0;
    private const int KerberosV5 = 2;
    private const int Cleartext = 3;
    private const int Md5 = 5;
    private const int ScmCredential = 6;
    private const int Gss = 7;
    private const int GssContinue = 8;
    private const int Sspi = 9;
    private const int Sasl = 10;
    private const int SaslContinue = 11;
    private const int SaslFinal = 12;

    // The SCRAM user name; PostgreSQL ignores it and takes the startup message's user (as Npgsql sends it).
    private const string ScramUser = "*";

    public static async Task RunAsync(
        MessageReader reader,
        MessageWriter writer,
        Stream stream,
        PostgresSourceOptions options,
        bool overTls,
        CancellationToken cancellationToken
    )
    {
        // Once a credential has been sent, only AuthenticationOk may follow: a second request would let a relay that
        // saw a strong exchange ask again for a weaker one.
        bool answered = false;
        while (true)
        {
            BackendMessage message = await ReadRequestAsync(reader, options, cancellationToken).ConfigureAwait(false);
            int code = message.AuthenticationCode();
            if (answered && code != Ok)
            {
                throw OutOfSequence(message);
            }

            answered = true;
            switch (code)
            {
                case Ok:
                    return;
                case Cleartext:
                    if (!overTls)
                    {
                        throw Refused(
                            "The server asks for a cleartext password over a connection without TLS; the driver does not "
                                + "send it. Connect with SSL Mode=Require or stronger, or configure the server for SCRAM-SHA-256."
                        );
                    }

                    WritePassword(writer, RequirePassword(options, "a cleartext password"));
                    await SendAsync(writer, stream, cancellationToken).ConfigureAwait(false);
                    break;
                case Md5:
                    string digest = Md5Password.Compute(
                        options.Username ?? "",
                        RequirePassword(options, "an MD5 password"),
                        message.Md5Salt()
                    );
                    WritePassword(writer, digest);
                    await SendAsync(writer, stream, cancellationToken).ConfigureAwait(false);
                    break;
                case Sasl:
                    await ScramAsync(reader, writer, stream, options, message.ReadSaslMechanisms(), cancellationToken)
                        .ConfigureAwait(false);
                    break;
                case KerberosV5:
                    throw Unsupported("Kerberos V5");
                case ScmCredential:
                    throw Unsupported("SCM credential");
                case Gss:
                    throw Unsupported("GSS");
                case Sspi:
                    throw Unsupported("SSPI");
                case GssContinue or SaslContinue or SaslFinal:
                    throw OutOfSequence(message);
                default:
                    throw Unsupported(string.Create(CultureInfo.InvariantCulture, $"code {code}"));
            }
        }
    }

    // Strict UTF-8. The encoder's own exception is dropped: its message names the character and its index, which for a
    // password is a fragment of it.
    internal static byte[] Encode(string value, string keyword)
    {
        try
        {
            return BackendMessage.StrictUtf8.GetBytes(value);
        }
        catch (EncoderFallbackException)
        {
            throw Refused($"{keyword} is not valid UTF-16 text.");
        }
    }

    private static async Task ScramAsync(
        MessageReader reader,
        MessageWriter writer,
        Stream stream,
        PostgresSourceOptions options,
        string[] mechanisms,
        CancellationToken cancellationToken
    )
    {
        if (!mechanisms.Contains(ScramSha256.Mechanism, StringComparer.Ordinal))
        {
            throw Refused(
                $"The server offers only the SASL mechanisms {Describe(mechanisms)}; the driver supports "
                    + "SCRAM-SHA-256 without channel binding."
            );
        }

        var scram = new ScramSha256(
            ScramUser,
            RequirePassword(options, "a SCRAM-SHA-256 password"),
            ScramSha256.CreateNonce(),
            options.Limits.MaxScramIterations
        );
        writer.WriteSaslInitialResponse(ScramSha256.Mechanism, scram.ClientFirstMessage());
        await SendAsync(writer, stream, cancellationToken).ConfigureAwait(false);

        BackendMessage message = await ReadRequestAsync(reader, options, cancellationToken).ConfigureAwait(false);
        if (message.AuthenticationCode() != SaslContinue)
        {
            throw OutOfSequence(message);
        }

        writer.WriteSaslResponse(scram.ClientFinalMessage(message.AuthenticationData()));
        await SendAsync(writer, stream, cancellationToken).ConfigureAwait(false);

        // AuthenticationOk before a verified server-final would accept a server that never proved it knows the password.
        message = await ReadRequestAsync(reader, options, cancellationToken).ConfigureAwait(false);
        if (message.AuthenticationCode() != SaslFinal)
        {
            throw OutOfSequence(message);
        }

        scram.VerifyServerFinal(message.AuthenticationData());
    }

    private static async ValueTask<BackendMessage> ReadRequestAsync(
        MessageReader reader,
        PostgresSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            BackendMessage message = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            switch (message.Type)
            {
                case (byte)'R':
                    return message;
                case (byte)'N':
                    continue;
                case (byte)'E':
                    throw ServerError(message.ReadErrorFields(), options);
                case (byte)'v':
                    throw NegotiationRefused(message);
                default:
                    throw Refused($"The server sent {message.Name} during authentication.");
            }
        }
    }

    private static string RequirePassword(PostgresSourceOptions options, string what) =>
        string.IsNullOrEmpty(options.Password)
            ? throw Refused($"The server asks for {what}, and Password is not set.")
            : options.Password;

    private static void WritePassword(MessageWriter writer, string password)
    {
        if (password.Contains('\0', StringComparison.Ordinal))
        {
            throw Refused("Password contains U+0000, which a password message cannot carry.");
        }

        Encode(password, "Password");
        writer.WritePasswordMessage(password);
    }

    private static async ValueTask SendAsync(MessageWriter writer, Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            await stream.WriteAsync(writer.Written, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            // Nothing the server could apply has been sent, so the outcome is known.
            throw new DatabaseConnectionException(
                "The connection to the server broke while authenticating.",
                isTransient: false,
                outcomeUnknown: false,
                e
            );
        }
        finally
        {
            MemoryMarshal.AsMemory(writer.Written).Span.Clear();
            writer.Clear();
        }
    }

    // A server error read before the first ReadyForQuery: the outer message names only the SQLSTATE.
    internal static DatabaseConnectionException ServerError(ErrorFields fields, PostgresSourceOptions options)
    {
        bool transient = fields.Code is "53300" or "57P01" or "57P03";
        string text = fields.Code.StartsWith("28", StringComparison.Ordinal)
            ? $"Authentication failed: the server reported SQLSTATE {fields.Code}."
            : $"The server refused the connection: SQLSTATE {fields.Code}.";
        return new DatabaseConnectionException(
            text,
            isTransient: transient,
            outcomeUnknown: false,
            ServerException(fields, options, transient, outcomeUnknown: false)
        );
    }

    // Detail and Hint only with Include Error Detail; the message holds the SQLSTATE and severity, never server text.
    internal static DatabaseServerException ServerException(
        ErrorFields fields,
        PostgresSourceOptions options,
        bool isTransient,
        bool outcomeUnknown
    )
    {
        string severity = fields.SeverityInvariant ?? fields.Severity;
        return new DatabaseServerException(
            $"The server reported SQLSTATE {fields.Code} ({severity}).",
            fields.Code,
            severity,
            fields.Message,
            isTransient: isTransient,
            outcomeUnknown: outcomeUnknown,
            detail: options.IncludeErrorDetail ? fields.Detail : null,
            hint: options.IncludeErrorDetail ? fields.Hint : null,
            position: fields.Position,
            schemaName: fields.Schema,
            tableName: fields.Table,
            columnName: fields.Column,
            constraintName: fields.Constraint
        );
    }

    // The driver asks for protocol 3.0 and supports no extension; the server's option names are not repeated.
    internal static DatabaseProtocolException NegotiationRefused(BackendMessage message) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server answered with NegotiateProtocolVersion (newest minor version {message.ReadNegotiateProtocolVersion().NewestMinorVersion}); the driver speaks protocol 3.0 only."
            )
        );

    // Server-sent names, shown only when they look like mechanism names.
    private static string Describe(string[] mechanisms)
    {
        if (mechanisms.Length == 0)
        {
            return "(none)";
        }

        IEnumerable<string> shown = mechanisms
            .Take(8)
            .Select(m =>
                m.Length is > 0 and <= 64 && m.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? m : "(unreadable)"
            );
        return string.Join(", ", shown) + (mechanisms.Length > 8 ? ", …" : "");
    }

    private static DatabaseConnectionException Unsupported(string method) =>
        Refused($"The server asks for {method} authentication, which the driver does not support.");

    private static DatabaseConnectionException OutOfSequence(BackendMessage message) =>
        Refused(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server sent authentication request {message.AuthenticationCode()} out of sequence."
            )
        );

    private static DatabaseConnectionException Refused(string message) => new(message, isTransient: false, outcomeUnknown: false);
}
