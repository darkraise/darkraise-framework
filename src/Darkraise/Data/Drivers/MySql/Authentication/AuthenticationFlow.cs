using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql.Authentication;

// One login's authentication (spec §3.2). Begin gives the handshake response's auth data for the plugin the handshake
// names; CompleteAsync then reads the server's answers until it accepts or refuses the login, sending what each answer
// asks for: one auth switch, caching_sha2_password's fast-auth success (0x03) or full authentication (0x04), which
// sends the NUL-terminated password under TLS and otherwise the RSA block, the key from Server RSA Public Key File or,
// when Allow Public Key Retrieval is set, from the server (0x02). Only caching_sha2_password and mysql_native_password
// are answered: any other plugin fails naming it, before anything is sent for it. Every step happens at most once, so
// a server cannot keep the flow going. The password reaches no message.
[Experimental("DRDATA001")]
internal sealed class AuthenticationFlow(
    MySqlSourceOptions options,
    bool isSecure,
    Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> send
)
{
    internal const string CachingSha2Plugin = "caching_sha2_password";
    internal const string NativePlugin = "mysql_native_password";
    internal const int NonceLength = 20;

    // A server-supplied plugin name is capped in a message, as the server version is.
    private const int MaxPluginChars = 64;
    private const byte MoreData = 0x01;
    private const byte RequestPublicKey = 0x02;
    private const byte FastAuthSuccess = 0x03;
    private const byte FullAuthentication = 0x04;
    private const byte AuthSwitch = 0xFE;

    private string? _plugin;
    private byte[] _nonce = [];

    // The auth data of the handshake response. The plugin data may end with the NUL the server appends to the nonce.
    public byte[] Begin(string plugin, ReadOnlySpan<byte> pluginData) => Answer(plugin, pluginData);

    // Null once the server's OK packet is read; the server's ERR packet when it refuses the login.
    public async ValueTask<ErrPacket?> CompleteAsync(
        PacketReader reader,
        PacketWriter writer,
        long deadline,
        CancellationToken cancellationToken
    )
    {
        if (_plugin is null)
        {
            throw new InvalidOperationException("Begin was not called.");
        }

        bool switched = false;
        bool fastAuthenticated = false;
        bool fullyAuthenticated = false;
        while (true)
        {
            ReadOnlyMemory<byte> payload = await reader
                .ReadAsync(PacketKind.Authentication, deadline, cancellationToken)
                .ConfigureAwait(false);
            if (payload.IsEmpty)
            {
                throw PacketReader.Malformed(PacketKind.Authentication, "it is empty");
            }

            switch (payload.Span[0])
            {
                case PacketHeaders.Ok:
                    OkPacket.Parse(payload.Span);
                    return null;
                case PacketHeaders.Err:
                    return ErrPacket.Parse(payload.Span);
                case AuthSwitch when !switched && !fastAuthenticated && !fullyAuthenticated:
                    switched = true;
                    (string plugin, ReadOnlyMemory<byte> data) = ReadAuthSwitch(payload);
                    byte[] response = Answer(plugin, data.Span);
                    await SendAsync(reader, writer, response, cancellationToken).ConfigureAwait(false);
                    break;
                case MoreData
                    when _plugin == CachingSha2Plugin
                        && payload.Length == 2
                        && payload.Span[1] == FastAuthSuccess
                        && !fastAuthenticated
                        && !fullyAuthenticated:
                    fastAuthenticated = true;
                    break;
                case MoreData
                    when _plugin == CachingSha2Plugin
                        && payload.Length == 2
                        && payload.Span[1] == FullAuthentication
                        && !fastAuthenticated
                        && !fullyAuthenticated:
                    fullyAuthenticated = true;
                    if (
                        await AuthenticateFullyAsync(reader, writer, deadline, cancellationToken).ConfigureAwait(false) is
                        { } refused
                    )
                    {
                        return refused;
                    }

                    break;
                default:
                    throw PacketReader.Malformed(
                        PacketKind.Authentication,
                        $"its header 0x{payload.Span[0]:X2} is not expected after the {_plugin} exchange so far"
                    );
            }
        }
    }

    internal static void CheckNonce(ReadOnlySpan<byte> nonce)
    {
        if (nonce.Length != NonceLength)
        {
            throw PacketReader.Malformed(PacketKind.Authentication, $"its nonce is {nonce.Length} bytes, not {NonceLength}");
        }
    }

    // The password as UTF-8 (MySQL does no normalisation), optionally NUL-terminated. Invalid UTF-16 is refused
    // without naming any character of it.
    internal static byte[] PasswordBytes(string password, bool nulTerminated)
    {
        byte[] bytes = new byte[Encoding.UTF8.GetMaxByteCount(password.Length) + 1];
        if (
            Utf8.FromUtf16(password, bytes, out _, out int written, replaceInvalidSequences: false)
            != System.Buffers.OperationStatus.Done
        )
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new DatabaseConnectionException(
                "The password is not valid UTF-16 text.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        byte[] exact = bytes.AsSpan(0, written + (nulTerminated ? 1 : 0)).ToArray();
        CryptographicOperations.ZeroMemory(bytes);
        return exact;
    }

    private byte[] Answer(string plugin, ReadOnlySpan<byte> pluginData)
    {
        if (plugin is not (CachingSha2Plugin or NativePlugin))
        {
            var name = new StringBuilder();
            LogText.Append(name, plugin, MaxPluginChars);
            throw new DatabaseConnectionException(
                $"The server asked for the authentication plugin '{name}', which is not supported; only {CachingSha2Plugin} and {NativePlugin} are.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        ReadOnlySpan<byte> nonce = pluginData.Length == NonceLength + 1 && pluginData[^1] == 0 ? pluginData[..^1] : pluginData;
        byte[] response =
            plugin == CachingSha2Plugin
                ? CachingSha2.Scramble(options.Password, nonce)
                : NativePassword.Scramble(options.Password, nonce);
        _plugin = plugin;
        _nonce = nonce.ToArray();
        return response;
    }

    private async ValueTask<ErrPacket?> AuthenticateFullyAsync(
        PacketReader reader,
        PacketWriter writer,
        long deadline,
        CancellationToken cancellationToken
    )
    {
        string password = options.Password ?? "";
        if (isSecure || password.Length == 0)
        {
            byte[] clear = PasswordBytes(password, nulTerminated: true);
            await SendAsync(reader, writer, clear, cancellationToken).ConfigureAwait(false);
            return null;
        }

        byte[] pem;
        if (options.ServerRsaPublicKeyFile is { Length: > 0 } path)
        {
            pem = RsaPublicKey.ReadFile(path);
        }
        else if (options.AllowPublicKeyRetrieval)
        {
            await SendAsync(reader, writer, [RequestPublicKey], cancellationToken).ConfigureAwait(false);
            ReadOnlyMemory<byte> answer = await reader
                .ReadAsync(PacketKind.Authentication, deadline, cancellationToken)
                .ConfigureAwait(false);
            if (!answer.IsEmpty && answer.Span[0] == PacketHeaders.Err)
            {
                return ErrPacket.Parse(answer.Span);
            }

            if (answer.IsEmpty || answer.Span[0] != MoreData)
            {
                throw PacketReader.Malformed(PacketKind.Authentication, "the public key request was not answered with the key");
            }

            pem = answer.Span[1..].ToArray();
        }
        else
        {
            throw new DatabaseConnectionException(
                "The server asked for full authentication on a connection without TLS, which sends the password encrypted "
                    + "with the server's RSA public key: set Server RSA Public Key File to the key's PEM file, or set "
                    + "Allow Public Key Retrieval=true to fetch it from the server (a key fetched without TLS can be "
                    + "substituted), or use TLS.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        byte[] block = RsaPublicKey.EncryptPassword(pem, password, _nonce);
        await SendAsync(reader, writer, block, cancellationToken).ConfigureAwait(false);
        return null;
    }

    // An AuthSwitchRequest: 0xFE, the plugin name ending in NUL, the plugin data.
    private static (string Plugin, ReadOnlyMemory<byte> Data) ReadAuthSwitch(ReadOnlyMemory<byte> payload)
    {
        ReadOnlySpan<byte> body = payload.Span[1..];
        int end = body.IndexOf((byte)0);
        if (end < 0 || !Ascii.IsValid(body[..end]))
        {
            throw PacketReader.Malformed(PacketKind.Authentication, "its auth switch plugin name is not NUL-terminated ASCII");
        }

        return (Encoding.ASCII.GetString(body[..end]), payload[(1 + end + 1)..]);
    }

    // Erases the payload too: the caller made it for this send alone.
    private async ValueTask SendAsync(
        PacketReader reader,
        PacketWriter writer,
        byte[] payload,
        CancellationToken cancellationToken
    )
    {
        try
        {
            writer.Clear();
            writer.SequenceId = reader.SequenceId;
            writer.BeginPacket();
            writer.Reserve(payload.Length);
            writer.WriteBytes(payload);
            writer.EndPacket();
            await send(writer.Written, cancellationToken).ConfigureAwait(false);
            reader.SequenceId = writer.SequenceId;
        }
        finally
        {
            // The payload may be the cleartext password, and the buffer goes back to a shared pool.
            writer.Erase();
            CryptographicOperations.ZeroMemory(payload);
        }
    }
}
