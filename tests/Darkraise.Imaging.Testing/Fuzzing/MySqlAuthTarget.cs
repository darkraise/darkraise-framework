using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Authentication;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-mysql-auth</c> target: a selector byte, then the server's side. An odd selector takes the rest as a PEM
/// public key and encrypts the password with it, as caching_sha2_password's full authentication does without TLS. An
/// even selector takes the rest as the server's packets after the handshake response (from sequence id 2), answered by
/// the authentication exchange the handshake began: bit 1 says the connection is over TLS (the password goes in clear)
/// and bit 2 that the handshake named mysql_native_password rather than caching_sha2_password. The public key may be
/// retrieved from the server, so a seed reaches the PEM parser through the exchange too.
/// </summary>
public static class MySqlAuthTarget
{
    /// <summary>
    /// The largest input run: the exchange's packets are short, and a PEM key is bounded at 64 KiB before it is parsed.
    /// </summary>
    public const int MaxInputBytes = 131_072;

    private const int Limit = 131_072;

    // The handshake's nonce: twenty bytes, as the server sends them.
    private static ReadOnlySpan<byte> Nonce => "0123456789abcdefghij"u8;

    public static FuzzTarget Target { get; } =
        new(
            "data-mysql-auth",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlAuthTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs",
                "src/Darkraise/Data/Drivers/MySql/Authentication",
                "src/Darkraise/Data/Drivers/MySql/Protocol",
                "src/Darkraise/Data/Drivers/MySql/ServerErrors.cs",
                "src/Darkraise/Data/Drivers/MySql/ErrorCodes.cs",
                .. MySqlPacketsTarget.SharedSources,
            ],
            PostgresMessagesTarget.Budgets(Limit),
            null,
            false,
            Run,
            e => e is DatabaseException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
            return;
        byte selector = input.Span[0];
        if ((selector & 1) != 0)
        {
            context.MarkIdentifyDone();
            _ = RsaPublicKey.EncryptPassword(input.Span[1..], "fuzz", Nonce);
            return;
        }

        // The stream completes every read at once, so the awaits below finish on the oracle's thread.
        ExchangeAsync(
                (selector & 2) != 0,
                (selector & 4) != 0 ? AuthenticationFlow.NativePlugin : AuthenticationFlow.CachingSha2Plugin,
                input[1..],
                context
            )
            .GetAwaiter()
            .GetResult();
    }

    private static async Task ExchangeAsync(bool isSecure, string plugin, ReadOnlyMemory<byte> server, FuzzContext context)
    {
        MySqlSourceOptions options = MySqlPacketsTarget.Options(Limit);
        using var stream = new FuzzServerStream(server);
        using var reader = new PacketReader(stream, options.Limits);
        using var writer = new PacketWriter();
        var flow = new AuthenticationFlow(options, isSecure, static (_, _) => ValueTask.CompletedTask);
        _ = flow.Begin(plugin, Nonce);
        reader.SequenceId = 2;
        context.MarkIdentifyDone();
        if (await flow.CompleteAsync(reader, writer, long.MaxValue, context.CancellationToken) is { } refused)
            _ = ServerErrors.ConnectFailure(refused, options).Message;
    }
}
