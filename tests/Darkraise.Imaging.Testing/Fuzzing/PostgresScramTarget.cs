using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres.Authentication;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-postgres-scram</c> target: a server-first message, a zero byte, then a server-final message. The client
/// side is fixed (RFC 7677's user, password and client nonce), so a seed built from the RFC's exchange reaches the
/// server signature check.
/// </summary>
public static class PostgresScramTarget
{
    /// <summary>
    /// The largest input run: SCRAM messages are short, and a larger input would only measure string allocation.
    /// </summary>
    public const int MaxInputBytes = 16_384;

    // The client nonce of RFC 7677's example exchange.
    private const string ClientNonce = "rOprNGfwEbeRWgbNEkqO";

    // A SCRAM exchange rents nothing from DatabaseBuffers; 64 KiB bounds what it may.
    private const long MaxRequest = 65_536;

    public static FuzzTarget Target { get; } =
        new(
            "data-postgres-scram",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresScramTarget.cs",
                "src/Darkraise/Data/Drivers/Postgres/Authentication/ScramSha256.cs",
                "src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs",
                .. PostgresMessagesTarget.SharedSources,
            ],
            PostgresMessagesTarget.Budgets(MaxRequest),
            null,
            false,
            Run,
            e => e is DatabaseException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxInputBytes)
            return;
        ReadOnlySpan<byte> bytes = input.Span;
        int split = bytes.IndexOf((byte)0);
        ReadOnlySpan<byte> serverFirst = split < 0 ? bytes : bytes[..split];
        ReadOnlySpan<byte> serverFinal = split < 0 ? [] : bytes[(split + 1)..];

        // The password is already in NFKC; normalisation is not what this target exercises.
        var scram = new ScramSha256("user", "pencil", ClientNonce, maxIterations: 4_096, normaliser: static p => p);
        scram.ClientFinalMessage(serverFirst);
        context.MarkIdentifyDone();
        scram.VerifyServerFinal(serverFinal);
    }
}
