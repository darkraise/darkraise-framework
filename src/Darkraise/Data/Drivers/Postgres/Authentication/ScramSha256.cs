// Origin: https://github.com/npgsql/npgsql/blob/v10.0.4/src/Npgsql/Internal/NpgsqlConnector.Auth.cs
// Version: Npgsql 10.0.4, adapted for Darkraise.Data.
// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).

using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Data.Drivers.Postgres.Authentication;

// The client side of SCRAM-SHA-256 (RFC 5802, RFC 7677) without channel binding. Unlike Npgsql, the server's messages
// are parsed strictly and in order, the auth message uses the server-first message as received, the iteration count
// is checked against MaxScramIterations before the derivation (which nothing can cancel), and the server signature is
// compared in fixed time. One instance serves one exchange: the password's bytes are wiped once they are derived, and by
// Erase when the exchange ends before that.
[Experimental("DRDATA001")]
internal sealed class ScramSha256
{
    public const string Mechanism = "SCRAM-SHA-256";
    private const int KeyLength = 32;
    private const string ServerFirst = "server-first";
    private const string ServerFinal = "server-final";

    // RFC 5802's server-error-value list: the only error text a message repeats.
    private static readonly string[] ServerErrorValues =
    [
        "invalid-encoding",
        "extensions-not-supported",
        "invalid-proof",
        "channel-bindings-dont-match",
        "server-does-support-channel-binding",
        "channel-binding-not-supported",
        "unsupported-channel-binding-type",
        "unknown-user",
        "invalid-username-encoding",
        "no-resources",
        "other-error",
    ];

    private readonly byte[] _clientFirstBare;
    private readonly byte[] _clientNonce;
    private readonly byte[] _password;
    private readonly int _maxIterations;
    private byte[]? _serverSignature;

    // normaliser returns null when the runtime cannot normalise (the default calls string.Normalize, which throws
    // PlatformNotSupportedException under InvariantGlobalization on some runtimes); the password is then sent as is.
    public ScramSha256(
        string user,
        string password,
        string clientNonce,
        int maxIterations,
        Func<string, string?>? normaliser = null
    )
    {
        _maxIterations = maxIterations;
        _clientNonce = Encoding.ASCII.GetBytes(clientNonce);
        string normalised = Normalise(
            password,
            normaliser ?? (static p => p.Normalize(NormalizationForm.FormKC)),
            out bool notNormalised
        );
        NotNormalised = notNormalised;
        _password = Authenticator.Encode(normalised, "Password");
        _clientFirstBare = Authenticator.Encode($"n={Escape(user)},r={clientNonce}", "Username");
    }

    // The password is not ASCII and the normaliser could not normalise it, so it is sent as given.
    internal bool NotNormalised { get; }

    internal ReadOnlySpan<byte> ExpectedServerSignature =>
        _serverSignature ?? throw new InvalidOperationException("The server-first message has not been read.");

    public static string CreateNonce()
    {
        Span<byte> bytes = stackalloc byte[18];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes);
    }

    public void Erase() => CryptographicOperations.ZeroMemory(_password);

    // "n,," says the client does not support channel binding.
    public byte[] ClientFirstMessage() => [.. "n,,"u8, .. _clientFirstBare];

    public byte[] ClientFinalMessage(ReadOnlySpan<byte> serverFirst)
    {
        try
        {
            return Derive(serverFirst);
        }
        finally
        {
            Erase();
        }
    }

    private byte[] Derive(ReadOnlySpan<byte> serverFirst)
    {
        int position = 0;
        if (!TryNext(serverFirst, ref position, out ReadOnlySpan<byte> attribute) || attribute.StartsWith("m="u8))
        {
            throw Malformed(ServerFirst, "it requires an extension the driver does not know");
        }

        if (!attribute.StartsWith("r="u8))
        {
            throw Malformed(ServerFirst, "its first attribute is not the nonce");
        }

        ReadOnlySpan<byte> nonce = attribute[2..];
        if (nonce.IsEmpty || nonce.ContainsAnyExceptInRange((byte)0x21, (byte)0x7E))
        {
            throw Malformed(ServerFirst, "its nonce is empty or not printable ASCII");
        }

        // RFC 5802: the server appends its own nonce; one equal to the client's would replay the client's.
        if (!nonce.StartsWith(_clientNonce) || nonce.Length == _clientNonce.Length)
        {
            throw new DatabaseConnectionException(
                "The server's SCRAM server-first nonce does not extend the client nonce; the exchange is refused.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        if (!TryNext(serverFirst, ref position, out attribute) || !attribute.StartsWith("s="u8))
        {
            throw Malformed(ServerFirst, "its second attribute is not the salt");
        }

        byte[] salt = DecodeBase64(attribute[2..]) ?? throw Malformed(ServerFirst, "its salt is empty or not base64");
        if (!TryNext(serverFirst, ref position, out attribute) || !attribute.StartsWith("i="u8))
        {
            throw Malformed(ServerFirst, "its third attribute is not the iteration count");
        }

        int iterations = ReadIterations(attribute[2..]);
        if (iterations > _maxIterations)
        {
            throw new DatabaseConnectionException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"MaxScramIterations is {_maxIterations}; the server declared {iterations} iterations in AuthenticationSASLContinue"
                ),
                isTransient: false,
                outcomeUnknown: false
            );
        }

        byte[] withoutProof = [.. "c=biws,r="u8, .. nonce];
        byte[] authMessage = [.. _clientFirstBare, (byte)',', .. serverFirst, (byte)',', .. withoutProof];
        Span<byte> salted = stackalloc byte[KeyLength];
        Span<byte> clientKey = stackalloc byte[KeyLength];
        Span<byte> storedKey = stackalloc byte[KeyLength];
        Span<byte> proof = stackalloc byte[KeyLength];
        Span<byte> serverKey = stackalloc byte[KeyLength];
        try
        {
            Rfc2898DeriveBytes.Pbkdf2(_password, salt, salted, iterations, HashAlgorithmName.SHA256);
            HMACSHA256.HashData(salted, "Client Key"u8, clientKey);
            SHA256.HashData(clientKey, storedKey);
            HMACSHA256.HashData(storedKey, authMessage, proof);
            for (int i = 0; i < KeyLength; i++)
            {
                proof[i] ^= clientKey[i];
            }

            HMACSHA256.HashData(salted, "Server Key"u8, serverKey);
            _serverSignature = HMACSHA256.HashData(serverKey, authMessage);
            return [.. withoutProof, .. ",p="u8, .. Encoding.ASCII.GetBytes(Convert.ToBase64String(proof))];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salted);
            CryptographicOperations.ZeroMemory(clientKey);
            CryptographicOperations.ZeroMemory(storedKey);
            CryptographicOperations.ZeroMemory(proof);
            CryptographicOperations.ZeroMemory(serverKey);
        }
    }

    public void VerifyServerFinal(ReadOnlySpan<byte> serverFinal)
    {
        byte[] expected = _serverSignature ?? throw new InvalidOperationException("The server-first message has not been read.");
        int position = 0;
        if (serverFinal.IsEmpty || !TryNext(serverFinal, ref position, out ReadOnlySpan<byte> attribute))
        {
            throw Malformed(ServerFinal, "it is empty");
        }

        if (attribute.StartsWith("e="u8))
        {
            string? known = KnownServerError(attribute[2..]);
            throw new DatabaseConnectionException(
                known is null ? "The server rejected the SCRAM exchange." : $"The server rejected the SCRAM exchange ({known}).",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        if (!attribute.StartsWith("v="u8))
        {
            throw Malformed(ServerFinal, "its first attribute is not the server signature");
        }

        byte[] signature = DecodeBase64(attribute[2..]) ?? throw Malformed(ServerFinal, "its server signature is not base64");
        if (signature.Length != KeyLength || !CryptographicOperations.FixedTimeEquals(signature, expected))
        {
            throw new DatabaseConnectionException(
                "The server's SCRAM server signature does not match: the server does not know the password, or the "
                    + "connection is not to the server it claims to be. The connection is refused.",
                isTransient: false,
                outcomeUnknown: false
            );
        }
    }

    private static string Normalise(string password, Func<string, string?> normaliser, out bool notNormalised)
    {
        notNormalised = false;
        if (Ascii.IsValid(password))
        {
            return password;
        }

        try
        {
            string? normalised = normaliser(password);
            notNormalised = normalised is null;
            return normalised ?? password;
        }
        catch (PlatformNotSupportedException)
        {
            notNormalised = true;
            return password;
        }
        catch (ArgumentException)
        {
            // Invalid UTF-16: Encode refuses it without quoting it.
            return password;
        }
    }

    // RFC 5802 saslname: '=' and ',' are escaped.
    private static string Escape(string user) =>
        user.Replace("=", "=3D", StringComparison.Ordinal).Replace(",", "=2C", StringComparison.Ordinal);

    private static bool TryNext(ReadOnlySpan<byte> message, ref int position, out ReadOnlySpan<byte> attribute)
    {
        if (position > message.Length)
        {
            attribute = default;
            return false;
        }

        ReadOnlySpan<byte> rest = message[position..];
        int comma = rest.IndexOf((byte)',');
        attribute = comma < 0 ? rest : rest[..comma];
        position += comma < 0 ? rest.Length + 1 : comma + 1;
        return true;
    }

    private static int ReadIterations(ReadOnlySpan<byte> digits)
    {
        if (digits.IsEmpty || digits.Length > 10 || digits.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
        {
            throw Malformed(ServerFirst, "its iteration count is not a positive 32-bit integer");
        }

        long value = 0;
        foreach (byte digit in digits)
        {
            value = value * 10 + (digit - '0');
        }

        return value is >= 1 and <= int.MaxValue
            ? (int)value
            : throw Malformed(ServerFirst, "its iteration count is not a positive 32-bit integer");
    }

    private static byte[]? DecodeBase64(ReadOnlySpan<byte> text)
    {
        byte[] decoded = new byte[Base64.GetMaxDecodedFromUtf8Length(text.Length)];
        OperationStatus status = Base64.DecodeFromUtf8(text, decoded, out int consumed, out int written);
        return status == OperationStatus.Done && consumed == text.Length && written > 0 ? decoded[..written] : null;
    }

    private static string? KnownServerError(ReadOnlySpan<byte> value)
    {
        foreach (string known in ServerErrorValues)
        {
            if (value.SequenceEqual(Encoding.ASCII.GetBytes(known)))
            {
                return known;
            }
        }

        return null;
    }

    private static DatabaseConnectionException Malformed(string which, string fault) =>
        new($"The server sent a malformed SCRAM {which} message: {fault}.", isTransient: false, outcomeUnknown: false);
}
